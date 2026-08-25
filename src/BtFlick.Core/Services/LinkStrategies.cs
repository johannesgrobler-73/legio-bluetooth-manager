using BtFlick.Core.Interop;
using BtFlick.Core.Model;
using Windows.Devices.Bluetooth;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Services;

/// <summary>
/// One way of asking Windows to raise or drop a link to a paired device.
/// </summary>
/// <remarks>
/// This is an interface rather than a single method because there is no one
/// mechanism that works. The brief assumed BluetoothSetServiceState; measured
/// against a real Denon Home 350 on Windows 11 26200 it returns
/// ERROR_INVALID_PARAMETER for A2DP and AVRCP, while still working for
/// disconnect. See docs/phase-2-findings.md. Strategies are tried in order and
/// each result is confirmed against the radio, so adding a working mechanism
/// later is a new class and one list entry.
/// </remarks>
public interface ILinkStrategy
{
    /// <summary>Short name, used in failure messages and the log.</summary>
    string Name { get; }

    /// <summary>Returns a Win32 error code; ERROR_SUCCESS means "accepted".</summary>
    Task<uint> ConnectAsync(PairedDevice device, CancellationToken cancellationToken);

    Task<uint> DisconnectAsync(PairedDevice device, CancellationToken cancellationToken);
}

/// <summary>
/// The mechanism the brief specifies: enable or disable the device's audio
/// services on the local radio.
/// </summary>
/// <remarks>
/// Disconnect works. Connect does not, on Windows 10 1803 and later: the A2DP
/// and AVRCP service GUIDs are rejected with ERROR_INVALID_PARAMETER, and every
/// other audio GUID reports itself as not installed. Kept in the chain because
/// it is correct on older builds and is still the right way to disconnect.
/// </remarks>
public sealed class ServiceStateLinkStrategy : ILinkStrategy
{
    /// <summary>ERROR_INVALID_FUNCTION - no local radio to talk to.</summary>
    private const uint ErrorInvalidFunction = 1;

    /// <inheritdoc />
    public string Name => "BluetoothSetServiceState";

    /// <inheritdoc />
    public Task<uint> ConnectAsync(PairedDevice device, CancellationToken cancellationToken)
        => Task.Run(() => SetServiceState(device, enable: true), cancellationToken);

    /// <inheritdoc />
    public Task<uint> DisconnectAsync(PairedDevice device, CancellationToken cancellationToken)
        => Task.Run(() => SetServiceState(device, enable: false), cancellationToken);

    private static uint SetServiceState(PairedDevice device, bool enable)
    {
        using var radios = LocalRadios.Open();
        if (radios.Handles.Count == 0) return ErrorInvalidFunction;

        var flag = enable ? BLUETOOTH_SERVICE_ENABLE : BLUETOOTH_SERVICE_DISABLE;
        var services = device.IsAudioDevice
            ? BluetoothServiceClass.AudioProfile
            : new[] { BluetoothServiceClass.AudioSink };

        uint firstError = ERROR_SUCCESS;

        // A machine can have more than one radio, and only the one the device is
        // paired against will accept the change. A NULL handle is rejected here
        // even though most of this API treats it as "all radios".
        foreach (var radio in radios.Handles)
        {
            var info = BLUETOOTH_DEVICE_INFO.Create();
            info.Address = new BLUETOOTH_ADDRESS { ullLong = device.Address.Value };

            // The struct has to be filled in by the radio; a hand-built one with
            // only the address set is rejected.
            var lookup = BluetoothGetDeviceInfo(radio, ref info);
            if (lookup != ERROR_SUCCESS)
            {
                if (firstError == ERROR_SUCCESS) firstError = lookup;
                continue;
            }

            var accepted = 0;
            foreach (var service in services)
            {
                var guid = service;
                var result = BluetoothSetServiceState(radio, ref info, ref guid, flag);
                if (result == ERROR_SUCCESS) accepted++;
                else if (firstError == ERROR_SUCCESS) firstError = result;
            }

            // A speaker that supports A2DP but not hands-free will refuse the
            // extra services. One acceptance is enough to call the change applied.
            if (accepted > 0) return ERROR_SUCCESS;
        }

        return firstError == ERROR_SUCCESS ? ErrorInvalidFunction : firstError;
    }
}

/// <summary>
/// Asks WinRT for the device's RFCOMM services, which makes the stack raise an
/// ACL link as a side effect.
/// </summary>
/// <remarks>
/// Measured behaviour against the Denon: the link comes up within about three
/// seconds and then drops again about three seconds later, because the device
/// exposes no RFCOMM services and nothing holds the link open. Enough to wake a
/// device, not enough to connect audio. Kept in the chain because it is the only
/// thing observed to raise a link at all, and because a device that does expose
/// RFCOMM services will hold.
/// </remarks>
public sealed class RfcommAclLinkStrategy : ILinkStrategy
{
    /// <summary>ERROR_NOT_FOUND.</summary>
    private const uint ErrorNotFound = 1168;

    /// <summary>ERROR_DEVICE_NOT_CONNECTED.</summary>
    private const uint ErrorDeviceNotConnected = 1167;

    /// <inheritdoc />
    public string Name => "WinRT RFCOMM";

    /// <inheritdoc />
    public async Task<uint> ConnectAsync(PairedDevice device, CancellationToken cancellationToken)
    {
        try
        {
            using var winrt = await BluetoothDevice
                .FromBluetoothAddressAsync(device.Address.Value)
                .AsTask(cancellationToken).ConfigureAwait(false);

            if (winrt is null) return ErrorNotFound;

            // The query itself is the point - it forces the ACL link up.
            await winrt.GetRfcommServicesAsync(BluetoothCacheMode.Uncached)
                .AsTask(cancellationToken).ConfigureAwait(false);

            return ERROR_SUCCESS;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // The WinRT surface throws COMException for an unreachable device
            // rather than returning a status.
            return ErrorDeviceNotConnected;
        }
    }

    /// <summary>
    /// Not a disconnect mechanism - releasing the reference does not reliably
    /// drop a link Windows is holding for its own reasons.
    /// </summary>
    public Task<uint> DisconnectAsync(PairedDevice device, CancellationToken cancellationToken)
        => Task.FromResult(ErrorNotFound);
}
