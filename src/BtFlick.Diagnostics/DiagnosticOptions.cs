using System.Globalization;
using System.Text.RegularExpressions;

namespace BtFlick.Diagnostics;

/// <summary>Parsed command line for the Phase 0 standby diagnostic.</summary>
public sealed partial class DiagnosticOptions
{
    /// <summary>Device name substring or address. Empty means every audio device.</summary>
    public string? Device { get; private set; }

    public bool AllAudio { get; private set; }

    /// <summary>How often to actively probe with a connect attempt.</summary>
    public TimeSpan ProbeInterval { get; private set; } = TimeSpan.FromMinutes(30);

    /// <summary>Total run length. The interesting data starts after a few hours idle.</summary>
    public TimeSpan Duration { get; private set; } = TimeSpan.FromHours(12);

    public string OutputPath { get; private set; } =
        Path.Combine(AppContext.BaseDirectory, "standby-log.csv");

    /// <summary>Observe only. No connect attempts, so nothing perturbs the device.</summary>
    public bool NoProbe { get; private set; }

    /// <summary>
    /// Disconnect again after a successful probe, to leave the device idling as
    /// it was. Without this a probe resets the very idle timer being measured.
    /// </summary>
    public bool Restore { get; private set; } = true;

    public bool ShowHelp { get; private set; }

    /// <summary>
    /// Walk the native call chain and report what each step returns, instead of
    /// running the standby experiment.
    /// </summary>
    public bool SelfTest { get; private set; }

    /// <summary>Let the self-test actually attempt a connect, not just inspect.</summary>
    public bool AttemptConnect { get; private set; }

    /// <summary>With --selftest, probe what actually tears a live link down.</summary>
    public bool AttemptDisconnect { get; private set; }

    /// <summary>Run the full connect / hold / release / disconnect experiment.</summary>
    public bool Lifecycle { get; private set; }

    /// <summary>Probe whether opening the audio endpoint establishes the link.</summary>
    public bool AudioProbe { get; private set; }

    public static DiagnosticOptions Parse(string[] args)
    {
        var options = new DiagnosticOptions();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string Next(string name) => i + 1 < args.Length
                ? args[++i]
                : throw new ArgumentException($"{name} needs a value.");

            switch (arg.ToLowerInvariant())
            {
                case "--device" or "-d": options.Device = Next(arg); break;
                case "--all-audio": options.AllAudio = true; break;
                case "--interval" or "-i": options.ProbeInterval = ParseDuration(Next(arg)); break;
                case "--duration": options.Duration = ParseDuration(Next(arg)); break;
                case "--out" or "-o": options.OutputPath = Path.GetFullPath(Next(arg)); break;
                case "--no-probe": options.NoProbe = true; break;
                case "--no-restore": options.Restore = false; break;
                case "--selftest": options.SelfTest = true; break;
                case "--connect": options.AttemptConnect = true; break;
                case "--disconnect": options.AttemptDisconnect = true; break;
                case "--lifecycle": options.Lifecycle = true; break;
                case "--audio": options.AudioProbe = true; break;
                case "--help" or "-h" or "-?": options.ShowHelp = true; break;
                default: throw new ArgumentException($"Unknown argument '{arg}'.");
            }
        }

        if (options.Device is null && !options.AllAudio && !options.ShowHelp)
            options.AllAudio = true;

        if (options.ProbeInterval < TimeSpan.FromMinutes(1))
            throw new ArgumentException("--interval must be at least 1m.");

        return options;
    }

    /// <summary>Accepts 90s, 30m, 12h, or a bare number of minutes.</summary>
    internal static TimeSpan ParseDuration(string text)
    {
        var match = DurationPattern().Match(text.Trim());
        if (!match.Success) throw new ArgumentException($"Cannot read duration '{text}'.");

        var value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return match.Groups[2].Value.ToLowerInvariant() switch
        {
            "s" => TimeSpan.FromSeconds(value),
            "h" => TimeSpan.FromHours(value),
            "d" => TimeSpan.FromDays(value),
            _ => TimeSpan.FromMinutes(value)
        };
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*([smhd]?)$", RegexOptions.IgnoreCase)]
    private static partial Regex DurationPattern();

    public const string HelpText = """
        btflick-diag - Phase 0 standby diagnostic

        Answers one question: does the target device stay reachable while it is
        "asleep"? If the endpoint disappears and connects fail, no software
        watchdog can help and Phase 4 should not be built as designed.

        Usage:
          btflick-diag [options]

        Options:
          -d, --device <name|address>  Device name substring or BD_ADDR.
              --all-audio              Watch every paired audio device (default).
          -i, --interval <dur>         Active probe interval. Default 30m.
              --duration <dur>         Total run length. Default 12h.
          -o, --out <path>             CSV log path. Default standby-log.csv.
              --no-probe               Observe only, never attempt a connect.
              --no-restore             Leave the device connected after a probe.
              --selftest               Report what each native call returns and exit.
              --connect                With --selftest, actually attempt the connect.
              --lifecycle              With --selftest, run the full connect /
                                       hold / release / disconnect experiment.
          -h, --help                   Show this help.

        Durations accept 90s, 30m, 12h, 1d. A bare number means minutes.

        Suggested first run - leave it overnight, do not touch the device:
          btflick-diag --device "Denon" --interval 30m --duration 12h

        When a connect fails and you need to know which native call rejected it:
          btflick-diag --device "Denon" --selftest --connect
        """;
}
