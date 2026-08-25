using System.ComponentModel;
using System.Text;
using BtFlick.Core.Interop;
using BtFlick.Core.Model;
using BtFlick.Core.Services;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Diagnostics;

/// <summary>
/// Tries every candidate way of bringing up a link to a paired classic device
/// and reports which one the local stack actually accepts.
/// </summary>
/// <remarks>
/// Exists because BluetoothSetServiceState, which the brief assumed would do
/// the job, returns ERROR_INVALID_PARAMETER for A2DP on current Windows builds.
/// The right replacement is a question about this machine's stack, not
/// something to settle from documentation, so it is settled by measurement.
/// </remarks>
public static class ConnectStrategyProbe
{
    /// <summary>Every service GUID worth trying against SetServiceState.</summary>
    private static readonly (string Name, Guid Guid)[] Candidates =
    [
        ("Headset            00001108", new Guid("00001108-0000-1000-8000-00805F9B34FB")),
        ("AudioSource        0000110A", new Guid("0000110A-0000-1000-8000-00805F9B34FB")),
        ("AudioSink          0000110B", new Guid("0000110B-0000-1000-8000-00805F9B34FB")),
        ("AVRemoteControl    0000110C", new Guid("0000110C-0000-1000-8000-00805F9B34FB")),
        ("AVRemoteCtrlTarget 0000110E", new Guid("0000110E-0000-1000-8000-00805F9B34FB")),
        ("AdvancedAudio      0000110D", new Guid("0000110D-0000-1000-8000-00805F9B34FB")),
        ("Handsfree          0000111E", new Guid("0000111E-0000-1000-8000-00805F9B34FB")),
        ("HandsfreeAudioGw   0000111F", new Guid("0000111F-0000-1000-8000-00805F9B34FB")),
        ("GenericAudio       00001203", new Guid("00001203-0000-1000-8000-00805F9B34FB")),
    ];

    public static async Task<string> RunAsync(PairedDevice device)
    {
        var report = new StringBuilder();
        report.AppendLine("=== connect strategy probe ===");
        report.AppendLine($"Target {device.Address} {device.Name}");
        report.AppendLine();

        report.AppendLine("-- BluetoothSetServiceState, every candidate GUID --");
        using (var radios = LocalRadios.Open())
        {
            if (radios.Handles.Count == 0)
            {
                report.AppendLine("  no local radio");
            }
            else
            {
                var radio = radios.Handles[0];
                var info = BLUETOOTH_DEVICE_INFO.Create();
                info.Address = new BLUETOOTH_ADDRESS { ullLong = device.Address.Value };

                if (BluetoothGetDeviceInfo(radio, ref info) != ERROR_SUCCESS)
                {
                    report.AppendLine("  GetDeviceInfo failed");
                }
                else
                {
                    foreach (var (name, guid) in Candidates)
                    {
                        var service = guid;
                        var result = BluetoothSetServiceState(
                            radio, ref info, ref service, BLUETOOTH_SERVICE_ENABLE);
                        report.AppendLine($"  {name}  {Describe(result)}");
                    }
                }
            }
        }

        report.AppendLine();
        report.AppendLine("-- WinRT BluetoothDevice --");
        report.AppendLine(await ProbeWinRtAsync(device).ConfigureAwait(false));

        return report.ToString();
    }

    /// <summary>
    /// Asking WinRT for a device's RFCOMM services makes the stack bring up an
    /// ACL link as a side effect. For a paired audio device Windows then starts
    /// A2DP itself, which is why this is worth measuring against the native call.
    /// </summary>
    private static async Task<string> ProbeWinRtAsync(PairedDevice device)
    {
        var lines = new StringBuilder();
        try
        {
            var winrt = await BluetoothDevice
                .FromBluetoothAddressAsync(device.Address.Value).AsTask().ConfigureAwait(false);

            if (winrt is null) return "  FromBluetoothAddressAsync returned null";

            lines.AppendLine($"  device      '{winrt.Name}' status={winrt.ConnectionStatus}");

            var services = await winrt.GetRfcommServicesAsync(BluetoothCacheMode.Uncached)
                .AsTask().ConfigureAwait(false);

            lines.AppendLine($"  GetRfcommServicesAsync -> {services.Services.Count} service(s)");
            foreach (var service in services.Services.Take(8))
                lines.AppendLine($"    {service.ServiceId.Uuid}");

            // The link comes up asynchronously; give the stack a moment before
            // reading the status back.
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            lines.Append($"  status after -> {winrt.ConnectionStatus}");
        }
        catch (Exception ex)
        {
            lines.Append($"  threw {ex.GetType().Name}: {ex.Message}");
        }

        return lines.ToString();
    }

    private static string Describe(uint code)
        => code == ERROR_SUCCESS
            ? "OK"
            : $"error {code} ({new Win32Exception((int)code).Message.TrimEnd('.')})";
}
