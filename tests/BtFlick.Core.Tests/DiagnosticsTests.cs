using BtFlick.Core.Model;
using BtFlick.Core.Services;
using BtFlick.Diagnostics;
using Xunit;

namespace BtFlick.Core.Tests;

public class DiagnosticOptionsTests
{
    [Fact]
    public void Defaults_watch_every_audio_device_for_twelve_hours()
    {
        var options = DiagnosticOptions.Parse([]);

        Assert.True(options.AllAudio);
        Assert.Null(options.Device);
        Assert.Equal(TimeSpan.FromHours(12), options.Duration);
        Assert.Equal(TimeSpan.FromMinutes(30), options.ProbeInterval);
        Assert.True(options.Restore);
        Assert.False(options.NoProbe);
    }

    [Theory]
    [InlineData("90s", 90)]
    [InlineData("30m", 1800)]
    [InlineData("2h", 7200)]
    [InlineData("1d", 86400)]
    [InlineData("45", 2700)]     // bare number means minutes
    [InlineData("1.5h", 5400)]
    public void Durations_accept_the_documented_suffixes(string text, int expectedSeconds)
        => Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), DiagnosticOptions.ParseDuration(text));

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("10y")]
    [InlineData("-5m")]
    public void Malformed_durations_are_rejected(string text)
        => Assert.Throws<ArgumentException>(() => DiagnosticOptions.ParseDuration(text));

    [Fact]
    public void Naming_a_device_turns_off_the_all_audio_default()
    {
        var options = DiagnosticOptions.Parse(["--device", "Denon"]);

        Assert.Equal("Denon", options.Device);
        Assert.False(options.AllAudio);
    }

    [Fact]
    public void Short_flags_and_long_flags_agree()
    {
        var options = DiagnosticOptions.Parse(["-d", "Denon", "-i", "5m", "-o", "out.csv"]);

        Assert.Equal("Denon", options.Device);
        Assert.Equal(TimeSpan.FromMinutes(5), options.ProbeInterval);
        Assert.EndsWith("out.csv", options.OutputPath);
    }

    [Fact]
    public void A_probe_interval_under_a_minute_is_refused()
    {
        // Probing faster than this would keep the device awake and destroy the
        // very idle period the run is meant to measure.
        Assert.Throws<ArgumentException>(() => DiagnosticOptions.Parse(["--interval", "30s"]));
    }

    [Fact]
    public void An_option_missing_its_value_is_an_error_not_a_silent_default()
        => Assert.Throws<ArgumentException>(() => DiagnosticOptions.Parse(["--device"]));

    [Fact]
    public void Unknown_arguments_are_rejected()
        => Assert.Throws<ArgumentException>(() => DiagnosticOptions.Parse(["--turbo"]));

    [Fact]
    public void Help_short_circuits_the_other_defaults()
    {
        var options = DiagnosticOptions.Parse(["--help"]);
        Assert.True(options.ShowHelp);
        Assert.False(options.AllAudio);
    }
}

public class StandbyVerdictTests
{
    private static readonly DateTimeOffset Start = new(2026, 8, 25, 20, 0, 0, TimeSpan.Zero);

    private static ProbeRecord Probe(int minutesIn, TimeSpan idleBefore, ConnectionOutcome outcome) => new()
    {
        Timestamp = Start.AddMinutes(minutesIn),
        Event = "probe",
        Address = new BluetoothAddress(TestDevices.DenonAddress),
        Name = "Denon Home 350",
        IdleBefore = idleBefore,
        Outcome = outcome
    };

    private static ProbeRecord Observation(int minutesIn, string kind) => new()
    {
        Timestamp = Start.AddMinutes(minutesIn),
        Event = kind,
        Address = new BluetoothAddress(TestDevices.DenonAddress),
        Name = "Denon Home 350",
        Enumerated = kind != "disappeared"
    };

    private static readonly TimeSpan LongIdle = StandbyVerdict.MeaningfulIdle + TimeSpan.FromMinutes(15);

    [Fact]
    public void Consistent_recovery_after_long_idle_means_the_watchdog_is_worth_building()
    {
        var records = Enumerable.Range(0, 5)
            .Select(i => Probe(i * 60, LongIdle, ConnectionOutcome.Connected))
            .ToList();

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(WatchdogViability.Viable, verdict.Viability);
        Assert.Equal(5, verdict.MeaningfulSuccesses);
        Assert.Equal(1.0, verdict.MeaningfulSuccessRate);
        Assert.Contains("VIABLE", verdict.Report());
    }

    [Fact]
    public void Consistent_timeouts_after_long_idle_kill_the_watchdog_design()
    {
        var records = Enumerable.Range(0, 5)
            .Select(i => Probe(i * 60, LongIdle, ConnectionOutcome.TimedOut))
            .ToList();

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(WatchdogViability.NotViable, verdict.Viability);
        Assert.Equal(5, verdict.TimeOuts);
        Assert.Contains("NOT VIABLE", verdict.Report());
    }

    [Fact]
    public void Mixed_results_are_reported_as_partial()
    {
        var records = new List<ProbeRecord>
        {
            Probe(0, LongIdle, ConnectionOutcome.Connected),
            Probe(60, LongIdle, ConnectionOutcome.TimedOut),
            Probe(120, LongIdle, ConnectionOutcome.TimedOut),
            Probe(180, LongIdle, ConnectionOutcome.Connected)
        };

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(WatchdogViability.Partial, verdict.Viability);
        Assert.Equal(0.5, verdict.MeaningfulSuccessRate);
    }

    [Fact]
    public void Probes_after_only_a_short_idle_do_not_support_a_verdict()
    {
        // Reconnecting after two minutes proves nothing about a sleeping radio.
        var records = Enumerable.Range(0, 6)
            .Select(i => Probe(i * 5, TimeSpan.FromMinutes(2), ConnectionOutcome.Connected))
            .ToList();

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(WatchdogViability.Inconclusive, verdict.Viability);
        Assert.Equal(6, verdict.TotalProbes);
        Assert.Equal(0, verdict.MeaningfulProbes);
        Assert.Contains("INCONCLUSIVE", verdict.Report());
    }

    [Fact]
    public void A_single_meaningful_probe_is_not_enough()
    {
        var verdict = StandbyVerdict.Analyse([Probe(0, LongIdle, ConnectionOutcome.Connected)]);
        Assert.Equal(WatchdogViability.Inconclusive, verdict.Viability);
    }

    [Fact]
    public void An_empty_log_is_inconclusive_rather_than_a_crash()
    {
        var verdict = StandbyVerdict.Analyse([]);

        Assert.Equal(WatchdogViability.Inconclusive, verdict.Viability);
        Assert.Equal(TimeSpan.Zero, verdict.ObservationSpan);
        Assert.Equal(0, verdict.MeaningfulSuccessRate);
    }

    [Fact]
    public void Passive_observations_are_counted_but_do_not_count_as_probes()
    {
        var records = new List<ProbeRecord>
        {
            Observation(0, "appeared"),
            Observation(30, "disappeared"),
            Observation(90, "appeared"),
            Observation(120, "disappeared"),
            Probe(150, LongIdle, ConnectionOutcome.TimedOut),
            Probe(210, LongIdle, ConnectionOutcome.TimedOut)
        };

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(2, verdict.DisappearedEvents);
        Assert.Equal(2, verdict.TotalProbes);
        Assert.Equal(TimeSpan.FromMinutes(210), verdict.ObservationSpan);
    }

    [Fact]
    public void The_longest_recovered_idle_comes_only_from_successful_probes()
    {
        var records = new List<ProbeRecord>
        {
            Probe(0, TimeSpan.FromHours(1), ConnectionOutcome.Connected),
            Probe(60, TimeSpan.FromHours(6), ConnectionOutcome.TimedOut),
            Probe(120, TimeSpan.FromHours(3), ConnectionOutcome.Connected)
        };

        var verdict = StandbyVerdict.Analyse(records);

        Assert.Equal(TimeSpan.FromHours(3), verdict.LongestIdleWithSuccess);
    }
}
