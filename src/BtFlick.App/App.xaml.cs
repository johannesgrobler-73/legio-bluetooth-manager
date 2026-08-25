using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using BtFlick.App.Services;
using BtFlick.App.ViewModels;
using BtFlick.App.Views;
using BtFlick.Core.Model;
using BtFlick.Core.Services;
using H.NotifyIcon;

namespace BtFlick.App;

/// <summary>
/// Composition root. There is no main window - the app lives in the tray and
/// materialises the popup on demand.
/// </summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private TaskbarIcon? _trayIcon;
    private GlobalHotkey? _hotkey;
    private DeviceRegistry? _registry;
    private ConfigStore? _configStore;
    private AppConfig? _config;
    private PopupWindow? _popup;
    private PopupViewModel? _viewModel;

    private BitmapImage? _activeIcon;
    private BitmapImage? _idleIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Nothing in a tray app is visible when it fails, so record why.
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Write("dispatcher", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) AppLog.Write("domain", ex);
        };

        AppLog.Write($"startup args=[{string.Join(' ', e.Args)}]");

        // A second instance would register a second tray icon and fight over the
        // hotkey, so bail out quietly instead.
        _singleInstance = new Mutex(initiallyOwned: true, "btflick.singleinstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        _configStore = new ConfigStore();
        _config = _configStore.Load();
        DeviceStateRules.AsleepAfter = _config.AsleepAfter;

        var enumerator = new PairedDeviceEnumerator();
        var connections = new BluetoothConnectionService(enumerator);
        _registry = new DeviceRegistry(enumerator, new LiveDeviceWatcher());

        _viewModel = new PopupViewModel(
            _registry, connections, _configStore, _config,
            post: action => Dispatcher.BeginInvoke(action));

        _popup = new PopupWindow(_viewModel);

        BuildTrayIcon();
        RegisterHotkey();

        _registry.DevicesChanged += (_, _) => Dispatcher.BeginInvoke(UpdateTrayIcon);

        try
        {
            _registry.Start();
        }
        catch (Exception ex)
        {
            // Usually means the Bluetooth radio is off or absent. Say so rather
            // than leaving a tray icon that silently does nothing.
            _viewModel.StatusMessage = $"Bluetooth unavailable: {ex.Message}";
        }

        UpdateTrayIcon();

        if (_configStore.LastLoadError is { } configError)
            _viewModel.StatusMessage = $"Config could not be read ({configError}). Using defaults.";

        AppLog.Write($"ready devices={_registry.Snapshot().Count} hotkey={_hotkey?.Current} " +
                     $"hotkeyError={_hotkey?.LastError ?? "none"}");

        // --show opens the popup straight away. Useful when the hotkey is taken
        // by another app, and it is how the UI smoke test drives the flyout.
        if (e.Args.Any(a => string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase)))
            Dispatcher.BeginInvoke(ShowPopup);
    }

    private void BuildTrayIcon()
    {
        _activeIcon = LoadIcon("btflick-active.ico");
        _idleIcon = LoadIcon("btflick-idle.ico");

        _trayIcon = new TaskbarIcon
        {
            IconSource = _idleIcon,
            ToolTipText = "btflick",
            // Without this the first left-click waits out the double-click timer.
            NoLeftClickDelay = true,
            ContextMenu = BuildContextMenu()
        };

        _trayIcon.TrayLeftMouseUp += (_, _) => TogglePopup();
        _trayIcon.ForceCreate();
    }

    private ContextMenu BuildContextMenu()
    {
        var openItem = new MenuItem { Header = "Open" };
        openItem.Click += (_, _) => ShowPopup();

        var refreshItem = new MenuItem { Header = "Refresh devices" };
        refreshItem.Click += (_, _) =>
        {
            _registry?.Rescan();
            _viewModel?.Rebuild();
        };

        var startupItem = new MenuItem
        {
            Header = "Start with Windows",
            IsCheckable = true,
            IsChecked = StartupShortcut.Exists
        };
        startupItem.Click += (_, _) =>
        {
            if (!StartupShortcut.Set(startupItem.IsChecked))
            {
                // Put the checkbox back rather than lying about the state.
                startupItem.IsChecked = StartupShortcut.Exists;
                if (_viewModel is not null)
                    _viewModel.StatusMessage = "Could not update the Startup shortcut.";
            }
        };

        var configItem = new MenuItem { Header = "Open config file" };
        configItem.Click += (_, _) => OpenConfigFile();

        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => ExitApplication();

        var menu = new ContextMenu();
        menu.Items.Add(openItem);
        menu.Items.Add(refreshItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(startupItem);
        menu.Items.Add(configItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(exitItem);
        return menu;
    }

    private void RegisterHotkey()
    {
        _hotkey = new GlobalHotkey();
        _hotkey.Pressed += (_, _) => TogglePopup();

        if (!HotkeyGesture.TryParse(_config?.Hotkey, out var gesture))
            gesture = HotkeyGesture.Default;

        if (_hotkey.Register(gesture) || _viewModel is null) return;

        // The tray icon still works, so this is a warning rather than a failure.
        _viewModel.StatusMessage = _hotkey.LastError;
    }

    private void TogglePopup()
    {
        if (_popup is null) return;
        if (_popup.IsVisible) _popup.HidePopup();
        else ShowPopup();
    }

    private void ShowPopup()
    {
        if (_popup is null) return;
        AppLog.Write("ShowPopup");

        // Config is re-read on open so a hand-edited file takes effect without
        // a restart - the brief allows no settings UI beyond that file.
        if (_configStore is not null && _viewModel is not null)
        {
            _config = _configStore.Load();
            _viewModel.ApplyConfig(_config);
        }

        _popup.ShowAtCursor();
    }

    private void UpdateTrayIcon()
    {
        if (_trayIcon is null || _registry is null) return;

        var devices = _registry.Snapshot();
        var connected = devices.Where(d => d.IsConnected).ToList();

        _trayIcon.IconSource = connected.Count > 0 ? _activeIcon : _idleIcon;
        _trayIcon.ToolTipText = connected.Count switch
        {
            0 => "btflick - nothing connected",
            1 => $"btflick - {connected[0].Name}",
            _ => $"btflick - {connected.Count} devices connected"
        };
    }

    private void OpenConfigFile()
    {
        if (_configStore is null || _config is null) return;

        // Materialise the file first so "Open config file" is never a dead end
        // on a fresh install.
        if (!System.IO.File.Exists(_configStore.Path)) _configStore.Save(_config);

        try
        {
            Process.Start(new ProcessStartInfo(_configStore.Path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            if (_viewModel is not null)
                _viewModel.StatusMessage = $"Could not open the config file: {ex.Message}";
        }
    }

    private void ExitApplication()
    {
        if (_popup is not null)
        {
            _popup.AllowClose = true;
            _popup.Close();
        }

        Shutdown();
    }

    private static BitmapImage LoadIcon(string fileName) => new(new Uri(
        $"pack://application:,,,/Assets/{fileName}", UriKind.Absolute));

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _viewModel?.Dispose();
        _registry?.Dispose();
        _trayIcon?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
