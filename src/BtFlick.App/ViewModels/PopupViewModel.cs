using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using BtFlick.Core.Model;
using BtFlick.Core.Services;

namespace BtFlick.App.ViewModels;

/// <summary>
/// The popup's three sections, per the approved mockup: connected on top,
/// disconnected favourites below, everything else collapsed at the bottom.
/// </summary>
public sealed class PopupViewModel : ObservableObject
{
    private readonly DeviceRegistry _registry;
    private readonly IBluetoothConnectionService _connections;
    private readonly ConfigStore _configStore;
    private readonly Action<Action> _post;

    /// <summary>
    /// Rows are kept across refreshes so transient UI state - the outcome of the
    /// last click, the attempt counter - survives a watcher notification.
    /// </summary>
    private readonly Dictionary<ulong, DeviceRowViewModel> _rows = new();

    private AppConfig _config;
    private bool _isOthersExpanded;
    private string? _statusMessage;

    public PopupViewModel(
        DeviceRegistry registry,
        IBluetoothConnectionService connections,
        ConfigStore configStore,
        AppConfig config,
        Action<Action>? post = null)
    {
        _registry = registry;
        _connections = connections;
        _configStore = configStore;
        _config = config;
        _post = post ?? (action => action());

        RefreshCommand = new RelayCommand(() =>
        {
            _registry.Rescan();
            Rebuild();
        });

        _registry.DevicesChanged += OnDevicesChanged;
        Rebuild();
    }

    public ObservableCollection<DeviceRowViewModel> Connected { get; } = [];

    public ObservableCollection<DeviceRowViewModel> Favourites { get; } = [];

    public ObservableCollection<DeviceRowViewModel> Others { get; } = [];

    public ICommand RefreshCommand { get; }

    public bool IsOthersExpanded
    {
        get => _isOthersExpanded;
        set => SetProperty(ref _isOthersExpanded, value);
    }

    public bool HasConnected => Connected.Count > 0;

    public bool HasFavourites => Favourites.Count > 0;

    public bool HasOthers => Others.Count > 0;

    public string OthersHeader => $"Other paired devices ({Others.Count})";

    /// <summary>Popup-level message - config write failures, empty states.</summary>
    public string? StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (SetProperty(ref _statusMessage, value)) OnPropertyChanged(nameof(HasStatusMessage));
        }
    }

    public bool HasStatusMessage => !string.IsNullOrEmpty(_statusMessage);

    /// <summary>Re-evaluates every row. Cheap - it touches no radio APIs.</summary>
    public void Rebuild()
    {
        var devices = _registry.Snapshot();
        var now = DateTimeOffset.Now;

        var connected = new List<DeviceRowViewModel>();
        var favourites = new List<DeviceRowViewModel>();
        var others = new List<DeviceRowViewModel>();

        foreach (var device in devices)
        {
            var state = device.GetState(_connections.IsBusy(device.Address), now);
            var isFavourite = _config.IsFavourite(device.Address);
            var row = GetOrCreateRow(device, state, isFavourite);
            row.Update(device, state, isFavourite);

            // A connecting favourite belongs with the favourites, not with the
            // connected devices - the spinner has to stay where it was clicked.
            if (state == DeviceState.Connected) connected.Add(row);
            else if (isFavourite) favourites.Add(row);
            else others.Add(row);
        }

        Sync(Connected, connected);
        Sync(Favourites, favourites);
        Sync(Others, others);

        foreach (var stale in _rows.Keys
                     .Where(k => devices.All(d => d.Address.Value != k)).ToList())
        {
            _rows.Remove(stale);
        }

        OnPropertyChanged(nameof(HasConnected));
        OnPropertyChanged(nameof(HasFavourites));
        OnPropertyChanged(nameof(HasOthers));
        OnPropertyChanged(nameof(OthersHeader));

        StatusMessage = devices.Count == 0
            ? "No paired Bluetooth devices. Pair one in Windows Settings first."
            : null;
    }

    /// <summary>Swaps in a reloaded config, e.g. after the file is edited by hand.</summary>
    public void ApplyConfig(AppConfig config)
    {
        _config = config;
        DeviceStateRules.AsleepAfter = config.AsleepAfter;
        Rebuild();
    }

    private DeviceRowViewModel GetOrCreateRow(PairedDevice device, DeviceState state, bool isFavourite)
    {
        if (_rows.TryGetValue(device.Address.Value, out var existing)) return existing;

        var row = new DeviceRowViewModel(
            device, state, isFavourite, ConnectAsync, DisconnectAsync, ToggleFavourite);
        _rows[device.Address.Value] = row;
        return row;
    }

    private async Task ConnectAsync(DeviceRowViewModel row)
    {
        row.BeginAttempt();
        var result = await _connections.ConnectAsync(row.Device).ConfigureAwait(true);

        // The brief calls out silent no-ops explicitly: report what happened,
        // success or failure, rather than just letting the spinner stop.
        row.LastMessage = result.IsSuccess ? null : result.Describe();
        _registry.Rescan();
        Rebuild();
    }

    private async Task DisconnectAsync(DeviceRowViewModel row)
    {
        row.BeginAttempt();
        var result = await _connections.DisconnectAsync(row.Device).ConfigureAwait(true);

        row.LastMessage = result.IsSuccess ? null : result.Describe();
        _registry.Rescan();
        Rebuild();
    }

    private void ToggleFavourite(DeviceRowViewModel row)
    {
        if (row.IsFavourite) _config.RemoveFavourite(row.Address);
        else _config.AddFavourite(row.Device);

        if (!_configStore.Save(_config))
            StatusMessage = $"Could not write {_configStore.Path} - favourites will not persist.";

        Rebuild();
    }

    private void OnDevicesChanged(object? sender, EventArgs e) => _post(Rebuild);

    /// <summary>
    /// Reconciles in place rather than clearing and refilling, so the popup does
    /// not flicker or lose focus every time the watcher fires.
    /// </summary>
    private static void Sync(
        ObservableCollection<DeviceRowViewModel> target, List<DeviceRowViewModel> desired)
    {
        for (var i = target.Count - 1; i >= 0; i--)
            if (!desired.Contains(target[i]))
                target.RemoveAt(i);

        for (var i = 0; i < desired.Count; i++)
        {
            var index = target.IndexOf(desired[i]);
            if (index < 0) target.Insert(i, desired[i]);
            else if (index != i) target.Move(index, i);
        }
    }

    public void Dispose() => _registry.DevicesChanged -= OnDevicesChanged;
}
