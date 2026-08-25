using BtFlick.Core.Model;
using Xunit;

namespace BtFlick.Core.Tests;

public class DeviceStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 25, 22, 0, 0, TimeSpan.Zero);

    private static PairedDevice Device(
        bool connected = false, bool enumerated = true, DateTimeOffset? lastSeen = null) => new()
    {
        Address = new BluetoothAddress(0x8CA96F1BF15F),
        Name = "Denon Home 350",
        ClassOfDevice = 0x240414,
        IsConnected = connected,
        IsEnumerated = enumerated,
        LastSeen = lastSeen
    };

    [Fact]
    public void A_device_the_radio_cannot_see_is_out_of_range()
    {
        Assert.Equal(
            DeviceState.OutOfRange,
            Device(enumerated: false, lastSeen: Now).GetState(isBusy: false, Now));
    }

    [Fact]
    public void Out_of_range_wins_over_a_recent_last_seen()
    {
        // A stale timestamp must not make a vanished endpoint look merely idle.
        var device = Device(enumerated: false, lastSeen: Now.AddSeconds(-5));
        Assert.Equal(DeviceState.OutOfRange, device.GetState(isBusy: false, Now));
    }

    [Fact]
    public void Recently_seen_but_unconnected_is_disconnected()
    {
        var device = Device(lastSeen: Now.AddMinutes(-2));
        Assert.Equal(DeviceState.Disconnected, device.GetState(isBusy: false, Now));
    }

    [Fact]
    public void Silent_for_longer_than_the_threshold_is_asleep()
    {
        var device = Device(lastSeen: Now - DeviceStateRules.AsleepAfter - TimeSpan.FromMinutes(1));
        Assert.Equal(DeviceState.Asleep, device.GetState(isBusy: false, Now));
    }

    [Fact]
    public void Never_seen_is_treated_as_asleep_not_disconnected()
    {
        // A null last-seen means the radio has no record at all; offering a
        // plain "Disconnected" would overstate what we know.
        Assert.Equal(DeviceState.Asleep, Device(lastSeen: null).GetState(isBusy: false, Now));
    }

    [Fact]
    public void An_operation_in_flight_beats_every_other_state()
    {
        Assert.Equal(DeviceState.Connecting, Device(connected: true).GetState(isBusy: true, Now));
        Assert.Equal(
            DeviceState.Connecting,
            Device(enumerated: false).GetState(isBusy: true, Now));
    }

    [Fact]
    public void Connected_beats_a_stale_last_seen()
    {
        var device = Device(connected: true, lastSeen: Now.AddHours(-4));
        Assert.Equal(DeviceState.Connected, device.GetState(isBusy: false, Now));
    }

    [Theory]
    [InlineData(0x240414u, true)]   // Denon Home 350 - audio/video major class
    [InlineData(0x240404u, true)]   // wearable headset
    [InlineData(0x0005A0u, false)]  // peripheral - keyboard/mouse
    [InlineData(0x5A020Cu, false)]  // phone
    public void Audio_devices_are_identified_from_the_class_of_device(uint cod, bool expected)
    {
        var device = Device() with { ClassOfDevice = cod };
        Assert.Equal(expected, device.IsAudioDevice);
    }

    [Fact]
    public void Classify_boundary_is_inclusive_of_the_threshold()
    {
        var exactly = Now - DeviceStateRules.AsleepAfter;
        Assert.Equal(DeviceState.Asleep, DeviceStateRules.Classify(true, exactly, Now));

        var justUnder = Now - DeviceStateRules.AsleepAfter + TimeSpan.FromSeconds(1);
        Assert.Equal(DeviceState.Disconnected, DeviceStateRules.Classify(true, justUnder, Now));
    }
}
