using BtFlick.Core.Model;
using BtFlick.Core.Diagnostics;
using BtFlick.Core.Services;
using BtFlick.Diagnostics;

internal static class Program
{
    [MTAThread]
    private static async Task<int> Main(string[] args)
    {
        DiagnosticOptions options;
        try
        {
            options = DiagnosticOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"btflick-diag: {ex.Message}");
            Console.Error.WriteLine("Run with --help for usage.");
            return 2;
        }

        if (options.ShowHelp)
        {
            Console.WriteLine(DiagnosticOptions.HelpText);
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            // Stop cleanly so the verdict still prints and the CSV is closed.
            e.Cancel = true;
            Console.WriteLine();
            Console.WriteLine("Stopping - writing verdict...");
            cancellation.Cancel();
        };

        try
        {
            return await RunAsync(options, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"btflick-diag: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunAsync(DiagnosticOptions options, CancellationToken cancellationToken)
    {
        var enumerator = new PairedDeviceEnumerator();
        var paired = enumerator.Enumerate();

        if (paired.Count == 0)
        {
            Console.Error.WriteLine("No paired Bluetooth devices found. Is the radio on?");
            return 1;
        }

        var targets = SelectTargets(paired, options);
        if (targets.Count == 0)
        {
            Console.Error.WriteLine(
                options.Device is null
                    ? "No paired audio devices found. Use --device to name one explicitly."
                    : $"No paired device matches '{options.Device}'.");
            Console.Error.WriteLine("Paired devices:");
            foreach (var device in paired) Console.Error.WriteLine($"  {device.Address}  {device.Name}");
            return 1;
        }

        if (options.SelfTest)
        {
            foreach (var device in targets)
            {
                Console.WriteLine(RadioSelfTest.Run(device, options.AttemptConnect));
                if (options.AttemptConnect)
                    Console.WriteLine(await ConnectStrategyProbe.RunAsync(device).ConfigureAwait(false));

                if (options.Lifecycle)
                    Console.WriteLine(await LinkLifecycleProbe
                        .RunAsync(device, enumerator).ConfigureAwait(false));

                if (options.AudioProbe)
                    Console.WriteLine(await AudioEndpointProbe
                        .RunAsync(device, enumerator).ConfigureAwait(false));

                if (options.AttemptDisconnect)
                    Console.WriteLine(await DisconnectStrategyProbe
                        .RunAsync(device, enumerator).ConfigureAwait(false));
            }

            return 0;
        }

        using var log = new ProbeLog(options.OutputPath);
        var session = new StandbySession(targets, enumerator, log, options);

        Console.WriteLine($"btflick-diag - watching {targets.Count} device(s) for {options.Duration}");
        foreach (var device in targets) Console.WriteLine($"  {device.Address}  {device.Name}");
        Console.WriteLine($"Log: {log.Path}");
        Console.WriteLine(options.NoProbe
            ? "Observe-only mode - no connect attempts will be made."
            : $"Probing every {options.ProbeInterval}. Leave the device alone for a clean result.");
        Console.WriteLine("Press Ctrl+C to stop early and print the verdict.");
        Console.WriteLine();

        await session.RunAsync(cancellationToken).ConfigureAwait(false);

        Console.WriteLine();
        Console.WriteLine(StandbyVerdict.Analyse(log.Records).Report());
        Console.WriteLine($"Full log written to {log.Path}");
        return 0;
    }

    private static IReadOnlyList<PairedDevice> SelectTargets(
        IReadOnlyList<PairedDevice> paired, DiagnosticOptions options)
    {
        if (options.Device is null) return paired.Where(d => d.IsAudioDevice).ToList();

        if (BluetoothAddress.TryParse(options.Device, out var address))
        {
            var byAddress = paired.Where(d => d.Address == address).ToList();
            if (byAddress.Count > 0) return byAddress;
        }

        return paired
            .Where(d => d.Name.Contains(options.Device, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
    }
}
