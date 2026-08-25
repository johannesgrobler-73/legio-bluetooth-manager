using BtFlick.Core.Model;

namespace BtFlick.Core.Services;

/// <summary>
/// The single source of truth the UI binds to. Merges two views of the same
/// devices: the paired-device cache supplies identity (name, class, last seen),
/// the WinRT watcher supplies live reachability and link state.
/// </summary>
/// <remarks>
/// Neither source is sufficient alone. The cache knows every paired device but
/// its fConnected goes stale; the watcher is live but only ever mentions
/// endpoints the radio can currently see.
/// </remarks>
public sealed class DeviceRegistry : IDisposable
{
    private readonly IPairedDeviceEnumerator _enumerator;
    private readonly ILiveDeviceWatcher _watcher;
    private readonly TimeProvider _time;

    private readonly Dictionary<ulong, PairedDevice> _devices = new();
    private readonly object _gate = new();
    private bool _disposed;

    public DeviceRegistry(
        IPairedDeviceEnumerator enumerator,
        ILiveDeviceWatcher watcher,
        TimeProvider? timeProvider = null)
    {
        _enumerator = enumerator;
        _watcher = watcher;
        _time = timeProvider ?? TimeProvider.System;
        _watcher.Changed += OnWatcherChanged;
    }

    /// <summary>
    /// Raised after any change to the device set. Fires on the watcher's thread -
    /// subscribers on a UI thread must marshal.
    /// </summary>
    public event EventHandler? DevicesChanged;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Rescan();
        _watcher.Start();
    }

    public void Stop() => _watcher.Stop();

    /// <summary>
    /// Re-reads the paired-device cache. Needed after a device is paired or
    /// unpaired elsewhere - the watcher alone will not tell us about that.
    /// </summary>
    public void Rescan()
    {
        var paired = _enumerator.Enumerate();
        lock (_gate)
        {
            var seen = new HashSet<ulong>();
            foreach (var device in paired)
            {
                seen.Add(device.Address.Value);
                // Preserve the watcher's live view; the cache's own IsConnected
                // and IsEnumerated lag behind it.
                _devices[device.Address.Value] = _devices.TryGetValue(device.Address.Value, out var known)
                    ? device with { IsConnected = known.IsConnected, IsEnumerated = known.IsEnumerated }
                    : device;
            }

            foreach (var gone in _devices.Keys.Where(k => !seen.Contains(k)).ToList())
                _devices.Remove(gone);
        }

        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Current devices, newest state, sorted for display.</summary>
    public IReadOnlyList<PairedDevice> Snapshot()
    {
        lock (_gate)
        {
            return _devices.Values
                .OrderByDescending(d => d.IsConnected)
                .ThenByDescending(d => d.IsAudioDevice)
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
    }

    public PairedDevice? Find(BluetoothAddress address)
    {
        lock (_gate) return _devices.GetValueOrDefault(address.Value);
    }

    private void OnWatcherChanged(object? sender, DeviceLiveState state)
    {
        if (state.Kind == LiveChangeKind.EnumerationCompleted)
        {
            DevicesChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (state.Address.IsEmpty) return;

        var changed = false;
        lock (_gate)
        {
            if (!_devices.TryGetValue(state.Address.Value, out var existing))
            {
                // Watcher saw a paired device the cache did not list. Re-reading
                // one device is cheap; a full rescan under the lock is not.
                var fetched = _enumerator.Refresh(state.Address);
                if (fetched is null) return;
                existing = fetched;
                changed = true;
            }

            var updated = existing with
            {
                IsEnumerated = state.Kind != LiveChangeKind.Disappeared,
                IsConnected = state.IsConnected ?? existing.IsConnected,
                Name = state.Name ?? existing.Name,
                LastSeen = state.ObservedAt
            };

            if (changed || updated != existing)
            {
                _devices[state.Address.Value] = updated;
                changed = true;
            }
        }

        if (changed) DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Convenience for the UI: resolve a device's display state now.</summary>
    public DeviceState StateOf(PairedDevice device, IBluetoothConnectionService connections)
        => device.GetState(connections.IsBusy(device.Address), _time.GetUtcNow());

    public void Dispose()
    {
        if (_disposed) return;
        _watcher.Changed -= OnWatcherChanged;
        _watcher.Dispose();
        _disposed = true;
    }
}
