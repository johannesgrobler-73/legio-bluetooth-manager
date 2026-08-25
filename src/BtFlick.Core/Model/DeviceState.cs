namespace BtFlick.Core.Model;

/// <summary>
/// The states a device row can show in the popup. Deliberately closed - the UI
/// switches on this exhaustively, so a new state must be handled everywhere.
/// </summary>
public enum DeviceState
{
    /// <summary>Radio reports an active service link.</summary>
    Connected,

    /// <summary>A connect or disconnect call is in flight.</summary>
    Connecting,

    /// <summary>Paired, visible to the radio, no active link. One click away.</summary>
    Disconnected,

    /// <summary>
    /// Paired and still enumerated, but nothing has been heard from it for
    /// longer than <see cref="DeviceStateRules.AsleepAfter"/>. A connect may
    /// still succeed - whether it does is what the Phase 0 diagnostic measures.
    /// </summary>
    Asleep,

    /// <summary>
    /// No longer present as an association endpoint. Powered off or out of
    /// radio range - no action is offered for these.
    /// </summary>
    OutOfRange
}
