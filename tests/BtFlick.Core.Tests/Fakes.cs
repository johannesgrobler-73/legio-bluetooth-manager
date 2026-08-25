using BtFlick.Core.Model;
using BtFlick.Core.Services;

namespace BtFlick.Core.Tests;

/// <summary>
/// A stand-in for the radio's paired-device cache. A strategy flips state via
/// SetConnected, which is how the confirmation poll is exercised without
/// hardware and without depending on how often the poll loop happens to run.
/// </summary>
internal sealed class FakeEnumerator : IPairedDeviceEnumerator
{
    private readonly Dictionary<ulong, PairedDevice> _devices = new();

    /// <summary>Addresses to report as unpaired.</summary>
    public HashSet<ulong> Unpaired { get; } = [];

    public int RefreshCount { get; private set; }

    public void Add(PairedDevice device) => _devices[device.Address.Value] = device;

    /// <summary>
    /// Flips a device's state directly. Deterministic, unlike driving it off a
    /// read count, which depends on how many times the poll loop happens to run.
    /// </summary>
    public void SetConnected(ulong address, bool connected)
    {
        if (_devices.TryGetValue(address, out var device))
            _devices[address] = device with { IsConnected = connected };
    }

    public IReadOnlyList<PairedDevice> Enumerate() => _devices.Values.ToList();

    public PairedDevice? Refresh(BluetoothAddress address)
    {
        RefreshCount++;
        if (Unpaired.Contains(address.Value)) return null;
        return _devices.GetValueOrDefault(address.Value);
    }
}

/// <summary>A scriptable stand-in for one link mechanism.</summary>
internal sealed class FakeLinkStrategy : ILinkStrategy
{
    private readonly uint _result;
    private readonly TaskCompletionSource? _gate;
    private readonly Action? _onInvoke;

    public FakeLinkStrategy(
        uint result = 0,
        TaskCompletionSource? gate = null,
        string name = "fake",
        Action? onInvoke = null)
    {
        _result = result;
        _gate = gate;
        Name = name;
        _onInvoke = onInvoke;
    }

    public string Name { get; }

    public int Calls { get; private set; }

    public bool? LastWasConnect { get; private set; }

    public Task<uint> ConnectAsync(PairedDevice device, CancellationToken cancellationToken)
        => Invoke(connect: true, cancellationToken);

    public Task<uint> DisconnectAsync(PairedDevice device, CancellationToken cancellationToken)
        => Invoke(connect: false, cancellationToken);

    private async Task<uint> Invoke(bool connect, CancellationToken cancellationToken)
    {
        Calls++;
        LastWasConnect = connect;
        // Lets a strategy actually change the world, so a test does not have to
        // rely on how many times the confirmation poll happens to run.
        _onInvoke?.Invoke();
        // Lets a test hold the call open and observe IsBusy mid-flight.
        if (_gate is not null) await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return _result;
    }
}

internal static class TestDevices
{
    public const ulong DenonAddress = 0x8CA96F1BF15F;

    public static PairedDevice Denon(bool connected = false) => new()
    {
        Address = new BluetoothAddress(DenonAddress),
        Name = "Denon Home 350",
        ClassOfDevice = 0x240414,
        IsConnected = connected,
        IsEnumerated = true,
        LastSeen = DateTimeOffset.UtcNow
    };
}
