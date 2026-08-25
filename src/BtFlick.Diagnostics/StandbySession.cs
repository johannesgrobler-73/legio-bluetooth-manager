using System.Collections.Concurrent;
using BtFlick.Core.Model;
using BtFlick.Core.Services;

namespace BtFlick.Diagnostics;

/// <summary>
/// Runs the Phase 0 experiment: watch the target devices passively, and every
/// so often attempt a real connect to see whether an idle device still answers.
/// </summary>
/// <remarks>
/// A probe perturbs what it measures - a successful connect resets the device's
/// own idle timer. That is why probes are spaced out, why each row records how
/// long the device had been idle beforehand, and why the connection is dropped
/// again afterwards unless --no-restore is passed.
/// </remarks>
public sealed class StandbySession
{
    private readonly IReadOnlyList<PairedDevice> _targets;
    private readonly IPairedDeviceEnumerator _enumerator;
    private readonly IBluetoothConnectionService _connections;
    private readonly ProbeLog _log;
    private readonly DiagnosticOptions _options;

    /// <summary>Last moment each device was known to have an active link.</summary>
    private readonly ConcurrentDictionary<ulong, DateTimeOffset> _lastActive = new();
    private readonly ConcurrentDictionary<ulong, string> _names = new();

    public StandbySession(
        IReadOnlyList<PairedDevice> targets,
        IPairedDeviceEnumerator enumerator,
        ProbeLog log,
        DiagnosticOptions options)
    {
        _targets = targets;
        _enumerator = enumerator;
        _log = log;
        _options = options;
        _connections = new BluetoothConnectionService(enumerator);

        var now = DateTimeOffset.UtcNow;
        foreach (var device in targets)
        {
            _names[device.Address.Value] = device.Name;
            // Seed from the radio's own last-used stamp so an already-idle
            // device does not look freshly active at startup.
            _lastActive[device.Address.Value] = device.IsConnected
                ? now
                : device.LastUsed ?? device.LastSeen ?? now;
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var watcher = new LiveDeviceWatcher();
        watcher.Changed += OnWatcherChanged;

        foreach (var device in _targets) LogSnapshot("baseline", device);

        watcher.Start();
        try
        {
            var deadline = DateTimeOffset.UtcNow + _options.Duration;
            while (DateTimeOffset.UtcNow < deadline)
            {
                var wait = Min(_options.ProbeInterval, deadline - DateTimeOffset.UtcNow);
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);

                if (DateTimeOffset.UtcNow >= deadline) break;
                if (_options.NoProbe)
                {
                    foreach (var device in _targets) LogSnapshot("observe", Current(device));
                    continue;
                }

                foreach (var device in _targets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await ProbeAsync(device, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            watcher.Changed -= OnWatcherChanged;
            watcher.Stop();
        }
    }

    private async Task ProbeAsync(PairedDevice target, CancellationToken cancellationToken)
    {
        var current = Current(target);
        var now = DateTimeOffset.UtcNow;

        if (current.IsConnected)
        {
            // Nothing to learn - the link is already up, and the idle clock resets.
            _lastActive[current.Address.Value] = now;
            LogSnapshot("already-connected", current);
            return;
        }

        var idleBefore = now - _lastActive.GetValueOrDefault(current.Address.Value, now);
        // Timestamps go in the CSV as UTC and on screen as local, so a run
        // watched live reads the same as the clock on the wall.
        Console.WriteLine(
            $"{now.ToLocalTime():HH:mm:ss}  probing {current.Name} " +
            $"after {idleBefore.TotalMinutes:0}m idle...");

        var result = await _connections.ConnectAsync(current, cancellationToken).ConfigureAwait(false);

        _log.Write(new ProbeRecord
        {
            Timestamp = now,
            Event = "probe",
            Address = current.Address,
            Name = current.Name,
            Enumerated = current.IsEnumerated,
            Connected = result.Outcome == ConnectionOutcome.Connected,
            IdleBefore = idleBefore,
            Outcome = result.Outcome,
            ProbeElapsed = result.Elapsed,
            NativeError = result.NativeError
        });

        Console.WriteLine($"           -> {result.Describe()}");

        if (result.Outcome != ConnectionOutcome.Connected) return;

        _lastActive[current.Address.Value] = DateTimeOffset.UtcNow;
        if (!_options.Restore) return;

        // Put the device back to sleep so the next probe measures a fresh idle
        // period rather than one this run created.
        var restored = await _connections
            .DisconnectAsync(Current(current), cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"           -> restored: {restored.Describe()}");
    }

    private void OnWatcherChanged(object? sender, DeviceLiveState state)
    {
        if (state.Address.IsEmpty) return;
        if (!_names.TryGetValue(state.Address.Value, out var name)) return;

        if (state.IsConnected == true) _lastActive[state.Address.Value] = state.ObservedAt;

        var kind = state.Kind switch
        {
            LiveChangeKind.Appeared => "appeared",
            LiveChangeKind.Disappeared => "disappeared",
            _ => "updated"
        };

        _log.Write(new ProbeRecord
        {
            Timestamp = state.ObservedAt,
            Event = kind,
            Address = state.Address,
            Name = name,
            Enumerated = state.Kind != LiveChangeKind.Disappeared,
            Connected = state.IsConnected,
            SignalStrength = state.SignalStrength
        });

        Console.WriteLine(
            $"{state.ObservedAt.ToLocalTime():HH:mm:ss}  {name}: {kind}" +
            (state.IsConnected is { } connected ? $", connected={connected}" : string.Empty));
    }

    /// <summary>Re-reads the device so a probe acts on current radio state.</summary>
    private PairedDevice Current(PairedDevice device)
        => _enumerator.Refresh(device.Address) ?? device;

    private void LogSnapshot(string eventName, PairedDevice device) => _log.Write(new ProbeRecord
    {
        Timestamp = DateTimeOffset.UtcNow,
        Event = eventName,
        Address = device.Address,
        Name = device.Name,
        Enumerated = device.IsEnumerated,
        Connected = device.IsConnected
    });

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
