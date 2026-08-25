using System.Text;
using BtFlick.Core.Model;
using BtFlick.Core.Services;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Windows.Media.Devices;
using Windows.Media.Render;

namespace BtFlick.Core.Diagnostics;

/// <summary>
/// Tests whether opening the device's audio render endpoint is what brings up
/// the A2DP link.
/// </summary>
/// <remarks>
/// The earlier probes established that BluetoothSetServiceState cannot enable
/// A2DP on current Windows, and that an RFCOMM query only raises a transient
/// ACL link. That points at the audio stack: Windows connects a paired audio
/// device when something actually wants to play to it. AudioGraph is the
/// documented WinRT way to open an endpoint without hand-rolling WASAPI COM.
/// </remarks>
public static class AudioEndpointProbe
{
    public static async Task<string> RunAsync(
        PairedDevice device, IPairedDeviceEnumerator enumerator)
    {
        var report = new StringBuilder();
        report.AppendLine("=== audio endpoint probe ===");
        report.AppendLine($"Target {device.Address} {device.Name}");
        report.AppendLine($"radio says connected: {Connected(enumerator, device)}");
        report.AppendLine();

        DeviceInformationCollection endpoints;
        try
        {
            endpoints = await DeviceInformation
                .FindAllAsync(MediaDevice.GetAudioRenderSelector()).AsTask().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return report.Append($"  endpoint enumeration threw {ex.GetType().Name}: {ex.Message}").ToString();
        }

        report.AppendLine($"-- {endpoints.Count} audio render endpoint(s) --");
        foreach (var endpoint in endpoints)
            report.AppendLine($"  '{endpoint.Name}' enabled={endpoint.IsEnabled}");

        // Match on the device name; the endpoint is titled after the device.
        var match = endpoints.FirstOrDefault(
            e => e.Name.Contains(device.Name, StringComparison.CurrentCultureIgnoreCase));

        if (match is null)
        {
            report.AppendLine();
            report.AppendLine("  no render endpoint matches this device while it is disconnected.");
            report.AppendLine("  Windows only publishes the endpoint once the link is up, so this");
            report.AppendLine("  route cannot be used to establish it.");
            return report.ToString();
        }

        report.AppendLine();
        report.AppendLine($"-- opening AudioGraph on '{match.Name}' --");
        AudioGraph? graph = null;
        try
        {
            var settings = new AudioGraphSettings(AudioRenderCategory.Media)
            {
                PrimaryRenderDevice = match
            };

            var created = await AudioGraph.CreateAsync(settings).AsTask().ConfigureAwait(false);
            report.AppendLine($"  CreateAsync -> {created.Status}");
            if (created.Status != AudioGraphCreationStatus.Success)
                return report.ToString();

            graph = created.Graph;
            var output = await graph.CreateDeviceOutputNodeAsync().AsTask().ConfigureAwait(false);
            report.AppendLine($"  CreateDeviceOutputNodeAsync -> {output.Status}");
            if (output.Status != AudioDeviceNodeCreationStatus.Success)
                return report.ToString();

            graph.Start();
            report.AppendLine("  graph started");

            for (var i = 1; i <= 5; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                report.AppendLine($"  +{i * 3,2}s open     radio={Connected(enumerator, device)}");
            }

            graph.Stop();
            graph.Dispose();
            graph = null;

            for (var i = 1; i <= 3; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                report.AppendLine($"  +{i * 3,2}s closed   radio={Connected(enumerator, device)}");
            }
        }
        catch (Exception ex)
        {
            report.AppendLine($"  threw {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            graph?.Dispose();
        }

        return report.ToString();
    }

    private static bool? Connected(IPairedDeviceEnumerator enumerator, PairedDevice device)
        => enumerator.Refresh(device.Address)?.IsConnected;
}
