using BtFlick.Core.Model;

namespace BtFlick.Core.Services;

public enum LiveChangeKind
{
    /// <summary>The device became reachable as an association endpoint.</summary>
    Appeared,

    /// <summary>A watched property changed - in practice, IsConnected.</summary>
    Updated,

    /// <summary>The endpoint went away. Powered off or out of range.</summary>
    Disappeared,

    /// <summary>The initial enumeration burst has finished.</summary>
    EnumerationCompleted
}

/// <summary>
/// One push notification from the radio. Carries only what the watcher can
/// actually observe; anything richer is filled in from the paired-device cache.
/// </summary>
public sealed record DeviceLiveState
{
    public required LiveChangeKind Kind { get; init; }

    public BluetoothAddress Address { get; init; }

    public string? Name { get; init; }

    /// <summary>Null when the notification did not carry the property.</summary>
    public bool? IsConnected { get; init; }

    public int? SignalStrength { get; init; }

    public required DateTimeOffset ObservedAt { get; init; }
}
