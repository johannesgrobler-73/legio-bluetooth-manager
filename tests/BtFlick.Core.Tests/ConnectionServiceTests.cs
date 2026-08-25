using BtFlick.Core.Model;
using BtFlick.Core.Services;
using Xunit;

namespace BtFlick.Core.Tests;

public class ConnectionServiceTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan FastPoll = TimeSpan.FromMilliseconds(10);

    private static BluetoothConnectionService Build(
        FakeEnumerator enumerator, params ILinkStrategy[] strategies)
        => new(enumerator, strategies, ShortTimeout, FastPoll);

    [Fact]
    public async Task Connect_reports_success_only_once_the_radio_confirms_the_link()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        var service = Build(enumerator, new FakeLinkStrategy(
            onInvoke: () => enumerator.SetConnected(TestDevices.DenonAddress, true)));

        var result = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(ConnectionOutcome.Connected, result.Outcome);
        Assert.True(result.IsSuccess);
        Assert.Equal("fake", service.LastSuccessfulStrategy);
    }

    [Fact]
    public async Task A_strategy_that_is_accepted_but_raises_no_link_is_not_reported_as_success()
    {
        // This is the sleeping-Denon case, and the real Windows 11 A2DP case:
        // the stack accepts the request and nothing happens. Reporting success
        // here would be exactly the silent no-op the brief warns about.
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        var service = Build(enumerator, new FakeLinkStrategy());

        var result = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(ConnectionOutcome.TimedOut, result.Outcome);
        Assert.False(result.IsSuccess);
        Assert.Contains("accepted but no link", result.Message);
    }

    [Fact]
    public async Task A_strategy_that_is_accepted_but_ineffective_falls_through_to_the_next()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        // Accepted, but the world does not change - so the poll never confirms.
        var ineffective = new FakeLinkStrategy(name: "ineffective");
        var working = new FakeLinkStrategy(
            name: "working",
            onInvoke: () => enumerator.SetConnected(TestDevices.DenonAddress, true));

        var service = new BluetoothConnectionService(
            enumerator, [ineffective, working], ShortTimeout, FastPoll);

        var result = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(1, ineffective.Calls);
        Assert.Equal(1, working.Calls);
        Assert.Equal(ConnectionOutcome.Connected, result.Outcome);
        Assert.Equal("working", service.LastSuccessfulStrategy);
    }

    [Fact]
    public async Task A_rejected_strategy_falls_through_and_the_error_is_surfaced()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        // 87 is what real Windows returns for A2DP via BluetoothSetServiceState.
        var rejected = new FakeLinkStrategy(result: 87, name: "native");
        var alsoRejected = new FakeLinkStrategy(result: 1167, name: "winrt");

        var service = new BluetoothConnectionService(
            enumerator, [rejected, alsoRejected], ShortTimeout, FastPoll);

        var result = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(ConnectionOutcome.Failed, result.Outcome);
        Assert.Equal(1167u, result.NativeError);
        Assert.Contains("winrt", result.Message);
    }

    [Fact]
    public async Task An_unpaired_device_is_reported_as_such_rather_than_as_a_failure()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        var service = Build(enumerator, new FakeLinkStrategy(result: 1168));

        var result = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(ConnectionOutcome.NotPaired, result.Outcome);
        Assert.Equal("no longer paired", result.Describe());
    }

    [Fact]
    public async Task A_device_that_unpairs_is_detected_before_any_strategy_runs()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        enumerator.Unpaired.Add(TestDevices.DenonAddress);
        var strategy = new FakeLinkStrategy();
        var service = Build(enumerator, strategy);

        var result = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(ConnectionOutcome.NotPaired, result.Outcome);
        Assert.Equal(0, strategy.Calls);
    }

    [Fact]
    public async Task Disconnect_confirms_the_link_is_actually_down()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon(connected: true));
        var strategy = new FakeLinkStrategy(
            onInvoke: () => enumerator.SetConnected(TestDevices.DenonAddress, false));
        var service = Build(enumerator, strategy);

        var result = await service.DisconnectAsync(TestDevices.Denon(connected: true));

        Assert.Equal(ConnectionOutcome.Disconnected, result.Outcome);
        Assert.False(strategy.LastWasConnect);
    }

    [Fact]
    public async Task A_strategy_with_no_disconnect_support_is_skipped_not_treated_as_an_error()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon(connected: true));
        // 1168 from a disconnect means "this mechanism does not do disconnect".
        var noDisconnect = new FakeLinkStrategy(result: 1168, name: "connect-only");
        var working = new FakeLinkStrategy(
            name: "native",
            onInvoke: () => enumerator.SetConnected(TestDevices.DenonAddress, false));

        var service = new BluetoothConnectionService(
            enumerator, [noDisconnect, working], ShortTimeout, FastPoll);

        var result = await service.DisconnectAsync(TestDevices.Denon(connected: true));

        Assert.Equal(ConnectionOutcome.Disconnected, result.Outcome);
        Assert.Equal("native", service.LastSuccessfulStrategy);
    }

    [Fact]
    public async Task An_already_correct_state_short_circuits_before_touching_the_radio()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon(connected: true));
        var strategy = new FakeLinkStrategy();
        var service = Build(enumerator, strategy);

        var result = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(ConnectionOutcome.Connected, result.Outcome);
        Assert.Equal(0, strategy.Calls);
        Assert.Equal(1, enumerator.RefreshCount);
    }

    [Fact]
    public async Task IsBusy_is_true_while_an_operation_is_in_flight_and_false_after()
    {
        var gate = new TaskCompletionSource();
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        var service = Build(enumerator, new FakeLinkStrategy(
            gate: gate,
            onInvoke: () => enumerator.SetConnected(TestDevices.DenonAddress, true)));
        var address = new BluetoothAddress(TestDevices.DenonAddress);

        Assert.False(service.IsBusy(address));

        var pending = service.ConnectAsync(TestDevices.Denon());
        while (!service.IsBusy(address)) await Task.Delay(5);

        gate.SetResult();
        await pending;

        Assert.False(service.IsBusy(address));
    }

    [Fact]
    public async Task A_second_click_while_one_is_in_flight_is_refused_not_queued()
    {
        var gate = new TaskCompletionSource();
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        var strategy = new FakeLinkStrategy(
            gate: gate,
            onInvoke: () => enumerator.SetConnected(TestDevices.DenonAddress, true));
        var service = Build(enumerator, strategy);
        var address = new BluetoothAddress(TestDevices.DenonAddress);

        var first = service.ConnectAsync(TestDevices.Denon());
        while (!service.IsBusy(address)) await Task.Delay(5);

        var second = await service.ConnectAsync(TestDevices.Denon());

        Assert.Equal(ConnectionOutcome.Failed, second.Outcome);
        Assert.Equal("already in progress", second.Message);

        gate.SetResult();
        await first;
        // The refused click must not have reached the radio.
        Assert.Equal(1, strategy.Calls);
    }

    [Fact]
    public async Task Cancellation_propagates_and_still_clears_the_busy_flag()
    {
        var enumerator = new FakeEnumerator();
        enumerator.Add(TestDevices.Denon());
        var service = new BluetoothConnectionService(
            enumerator, [new FakeLinkStrategy()], TimeSpan.FromSeconds(30), FastPoll);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ConnectAsync(TestDevices.Denon(), cancellation.Token));

        // Otherwise the row would stay stuck on "Connecting..." forever.
        Assert.False(service.IsBusy(new BluetoothAddress(TestDevices.DenonAddress)));
    }

    [Fact]
    public void The_default_chain_puts_the_native_mechanism_first()
    {
        var strategies = BluetoothConnectionService.DefaultStrategies();

        Assert.Equal(2, strategies.Count);
        Assert.Equal("BluetoothSetServiceState", strategies[0].Name);
        Assert.Equal("WinRT RFCOMM", strategies[1].Name);
    }
}
