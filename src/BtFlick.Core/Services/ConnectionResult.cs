namespace BtFlick.Core.Services;

public enum ConnectionOutcome
{
    /// <summary>The link came up and the radio confirms it.</summary>
    Connected,

    /// <summary>The link went down and the radio confirms it.</summary>
    Disconnected,

    /// <summary>
    /// The service state was accepted but the device never reported a link
    /// before the timeout. Typical of a device whose radio is asleep.
    /// </summary>
    TimedOut,

    /// <summary>The radio rejected the call outright.</summary>
    Failed,

    /// <summary>The device is no longer paired.</summary>
    NotPaired
}

/// <summary>
/// What actually happened, including the native error code so a failure can be
/// reported honestly instead of being swallowed.
/// </summary>
public sealed record ConnectionResult(
    ConnectionOutcome Outcome,
    TimeSpan Elapsed,
    uint NativeError = 0,
    string? Message = null)
{
    public bool IsSuccess => Outcome is ConnectionOutcome.Connected or ConnectionOutcome.Disconnected;

    /// <summary>Short phrase suitable for a device row or a log line.</summary>
    public string Describe() => Outcome switch
    {
        ConnectionOutcome.Connected => $"connected in {Elapsed.TotalSeconds:0.0}s",
        ConnectionOutcome.Disconnected => $"disconnected in {Elapsed.TotalSeconds:0.0}s",
        ConnectionOutcome.TimedOut => $"no answer after {Elapsed.TotalSeconds:0}s",
        ConnectionOutcome.NotPaired => "no longer paired",
        _ => Message ?? $"failed (0x{NativeError:X8})"
    };
}
