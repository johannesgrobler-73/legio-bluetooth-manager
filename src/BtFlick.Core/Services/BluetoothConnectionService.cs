using System.ComponentModel;
using BtFlick.Core.Model;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Services;

public interface IBluetoothConnectionService
{
    /// <summary>
    /// Devices with an operation in flight. The UI reads this to show the
    /// Connecting state without having to track calls itself.
    /// </summary>
    bool IsBusy(BluetoothAddress address);

    Task<ConnectionResult> ConnectAsync(PairedDevice device, CancellationToken cancellationToken = default);

    Task<ConnectionResult> DisconnectAsync(PairedDevice device, CancellationToken cancellationToken = default);
}

/// <summary>
/// Runs each available link strategy in turn and confirms the result against
/// the radio.
/// </summary>
/// <remarks>
/// A strategy returning ERROR_SUCCESS means the stack accepted the request, not
/// that the link is up. The brief is explicit that a click must show real
/// success or failure, so nothing is reported as connected until the radio says
/// so. This is also what makes the strategy chain safe: an accepted-but-
/// ineffective mechanism falls through to the next one instead of being
/// mistaken for a win.
/// </remarks>
public sealed class BluetoothConnectionService : IBluetoothConnectionService
{
    /// <summary>ERROR_NOT_FOUND - the device is no longer paired.</summary>
    private const uint ErrorNotFound = 1168;

    private readonly IPairedDeviceEnumerator _enumerator;
    private readonly IReadOnlyList<ILinkStrategy> _strategies;
    private readonly TimeSpan _confirmationTimeout;
    private readonly TimeSpan _pollInterval;
    private readonly TimeProvider _time;

    /// <summary>Addresses with an operation in flight. Guards against double-clicks.</summary>
    private readonly HashSet<ulong> _busy = [];
    private readonly object _busyLock = new();

    public BluetoothConnectionService(
        IPairedDeviceEnumerator enumerator,
        IReadOnlyList<ILinkStrategy>? strategies = null,
        TimeSpan? confirmationTimeout = null,
        TimeSpan? pollInterval = null,
        TimeProvider? timeProvider = null)
    {
        _enumerator = enumerator;
        _strategies = strategies ?? DefaultStrategies();
        // A cold device takes several seconds to answer. This is per strategy,
        // so keep it tight enough that walking the whole chain stays bearable.
        _confirmationTimeout = confirmationTimeout ?? TimeSpan.FromSeconds(12);
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(500);
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// The chain as measured on Windows 11: the native call first because it is
    /// cheap and is the one that works for disconnect, then the WinRT link.
    /// </summary>
    public static IReadOnlyList<ILinkStrategy> DefaultStrategies() =>
    [
        new ServiceStateLinkStrategy(),
        new RfcommAclLinkStrategy()
    ];

    /// <summary>Name of the strategy that last established a link, for the log.</summary>
    public string? LastSuccessfulStrategy { get; private set; }

    /// <inheritdoc />
    public bool IsBusy(BluetoothAddress address)
    {
        lock (_busyLock) return _busy.Contains(address.Value);
    }

    /// <inheritdoc />
    public Task<ConnectionResult> ConnectAsync(
        PairedDevice device, CancellationToken cancellationToken = default)
        => RunAsync(device, connect: true, cancellationToken);

    /// <inheritdoc />
    public Task<ConnectionResult> DisconnectAsync(
        PairedDevice device, CancellationToken cancellationToken = default)
        => RunAsync(device, connect: false, cancellationToken);

    private async Task<ConnectionResult> RunAsync(
        PairedDevice device, bool connect, CancellationToken cancellationToken)
    {
        lock (_busyLock)
        {
            if (!_busy.Add(device.Address.Value))
                return new ConnectionResult(
                    ConnectionOutcome.Failed, TimeSpan.Zero, Message: "already in progress");
        }

        var started = _time.GetTimestamp();
        try
        {
            // Nothing to do if the radio already agrees.
            var current = _enumerator.Refresh(device.Address);
            if (current is null)
                return new ConnectionResult(ConnectionOutcome.NotPaired, _time.GetElapsedTime(started));
            if (current.IsConnected == connect)
                return Settled(connect, _time.GetElapsedTime(started));

            uint lastError = 0;
            string? lastMessage = null;

            foreach (var strategy in _strategies)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var accepted = connect
                    ? await strategy.ConnectAsync(device, cancellationToken).ConfigureAwait(false)
                    : await strategy.DisconnectAsync(device, cancellationToken).ConfigureAwait(false);

                if (accepted == ErrorNotFound && !connect)
                {
                    // This strategy does not implement disconnect; not an error.
                    continue;
                }

                if (accepted != ERROR_SUCCESS)
                {
                    lastError = accepted;
                    lastMessage = $"{strategy.Name}: {new Win32Exception((int)accepted).Message.TrimEnd('.')}";
                    continue;
                }

                var confirmed = await ConfirmAsync(device.Address, connect, cancellationToken)
                    .ConfigureAwait(false);

                if (confirmed is null)
                    return new ConnectionResult(ConnectionOutcome.NotPaired, _time.GetElapsedTime(started));

                if (confirmed.Value)
                {
                    LastSuccessfulStrategy = strategy.Name;
                    return Settled(connect, _time.GetElapsedTime(started));
                }

                // Accepted but nothing happened - the exact silent no-op the
                // brief warns about. Fall through and try the next mechanism.
                lastMessage = $"{strategy.Name}: accepted but no link";
            }

            var elapsed = _time.GetElapsedTime(started);
            return lastError == ErrorNotFound
                ? new ConnectionResult(ConnectionOutcome.NotPaired, elapsed)
                : new ConnectionResult(
                    lastError == 0 ? ConnectionOutcome.TimedOut : ConnectionOutcome.Failed,
                    elapsed, lastError, lastMessage);
        }
        finally
        {
            lock (_busyLock) _busy.Remove(device.Address.Value);
        }
    }

    private static ConnectionResult Settled(bool connect, TimeSpan elapsed)
        => new(connect ? ConnectionOutcome.Connected : ConnectionOutcome.Disconnected, elapsed);

    /// <summary>
    /// Polls the radio until it agrees with the state we asked for.
    /// Returns true on agreement, false on timeout, null if unpaired mid-flight.
    /// </summary>
    private async Task<bool?> ConfirmAsync(
        BluetoothAddress address, bool expectConnected, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var current = _enumerator.Refresh(address);
            if (current is null) return null;
            if (current.IsConnected == expectConnected) return true;

            // Checked after the read so a state that is already correct is
            // reported even when the timeout is zero.
            if (_time.GetElapsedTime(started) >= _confirmationTimeout) return false;

            await Task.Delay(_pollInterval, _time, cancellationToken).ConfigureAwait(false);
        }
    }
}
