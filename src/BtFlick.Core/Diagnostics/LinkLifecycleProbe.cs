using System.ComponentModel;
using System.Text;
using BtFlick.Core.Interop;
using BtFlick.Core.Model;
using BtFlick.Core.Services;
using Windows.Devices.Bluetooth;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Diagnostics;

/// <summary>
/// The decisive Phase 2 experiment: connect, hold, release, disconnect - and
/// report what the radio thinks at every step.
/// </summary>
/// <remarks>
/// The two questions it answers are the ones that decide the design:
/// does the link survive releasing the WinRT device object (if not, the app has
/// to hold every reference for as long as the device is meant to stay
/// connected), and does SetServiceState(DISABLE) actually drop a live link
/// (rather than merely returning success against an already-dead one).
/// </remarks>
public static class LinkLifecycleProbe
{
    public static async Task<string> RunAsync(
        PairedDevice device, IPairedDeviceEnumerator enumerator)
    {
        var report = new StringBuilder();
        report.AppendLine("=== link lifecycle probe ===");
        report.AppendLine($"Target {device.Address} {device.Name}");
        report.AppendLine($"radio says connected: {Connected(enumerator, device)}");
        report.AppendLine();

        // Step 1 - connect, and keep the WinRT object alive.
        report.AppendLine("-- connect via WinRT, holding the reference --");
        BluetoothDevice? winrt = null;
        try
        {
            winrt = await BluetoothDevice
                .FromBluetoothAddressAsync(device.Address.Value).AsTask().ConfigureAwait(false);
            if (winrt is null) return report.Append("  FromBluetoothAddressAsync returned null").ToString();

            var services = await winrt.GetRfcommServicesAsync(BluetoothCacheMode.Uncached)
                .AsTask().ConfigureAwait(false);
            report.AppendLine($"  GetRfcommServicesAsync -> {services.Services.Count} service(s), " +
                              $"status={winrt.ConnectionStatus}");

            for (var i = 1; i <= 5; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                report.AppendLine($"  +{i * 3,2}s held   radio={Connected(enumerator, device)} " +
                                  $"winrt={winrt.ConnectionStatus}");
            }

            // Step 2 - drop our reference and see whether Windows keeps the link
            // up on its own. This is what decides whether the tray app has to
            // hold a handle per connected device.
            report.AppendLine();
            report.AppendLine("-- releasing the WinRT reference --");
            winrt.Dispose();
            winrt = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();

            for (var i = 1; i <= 4; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                report.AppendLine($"  +{i * 3,2}s released  radio={Connected(enumerator, device)}");
            }

            // Step 3 - tear it down natively, and confirm the radio agrees.
            report.AppendLine();
            report.AppendLine("-- BluetoothSetServiceState(DISABLE) against a live link --");
            report.AppendLine($"  before: radio={Connected(enumerator, device)}");
            report.AppendLine(Disable(device));

            for (var i = 1; i <= 4; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                report.AppendLine($"  +{i * 2,2}s  radio={Connected(enumerator, device)}");
            }
        }
        catch (Exception ex)
        {
            report.AppendLine($"  threw {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            winrt?.Dispose();
        }

        return report.ToString();
    }

    private static bool? Connected(IPairedDeviceEnumerator enumerator, PairedDevice device)
        => enumerator.Refresh(device.Address)?.IsConnected;

    private static string Disable(PairedDevice device)
    {
        using var radios = LocalRadios.Open();
        if (radios.Handles.Count == 0) return "  no local radio";

        var radio = radios.Handles[0];
        var info = BLUETOOTH_DEVICE_INFO.Create();
        info.Address = new BLUETOOTH_ADDRESS { ullLong = device.Address.Value };
        if (BluetoothGetDeviceInfo(radio, ref info) != ERROR_SUCCESS) return "  GetDeviceInfo failed";

        var lines = new StringBuilder();
        foreach (var (name, guid) in new (string, Guid)[]
                 {
                     ("AudioSink", BluetoothServiceClass.AudioSink),
                     ("AVRCP", BluetoothServiceClass.AvRemoteControl),
                 })
        {
            var service = guid;
            var result = BluetoothSetServiceState(
                radio, ref info, ref service, BLUETOOTH_SERVICE_DISABLE);
            lines.AppendLine($"  DISABLE {name}: " +
                             (result == ERROR_SUCCESS
                                 ? "OK"
                                 : $"error {result} ({new Win32Exception((int)result).Message.TrimEnd('.')})"));
        }

        return lines.ToString().TrimEnd();
    }
}
