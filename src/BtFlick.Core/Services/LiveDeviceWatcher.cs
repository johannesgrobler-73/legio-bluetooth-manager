using System.Collections.Concurrent;
using BtFlick.Core.Model;
using Windows.Devices.Enumeration;

namespace BtFlick.Core.Services;

public interface ILiveDeviceWatcher : IDisposable
{
    event EventHandler<DeviceLiveState>? Changed;

    /// <summary>True once the initial enumeration burst has completed.</summary>
    bool IsEnumerationComplete { get; }

    void Start();

    void Stop();
}

/// <summary>
/// Push-based connection state via a WinRT DeviceWatcher over association
/// endpoints. The radio raises Updated the moment a link comes up or drops, so
/// there is nothing to poll - which is the whole point of Phase 1.
/// </summary>
public sealed class LiveDeviceWatcher : ILiveDeviceWatcher
{
    /// <summary>Bluetooth classic protocol id, as used by AQS AEP queries.</summary>
    private const string BluetoothProtocolId = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}";

    private const string AepAddress = "System.Devices.Aep.DeviceAddress";
    private const string AepIsConnected = "System.Devices.Aep.IsConnected";
    private const string AepSignalStrength = "System.Devices.Aep.SignalStrength";

    private static readonly string[] RequestedProperties =
    [
        AepAddress, AepIsConnected, AepSignalStrength, "System.Devices.Aep.IsPaired"
    ];

    /// <summary>
    /// Updated/Removed notifications carry only the endpoint id, so the id to
    /// address mapping learned at Added time has to be kept.
    /// </summary>
    private readonly ConcurrentDictionary<string, BluetoothAddress> _addressByEndpointId = new();

    private readonly TimeProvider _time;
    private DeviceWatcher? _watcher;
    private bool _disposed;

    public LiveDeviceWatcher(TimeProvider? timeProvider = null)
        => _time = timeProvider ?? TimeProvider.System;

    /// <inheritdoc />
    public event EventHandler<DeviceLiveState>? Changed;

    /// <inheritdoc />
    public bool IsEnumerationComplete { get; private set; }

    /// <inheritdoc />
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_watcher is not null) return;

        // Paired classic devices only. Unpaired endpoints would flood the
        // watcher with every phone that walks past.
        const string selector =
            $"System.Devices.Aep.ProtocolId:=\"{BluetoothProtocolId}\" AND " +
            "System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";

        _watcher = DeviceInformation.CreateWatcher(
            selector, RequestedProperties, DeviceInformationKind.AssociationEndpoint);

        _watcher.Added += OnAdded;
        _watcher.Updated += OnUpdated;
        _watcher.Removed += OnRemoved;
        _watcher.EnumerationCompleted += OnEnumerationCompleted;
        _watcher.Stopped += OnStopped;

        _watcher.Start();
    }

    /// <inheritdoc />
    public void Stop()
    {
        var watcher = _watcher;
        if (watcher is null) return;

        watcher.Added -= OnAdded;
        watcher.Updated -= OnUpdated;
        watcher.Removed -= OnRemoved;
        watcher.EnumerationCompleted -= OnEnumerationCompleted;
        watcher.Stopped -= OnStopped;

        if (watcher.Status is DeviceWatcherStatus.Started
            or DeviceWatcherStatus.EnumerationCompleted)
        {
            watcher.Stop();
        }

        _watcher = null;
        IsEnumerationComplete = false;
        _addressByEndpointId.Clear();
    }

    private void OnAdded(DeviceWatcher sender, DeviceInformation info)
    {
        if (!TryReadAddress(info.Properties, out var address)) return;
        _addressByEndpointId[info.Id] = address;

        Raise(new DeviceLiveState
        {
            Kind = LiveChangeKind.Appeared,
            Address = address,
            Name = string.IsNullOrWhiteSpace(info.Name) ? null : info.Name,
            IsConnected = ReadBool(info.Properties, AepIsConnected),
            SignalStrength = ReadInt(info.Properties, AepSignalStrength),
            ObservedAt = _time.GetUtcNow()
        });
    }

    private void OnUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        if (!_addressByEndpointId.TryGetValue(update.Id, out var address))
        {
            // An update for an endpoint we never saw added; recover the address
            // if this particular notification happens to carry it.
            if (!TryReadAddress(update.Properties, out address)) return;
            _addressByEndpointId[update.Id] = address;
        }

        Raise(new DeviceLiveState
        {
            Kind = LiveChangeKind.Updated,
            Address = address,
            IsConnected = ReadBool(update.Properties, AepIsConnected),
            SignalStrength = ReadInt(update.Properties, AepSignalStrength),
            ObservedAt = _time.GetUtcNow()
        });
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        if (!_addressByEndpointId.TryRemove(update.Id, out var address)) return;

        Raise(new DeviceLiveState
        {
            Kind = LiveChangeKind.Disappeared,
            Address = address,
            IsConnected = false,
            ObservedAt = _time.GetUtcNow()
        });
    }

    private void OnEnumerationCompleted(DeviceWatcher sender, object args)
    {
        IsEnumerationComplete = true;
        Raise(new DeviceLiveState
        {
            Kind = LiveChangeKind.EnumerationCompleted,
            ObservedAt = _time.GetUtcNow()
        });
    }

    private void OnStopped(DeviceWatcher sender, object args) => IsEnumerationComplete = false;

    private void Raise(DeviceLiveState state) => Changed?.Invoke(this, state);

    private static bool TryReadAddress(
        IReadOnlyDictionary<string, object?> properties, out BluetoothAddress address)
    {
        address = BluetoothAddress.Empty;
        return properties.TryGetValue(AepAddress, out var raw)
            && BluetoothAddress.TryParse(raw as string, out address);
    }

    private static bool? ReadBool(IReadOnlyDictionary<string, object?> properties, string key)
        => properties.TryGetValue(key, out var raw) && raw is bool value ? value : null;

    private static int? ReadInt(IReadOnlyDictionary<string, object?> properties, string key)
        => properties.TryGetValue(key, out var raw) && raw is int value ? value : null;

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }
}
