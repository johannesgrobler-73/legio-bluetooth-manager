namespace BtFlick.Core.Model;

/// <summary>
/// One paired device as the radio currently sees it. Immutable snapshot - the
/// watcher replaces it wholesale rather than mutating, so anything holding a
/// reference keeps a consistent view.
/// </summary>
public sealed record PairedDevice
{
    public required BluetoothAddress Address { get; init; }

    public required string Name { get; init; }

    /// <summary>Raw Class of Device bitfield, used to spot audio devices.</summary>
    public uint ClassOfDevice { get; init; }

    /// <summary>Radio reports an active service link right now.</summary>
    public bool IsConnected { get; init; }

    /// <summary>
    /// Present as a WinRT association endpoint. False means out of range or
    /// powered down - the radio cannot reach it at all.
    /// </summary>
    public bool IsEnumerated { get; init; } = true;

    public DateTimeOffset? LastSeen { get; init; }

    public DateTimeOffset? LastUsed { get; init; }

    /// <summary>
    /// Major device class 0x04 is Audio/Video. Used to decide which service
    /// GUIDs to enable and to sort likely-useful devices to the top.
    /// </summary>
    public bool IsAudioDevice => ((ClassOfDevice >> 8) & 0x1F) == 0x04;

    /// <summary>
    /// Resolves the display state. <paramref name="isBusy"/> is supplied by the
    /// connection service rather than stored here, so a snapshot never goes
    /// stale about an operation it cannot observe.
    /// </summary>
    public DeviceState GetState(bool isBusy, DateTimeOffset now)
    {
        if (isBusy) return DeviceState.Connecting;
        if (IsConnected) return DeviceState.Connected;
        return DeviceStateRules.Classify(IsEnumerated, LastSeen, now);
    }
}
