using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using BtFlick.Core.Interop;
using BtFlick.Core.Model;
using BtFlick.Core.Services;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Diagnostics;

/// <summary>
/// Walks the native call chain one step at a time and reports what each step
/// returns. When a connect fails with a bare Win32 code there is otherwise no
/// way to tell which of the three calls involved actually rejected it.
/// </summary>
public static class RadioSelfTest
{
    /// <summary>
    /// Runs every step against <paramref name="device"/> without changing its
    /// state, except for the final service-enable attempt when
    /// <paramref name="attemptConnect"/> is set.
    /// </summary>
    public static string Run(PairedDevice device, bool attemptConnect)
    {
        var report = new StringBuilder();
        report.AppendLine("=== btflick radio self-test ===");
        report.AppendLine($"Process            {(Environment.Is64BitProcess ? "x64" : "x86")}");
        report.AppendLine($"BLUETOOTH_DEVICE_INFO   {Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>()} bytes (expect 560 on x64)");
        report.AppendLine($"BLUETOOTH_DEVICE_SEARCH {Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>()} bytes");
        report.AppendLine($"Target             {device.Address} {device.Name}");
        report.AppendLine($"Audio device       {device.IsAudioDevice} (class 0x{device.ClassOfDevice:X6})");
        report.AppendLine();

        // Step 1 - the NULL-radio lookup, which is what enumeration uses.
        var info = BLUETOOTH_DEVICE_INFO.Create();
        info.Address = new BLUETOOTH_ADDRESS { ullLong = device.Address.Value };
        var nullLookup = BluetoothGetDeviceInfo(IntPtr.Zero, ref info);
        report.AppendLine($"GetDeviceInfo(NULL)     {Describe(nullLookup)}");
        if (nullLookup == ERROR_SUCCESS)
            report.AppendLine($"  name='{info.szName}' connected={info.fConnected} remembered={info.fRemembered}");

        // Step 2 - the radios themselves.
        using var radios = LocalRadios.Open();
        report.AppendLine($"Local radios            {radios.Handles.Count}");
        if (radios.Handles.Count == 0)
        {
            report.AppendLine("  no radio handle - is Bluetooth switched on?");
            return report.ToString();
        }

        var services = device.IsAudioDevice
            ? BluetoothServiceClass.AudioProfile
            : [BluetoothServiceClass.AudioSink];

        for (var i = 0; i < radios.Handles.Count; i++)
        {
            var radio = radios.Handles[i];
            report.AppendLine();
            report.AppendLine($"Radio #{i} (handle 0x{radio.ToInt64():X})");

            var radioInfo = BLUETOOTH_DEVICE_INFO.Create();
            radioInfo.Address = new BLUETOOTH_ADDRESS { ullLong = device.Address.Value };
            var lookup = BluetoothGetDeviceInfo(radio, ref radioInfo);
            report.AppendLine($"  GetDeviceInfo(radio)  {Describe(lookup)}");
            if (lookup != ERROR_SUCCESS) continue;

            report.AppendLine(
                $"  name='{radioInfo.szName}' connected={radioInfo.fConnected} " +
                $"authenticated={radioInfo.fAuthenticated} remembered={radioInfo.fRemembered}");

            if (!attemptConnect)
            {
                report.AppendLine("  (skipping SetServiceState - pass --connect to try it)");
                continue;
            }

            foreach (var service in services)
            {
                var guid = service;
                var result = BluetoothSetServiceState(
                    radio, ref radioInfo, ref guid, BLUETOOTH_SERVICE_ENABLE);
                report.AppendLine($"  SetServiceState {Name(service)}  {Describe(result)}");
            }

            // The same call against a NULL radio, for comparison. Documented as
            // "all radios" elsewhere in the API but rejected here.
            var nullGuid = services[0];
            var nullResult = BluetoothSetServiceState(
                IntPtr.Zero, ref radioInfo, ref nullGuid, BLUETOOTH_SERVICE_ENABLE);
            report.AppendLine($"  SetServiceState via NULL radio  {Describe(nullResult)}");
        }

        return report.ToString();
    }

    private static string Describe(uint code)
        => code == ERROR_SUCCESS
            ? "OK"
            : $"error {code} ({new Win32Exception((int)code).Message.TrimEnd('.')})";

    private static string Name(Guid service)
        => service == BluetoothServiceClass.AudioSink ? "A2DP-sink"
            : service == BluetoothServiceClass.AvRemoteControl ? "AVRCP"
            : service == BluetoothServiceClass.Handsfree ? "hands-free"
            : service.ToString();
}
