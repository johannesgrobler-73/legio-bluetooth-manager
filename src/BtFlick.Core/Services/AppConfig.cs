using System.Text.Json.Serialization;

namespace BtFlick.Core.Services;

/// <summary>A device the user pinned to the favourites section of the popup.</summary>
public sealed class FavouriteEntry
{
    /// <summary>Canonical "AC:1E:2B:3C:4D:5E" form. The stable key.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>Last known name, kept only so the config file stays readable.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Per-favourite watchdog opt-in. Persisted now so enabling the Phase 4
    /// retry engine needs no config migration; nothing reads it yet.
    /// </summary>
    public bool Watchdog { get; set; }
}

/// <summary>
/// Watchdog tuning. Present but unused until Phase 4 - the brief gates that
/// design on what the Phase 0 diagnostic finds.
/// </summary>
public sealed class WatchdogConfig
{
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Delay before each retry. Roughly 90s total across three attempts.</summary>
    public int[] BackoffSeconds { get; set; } = [10, 30, 50];
}

/// <summary>
/// The JSON config file that sits next to the exe. Deliberately small - the
/// brief rules out any settings UI beyond this.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Gesture string such as "Ctrl+Alt+B".</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+B";

    public List<FavouriteEntry> Favourites { get; set; } = [];

    /// <summary>
    /// Minutes of radio silence before a device is shown as asleep rather than
    /// merely disconnected.
    /// </summary>
    public int AsleepAfterMinutes { get; set; } = 15;

    public WatchdogConfig Watchdog { get; set; } = new();

    [JsonIgnore]
    public TimeSpan AsleepAfter => TimeSpan.FromMinutes(Math.Max(1, AsleepAfterMinutes));
}
