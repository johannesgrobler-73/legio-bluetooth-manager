using System.Runtime.InteropServices;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Interop;

/// <summary>
/// Opens handles to the machine's local Bluetooth radios.
/// </summary>
/// <remarks>
/// Most BluetoothAPIs functions accept a NULL radio handle to mean "all
/// radios". BluetoothSetServiceState does not - it returns
/// ERROR_INVALID_PARAMETER (87) for NULL and needs a real handle. Found the
/// hard way: the Phase 0 probe failed against a live Denon with exactly that.
/// </remarks>
internal sealed class LocalRadios : IDisposable
{
    private readonly List<IntPtr> _handles = [];
    private bool _disposed;

    private LocalRadios() { }

    public IReadOnlyList<IntPtr> Handles => _handles;

    /// <summary>Opens every local radio. Dispose closes them all.</summary>
    public static LocalRadios Open()
    {
        var radios = new LocalRadios();
        var parameters = new BLUETOOTH_FIND_RADIO_PARAMS
        {
            dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>()
        };

        var find = BluetoothFindFirstRadio(ref parameters, out var handle);
        if (find == IntPtr.Zero) return radios;

        try
        {
            do
            {
                if (handle != IntPtr.Zero) radios._handles.Add(handle);
            }
            while (BluetoothFindNextRadio(find, out handle));
        }
        finally
        {
            BluetoothFindRadioClose(find);
        }

        return radios;
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var handle in _handles) CloseHandle(handle);
        _handles.Clear();
        _disposed = true;
    }
}
