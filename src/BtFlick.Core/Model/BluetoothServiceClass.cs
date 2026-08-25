namespace BtFlick.Core.Model;

/// <summary>
/// Bluetooth SIG service class UUIDs, in the 0000xxxx-0000-1000-8000-00805F9B34FB
/// base-UUID form that BluetoothSetServiceState expects.
/// </summary>
public static class BluetoothServiceClass
{
    /// <summary>A2DP sink - speakers and headphones. The one that matters for the Denon.</summary>
    public static readonly Guid AudioSink = new("0000110B-0000-1000-8000-00805F9B34FB");

    /// <summary>A2DP source.</summary>
    public static readonly Guid AudioSource = new("0000110A-0000-1000-8000-00805F9B34FB");

    /// <summary>Hands-free profile - headsets with a microphone.</summary>
    public static readonly Guid Handsfree = new("0000111E-0000-1000-8000-00805F9B34FB");

    /// <summary>Legacy headset profile.</summary>
    public static readonly Guid Headset = new("00001108-0000-1000-8000-00805F9B34FB");

    /// <summary>A/V remote control target - transport buttons on the device.</summary>
    public static readonly Guid AvRemoteControl = new("0000110C-0000-1000-8000-00805F9B34FB");

    /// <summary>
    /// The services worth enabling for an audio device, in the order Windows
    /// itself brings them up. Enabling the sink alone is usually enough; the
    /// rest are attempted opportunistically and their failures are not fatal.
    /// </summary>
    public static readonly IReadOnlyList<Guid> AudioProfile = new[]
    {
        AudioSink,
        AvRemoteControl,
        Handsfree
    };
}
