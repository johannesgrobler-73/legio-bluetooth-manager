using System;
using System.Threading.Tasks;
using System.Windows.Input;
using BtFlick.Core.Model;
using BtFlick.Core.Services;

namespace BtFlick.App.ViewModels;

/// <summary>One device row in the popup.</summary>
public sealed class DeviceRowViewModel : ObservableObject
{
    private readonly Func<DeviceRowViewModel, Task> _connect;
    private readonly Func<DeviceRowViewModel, Task> _disconnect;
    private readonly Action<DeviceRowViewModel> _toggleFavourite;

    private PairedDevice _device;
    private DeviceState _state;
    private bool _isFavourite;
    private string? _lastMessage;
    private int _attemptNumber;
    private int _attemptTotal;

    public DeviceRowViewModel(
        PairedDevice device,
        DeviceState state,
        bool isFavourite,
        Func<DeviceRowViewModel, Task> connect,
        Func<DeviceRowViewModel, Task> disconnect,
        Action<DeviceRowViewModel> toggleFavourite)
    {
        _device = device;
        _state = state;
        _isFavourite = isFavourite;
        _connect = connect;
        _disconnect = disconnect;
        _toggleFavourite = toggleFavourite;

        ConnectCommand = new AsyncRelayCommand(() => _connect(this), () => CanConnect);
        DisconnectCommand = new AsyncRelayCommand(() => _disconnect(this), () => CanDisconnect);
        ToggleFavouriteCommand = new RelayCommand(() => _toggleFavourite(this));
    }

    public BluetoothAddress Address => _device.Address;

    public PairedDevice Device
    {
        get => _device;
        private set
        {
            if (SetProperty(ref _device, value)) OnPropertyChanged(nameof(Name));
        }
    }

    public string Name => _device.Name;

    public DeviceState State
    {
        get => _state;
        private set
        {
            if (!SetProperty(ref _state, value)) return;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(CanConnect));
            OnPropertyChanged(nameof(CanDisconnect));
            OnPropertyChanged(nameof(IsBusy));
            RaiseCommandStates();
        }
    }

    public bool IsFavourite
    {
        get => _isFavourite;
        set
        {
            if (SetProperty(ref _isFavourite, value)) OnPropertyChanged(nameof(FavouriteGlyph));
        }
    }

    /// <summary>Filled star when pinned - the affordance for promoting from "other".</summary>
    public string FavouriteGlyph => _isFavourite ? "★" : "☆";

    /// <summary>Outcome of the last manual action, shown until the next one.</summary>
    public string? LastMessage
    {
        get => _lastMessage;
        set
        {
            if (SetProperty(ref _lastMessage, value)) OnPropertyChanged(nameof(HasLastMessage));
        }
    }

    public bool HasLastMessage => !string.IsNullOrEmpty(_lastMessage);

    public bool IsBusy => _state == DeviceState.Connecting;

    /// <summary>
    /// Out-of-range devices offer no action at all - the brief is explicit that
    /// a click which cannot possibly work must not be presented.
    /// </summary>
    public bool CanConnect => _state is DeviceState.Disconnected or DeviceState.Asleep;

    public bool CanDisconnect => _state == DeviceState.Connected;

    public ICommand ConnectCommand { get; }

    public ICommand DisconnectCommand { get; }

    public ICommand ToggleFavouriteCommand { get; }

    public string StatusText => _state switch
    {
        DeviceState.Connected => "Connected",
        DeviceState.Connecting when _attemptTotal > 1 => $"Connecting… ({_attemptNumber} of {_attemptTotal})",
        DeviceState.Connecting => "Connecting…",
        DeviceState.Asleep => _device.LastSeen is { } seen
            ? $"Asleep · last seen {FormatLastSeen(seen)}"
            : "Asleep",
        DeviceState.OutOfRange => "Out of range",
        _ => "Disconnected"
    };

    /// <summary>
    /// Marks an attempt in progress. <paramref name="total"/> above one drives the
    /// attempt counter the Phase 4 watchdog will need.
    /// </summary>
    public void BeginAttempt(int number = 1, int total = 1)
    {
        _attemptNumber = number;
        _attemptTotal = total;
        LastMessage = null;
        State = DeviceState.Connecting;
    }

    /// <summary>Applies a fresh snapshot without losing the last action's message.</summary>
    public void Update(PairedDevice device, DeviceState state, bool isFavourite)
    {
        Device = device;
        IsFavourite = isFavourite;
        State = state;
        // The asleep row shows a timestamp, so it must refresh even when the
        // state enum itself has not changed.
        OnPropertyChanged(nameof(StatusText));
    }

    private void RaiseCommandStates()
    {
        (ConnectCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (DisconnectCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
    }

    private static string FormatLastSeen(DateTimeOffset seen)
    {
        var local = seen.ToLocalTime();
        var age = DateTimeOffset.Now - local;
        return age switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } => $"{age.TotalMinutes:0}m ago",
            { TotalDays: < 1 } => local.ToString("HH:mm"),
            _ => local.ToString("ddd HH:mm")
        };
    }
}
