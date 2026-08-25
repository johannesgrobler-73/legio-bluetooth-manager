namespace BtFlick.Core.Model;

/// <summary>
/// Thresholds separating "disconnected but awake" from "asleep". These are
/// provisional: Phase 0 measures how long a real Denon Home 350 keeps
/// answering after it idles out, and these values should be re-set from that
/// data before the Phase 4 watchdog is built on top of them.
/// </summary>
public static class DeviceStateRules
{
    /// <summary>
    /// How long a device may go without any observed radio activity before the
    /// UI stops calling it merely disconnected.
    /// </summary>
    public static TimeSpan AsleepAfter { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Classifies a non-connected, non-busy device from its last-seen stamp.
    /// </summary>
    /// <param name="isEnumerated">
    /// Whether the device is still present as an association endpoint.
    /// </param>
    /// <param name="lastSeen">
    /// Last time the radio observed the device, or null if never recorded.
    /// </param>
    /// <param name="now">Current time, injected so this stays testable.</param>
    public static DeviceState Classify(bool isEnumerated, DateTimeOffset? lastSeen, DateTimeOffset now)
    {
        if (!isEnumerated) return DeviceState.OutOfRange;
        if (lastSeen is null) return DeviceState.Asleep;
        return now - lastSeen.Value >= AsleepAfter ? DeviceState.Asleep : DeviceState.Disconnected;
    }
}
