using System.ComponentModel;
using System.Runtime.InteropServices;
using BtFlick.Core.Interop;
using BtFlick.Core.Model;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Services;

/// <summary>
/// Reads the radio's list of paired devices. This is a cache lookup, not a
/// radio inquiry - it returns in milliseconds and never disturbs an active
/// link, so it is safe to call on demand.
/// </summary>
public interface IPairedDeviceEnumerator
{
    IReadOnlyList<PairedDevice> Enumerate();

    /// <summary>
    /// Re-reads one device straight from the radio. Returns null if the device
    /// is no longer paired.
    /// </summary>
    PairedDevice? Refresh(BluetoothAddress address);
}

/// <inheritdoc />
public sealed class PairedDeviceEnumerator : IPairedDeviceEnumerator
{
    /// <inheritdoc />
    public IReadOnlyList<PairedDevice> Enumerate()
    {
        var search = new BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
            fReturnAuthenticated = true,
            fReturnRemembered = true,
            fReturnUnknown = false,
            fReturnConnected = true,
            // An inquiry takes ~10s per scan and can stall audio on an active
            // link. We only ever want what the radio already knows.
            fIssueInquiry = false,
            cTimeoutMultiplier = 0,
            hRadio = IntPtr.Zero
        };

        var info = BLUETOOTH_DEVICE_INFO.Create();
        var devices = new List<PairedDevice>();

        var find = BluetoothFindFirstDevice(ref search, ref info);
        if (find == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            // No paired devices at all is a normal, empty result - not a fault.
            if (error is ERROR_NO_MORE_ITEMS or ERROR_SUCCESS) return devices;
            throw new Win32Exception(error, "BluetoothFindFirstDevice failed.");
        }

        try
        {
            do
            {
                devices.Add(ToPairedDevice(info));
                info = BLUETOOTH_DEVICE_INFO.Create();
            }
            while (BluetoothFindNextDevice(find, ref info));
        }
        finally
        {
            BluetoothFindDeviceClose(find);
        }

        return devices;
    }

    /// <inheritdoc />
    public PairedDevice? Refresh(BluetoothAddress address)
    {
        var info = BLUETOOTH_DEVICE_INFO.Create();
        info.Address = new BLUETOOTH_ADDRESS { ullLong = address.Value };

        var result = BluetoothGetDeviceInfo(IntPtr.Zero, ref info);
        if (result == ERROR_SUCCESS) return ToPairedDevice(info);

        // ERROR_NOT_FOUND (1168) - unpaired since we last looked.
        if (result == 1168) return null;
        throw new Win32Exception((int)result, "BluetoothGetDeviceInfo failed.");
    }

    private static PairedDevice ToPairedDevice(in BLUETOOTH_DEVICE_INFO info) => new()
    {
        Address = new BluetoothAddress(info.Address.ullLong),
        Name = string.IsNullOrWhiteSpace(info.szName)
            ? new BluetoothAddress(info.Address.ullLong).ToString()
            : info.szName.Trim(),
        ClassOfDevice = info.ulClassofDevice,
        IsConnected = info.fConnected,
        IsEnumerated = true,
        LastSeen = info.stLastSeen.ToDateTimeOffset(),
        LastUsed = info.stLastUsed.ToDateTimeOffset()
    };
}
