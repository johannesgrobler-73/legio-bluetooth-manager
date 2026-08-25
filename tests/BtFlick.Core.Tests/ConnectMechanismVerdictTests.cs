using BtFlick.Core.Model;
using BtFlick.Core.Services;
using BtFlick.Diagnostics;
using Xunit;

namespace BtFlick.Core.Tests;

/// <summary>
/// A probe the local stack refuses never reaches the device. Reporting those as
/// NOT VIABLE would blame the speaker for a defect on this machine, and would
/// have killed the Phase 4 design on false evidence.
/// </summary>
public class ConnectMechanismVerdictTests
{
    private static readonly DateTimeOffset Start = new(2026, 8, 25, 20, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan LongIdle = StandbyVerdict.MeaningfulIdle + TimeSpan.FromMinutes(15);

    private static ProbeRecord Probe(int minutesIn, ConnectionOutcome outcome) => new()
    {
        Timestamp = Start.AddMinutes(minutesIn),
        Event = "probe",
        Address = new BluetoothAddress(TestDevices.DenonAddress),
        Name = "Denon Home 350",
        IdleBefore = LongIdle,
        Outcome = outcome
    };

    [Fact]
    public void Probes_the_stack_refused_are_not_reported_as_an_unreachable_device()
    {
        var records = Enumerable.Range(0, 4)
            .Select(i => Probe(i * 60, ConnectionOutcome.Failed))
            .ToList();

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(WatchdogViability.ConnectMechanismUnavailable, verdict.Viability);
        Assert.Equal(4, verdict.Rejected);
        Assert.Contains("CONNECT MECHANISM UNAVAILABLE", verdict.Report());
        Assert.Contains("phase-2-findings", verdict.Report());
    }

    [Fact]
    public void A_single_rejection_among_real_timeouts_does_not_hijack_the_verdict()
    {
        var records = new List<ProbeRecord>
        {
            Probe(0, ConnectionOutcome.Failed),
            Probe(60, ConnectionOutcome.TimedOut),
            Probe(120, ConnectionOutcome.TimedOut),
            Probe(180, ConnectionOutcome.TimedOut)
        };

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(WatchdogViability.NotViable, verdict.Viability);
        Assert.Equal(1, verdict.Rejected);
    }

    [Fact]
    public void Timeouts_still_mean_the_device_ignored_us()
    {
        var records = Enumerable.Range(0, 4)
            .Select(i => Probe(i * 60, ConnectionOutcome.TimedOut))
            .ToList();

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(WatchdogViability.NotViable, verdict.Viability);
        Assert.Equal(0, verdict.Rejected);
    }

    [Fact]
    public void Successes_are_unaffected_by_the_rejection_check()
    {
        var records = Enumerable.Range(0, 4)
            .Select(i => Probe(i * 60, ConnectionOutcome.Connected))
            .ToList();

        Assert.Equal(WatchdogViability.Viable, StandbyVerdict.Analyse(records).Viability);
    }
}
