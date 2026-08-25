using System.Text;
using BtFlick.Core.Services;

namespace BtFlick.Diagnostics;

public enum WatchdogViability
{
    /// <summary>Too few probes after a meaningful idle period to say anything.</summary>
    Inconclusive,

    /// <summary>
    /// The device stayed reachable and connects succeeded after long idle.
    /// A watchdog can close the loop - build Phase 4 as designed.
    /// </summary>
    Viable,

    /// <summary>
    /// Connects succeeded some of the time. A watchdog helps but will not be
    /// reliable; bounded retry matters more than the brief assumed.
    /// </summary>
    Partial,

    /// <summary>
    /// The radio went unreachable and connects failed. No software fix can wake
    /// it - the widget is a one-click shortcut only, and Phase 4 as designed is
    /// not worth building.
    /// </summary>
    NotViable,

    /// <summary>
    /// Every probe was rejected by the local stack rather than ignored by the
    /// device, so none of them ever reached it. This says nothing about standby
    /// at all - see docs/phase-2-findings.md.
    /// </summary>
    ConnectMechanismUnavailable
}

/// <summary>
/// Turns a standby log into the yes/no answer Phase 0 exists to produce.
/// </summary>
public sealed record StandbyVerdict
{
    /// <summary>Probes that ran after the device had idled at least this long carry the weight.</summary>
    public static readonly TimeSpan MeaningfulIdle = TimeSpan.FromMinutes(45);

    public required WatchdogViability Viability { get; init; }
    public required int TotalProbes { get; init; }
    public required int MeaningfulProbes { get; init; }
    public required int MeaningfulSuccesses { get; init; }
    public required int TimeOuts { get; init; }

    /// <summary>Probes the local stack refused outright, as opposed to timing out.</summary>
    public required int Rejected { get; init; }
    public required int DisappearedEvents { get; init; }
    public required TimeSpan LongestIdleWithSuccess { get; init; }
    public required TimeSpan ObservationSpan { get; init; }

    public double MeaningfulSuccessRate
        => MeaningfulProbes == 0 ? 0 : (double)MeaningfulSuccesses / MeaningfulProbes;

    public static StandbyVerdict Analyse(IReadOnlyList<ProbeRecord> records)
    {
        var probes = records.Where(r => r.Outcome is not null).ToList();
        var meaningful = probes.Where(r => r.IdleBefore >= MeaningfulIdle).ToList();
        var successes = meaningful
            .Where(r => r.Outcome is ConnectionOutcome.Connected)
            .ToList();

        var span = records.Count < 2
            ? TimeSpan.Zero
            : records.Max(r => r.Timestamp) - records.Min(r => r.Timestamp);

        var rejected = probes.Count(r => r.Outcome is ConnectionOutcome.Failed);

        // Two probes past the idle threshold is the floor for any claim.
        var rate = meaningful.Count == 0 ? 0d : (double)successes.Count / meaningful.Count;
        var viability =
            // A probe the stack refused never reached the device, so it says
            // nothing about whether the device was reachable. Reporting these as
            // NOT VIABLE would blame the speaker for a local defect.
            probes.Count > 0 && rejected == probes.Count
                ? WatchdogViability.ConnectMechanismUnavailable
                : meaningful.Count < 2
                    ? WatchdogViability.Inconclusive
                    : rate switch
                    {
                        >= 0.8 => WatchdogViability.Viable,
                        >= 0.2 => WatchdogViability.Partial,
                        _ => WatchdogViability.NotViable
                    };

        return new StandbyVerdict
        {
            Viability = viability,
            TotalProbes = probes.Count,
            MeaningfulProbes = meaningful.Count,
            MeaningfulSuccesses = successes.Count,
            TimeOuts = probes.Count(r => r.Outcome is ConnectionOutcome.TimedOut),
            Rejected = rejected,
            DisappearedEvents = records.Count(r => r.Event == "disappeared"),
            LongestIdleWithSuccess = successes.Count == 0
                ? TimeSpan.Zero
                : successes.Max(r => r.IdleBefore ?? TimeSpan.Zero),
            ObservationSpan = span
        };
    }

    /// <summary>Human-readable conclusion, printed at the end of a run.</summary>
    public string Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Phase 0 standby verdict ===");
        sb.AppendLine($"Observed over          {Describe(ObservationSpan)}");
        sb.AppendLine($"Probes                 {TotalProbes} total, {MeaningfulProbes} after >={Describe(MeaningfulIdle)} idle");
        sb.AppendLine($"Succeeded when idle    {MeaningfulSuccesses}/{MeaningfulProbes} ({MeaningfulSuccessRate:P0})");
        sb.AppendLine($"Timed out              {TimeOuts}");
        sb.AppendLine($"Refused by the stack   {Rejected}");
        sb.AppendLine($"Endpoint disappeared   {DisappearedEvents} time(s)");
        sb.AppendLine($"Longest idle recovered {Describe(LongestIdleWithSuccess)}");
        sb.AppendLine();
        sb.AppendLine(Verdict());
        return sb.ToString();
    }

    private string Verdict() => Viability switch
    {
        WatchdogViability.Viable =>
            "VIABLE - the device kept answering after long idle periods. A watchdog can\n" +
            "close the loop automatically. Build Phase 4 as designed, and set\n" +
            "DeviceStateRules.AsleepAfter near the shortest idle that still recovered.",

        WatchdogViability.Partial =>
            "PARTIAL - connects succeeded some of the time. A watchdog is still worth\n" +
            "having but must not promise reliability: keep retries bounded, surface the\n" +
            "failures, and expect the user to reach for the device sometimes.",

        WatchdogViability.NotViable =>
            "NOT VIABLE - the radio stopped answering while idle. No software can wake it,\n" +
            "so a retry loop would only burn battery and log failures. Do not build Phase 4\n" +
            "as designed; ship the one-click popup and drop the watchdog, or scope it to\n" +
            "reconnecting only while the endpoint is still enumerated.",

        WatchdogViability.ConnectMechanismUnavailable =>
            "CONNECT MECHANISM UNAVAILABLE - every probe was refused by the local Bluetooth\n" +
            "stack, so none of them ever reached the device. This run says nothing about\n" +
            "standby behaviour, and the result must not be read as a verdict on the device.\n" +
            "Fix connect first - see docs/phase-2-findings.md - then run this again.",

        _ =>
            $"INCONCLUSIVE - only {MeaningfulProbes} probe(s) ran after a meaningful idle period.\n" +
            "Run again for longer, or lower --interval, before deciding on Phase 4."
    };

    private static string Describe(TimeSpan value) => value switch
    {
        { TotalDays: >= 1 } => $"{value.TotalDays:0.#}d",
        { TotalHours: >= 1 } => $"{value.TotalHours:0.#}h",
        _ => $"{value.TotalMinutes:0}m"
    };
}
