using System.ComponentModel;
using System.Text;
using BtFlick.Core.Interop;
using BtFlick.Core.Model;
using BtFlick.Core.Services;
using Windows.Devices.Bluetooth;
using static BtFlick.Core.Interop.NativeMethods;

namespace BtFlick.Core.Diagnostics;

/// <summary>
/// Companion to <see cref="ConnectStrategyProbe"/>: works out what actually
/// tears a link down on this machine. Run it while the device is connected.
/// </summary>
public static class DisconnectStrategyProbe
{
    public static async Task<string> RunAsync(
        PairedDevice device, IPairedDeviceEnumerator enumerator)
    {
        var report = new StringBuilder();
        report.AppendLine("=== disconnect strategy probe ===");
        report.AppendLine($"Target {device.Address} {device.Name}");
        report.AppendLine($"Connected at start: {enumerator.Refresh(device.Address)?.IsConnected}");
        report.AppendLine();

        report.AppendLine("-- BluetoothSetServiceState(DISABLE) --");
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

                if (BluetoothGetDeviceInfo(radio, ref info) == ERROR_SUCCESS)
                {
                    foreach (var (name, guid) in new (string, Guid)[]
                             {
                                 ("AudioSink  0000110B", BluetoothServiceClass.AudioSink),
                                 ("AVRCP      0000110C", BluetoothServiceClass.AvRemoteControl),
                             })
                    {
                        var service = guid;
                        var result = BluetoothSetServiceState(
                            radio, ref info, ref service, BLUETOOTH_SERVICE_DISABLE);
                        report.AppendLine($"  {name}  {Describe(result)}");
                    }
                }
            }
        }

        await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        report.AppendLine($"  connected after: {enumerator.Refresh(device.Address)?.IsConnected}");

        report.AppendLine();
        report.AppendLine("-- releasing the WinRT device object --");
        try
        {
            var winrt = await BluetoothDevice
                .FromBluetoothAddressAsync(device.Address.Value).AsTask().ConfigureAwait(false);
            if (winrt is null)
            {
                report.AppendLine("  FromBluetoothAddressAsync returned null");
            }
            else
            {
                report.AppendLine($"  status before dispose: {winrt.ConnectionStatus}");
                winrt.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
                report.AppendLine($"  connected after dispose: {enumerator.Refresh(device.Address)?.IsConnected}");
            }
        }
        catch (Exception ex)
        {
            report.AppendLine($"  threw {ex.GetType().Name}: {ex.Message}");
        }

        return report.ToString();
    }

    private static string Describe(uint code)
        => code == ERROR_SUCCESS
            ? "OK"
            : $"error {code} ({new Win32Exception((int)code).Message.TrimEnd('.')})";
}
