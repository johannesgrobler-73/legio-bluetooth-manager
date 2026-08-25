using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using BtFlick.App.Services;
using BtFlick.App.ViewModels;

namespace BtFlick.App.Views;

/// <summary>
/// The flyout. Behaves like a menu: appears at the cursor, dismisses on Escape
/// or when focus leaves, and is hidden rather than closed so it stays cheap to
/// reopen from the hotkey.
/// </summary>
public partial class PopupWindow : Window
{
    private readonly PopupViewModel _viewModel;

    /// <summary>
    /// Refreshes relative timestamps ("last seen 12m ago") and lets a device
    /// cross into the asleep state while the popup is open. Display only - it
    /// touches no radio APIs, so it does not undo the push-based design.
    /// </summary>
    private readonly DispatcherTimer _tick;

    /// <summary>
    /// True between Show() and the point the window has been positioned. The
    /// deactivate handler ignores that window, or the popup would dismiss itself
    /// while it is still parked off-screen.
    /// </summary>
    private bool _placing;

    public PopupWindow(PopupViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;

        _tick = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(20)
        };
        _tick.Tick += (_, _) => _viewModel.Rebuild();
    }

    /// <summary>Set by the app before a real shutdown.</summary>
    public bool AllowClose { get; set; }

    /// <summary>Shows the popup at the cursor and takes focus.</summary>
    public void ShowAtCursor()
    {
        _viewModel.Rebuild();

        _placing = true;
        // Park off-screen so the pre-layout size is never briefly visible in
        // the corner of the display.
        Left = PopupPlacement.OffScreen.X;
        Top = PopupPlacement.OffScreen.Y;

        Show();
        UpdateLayout();

        // SizeToContent settles the height on the layout pass, so the real
        // position can only be computed once that has run.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            AppLog.Write("place " + PopupPlacement.PlaceAtCursor(this));
            _placing = false;
            Activate();
            Focus();
        }));

        _tick.Start();
    }

    public void HidePopup()
    {
        _tick.Stop();
        Hide();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // Clicking anywhere else dismisses, the way a tray flyout should.
        if (!_placing) HidePopup();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        HidePopup();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Only the tray menu's Exit really closes the app; everything else hides.
        if (!AllowClose)
        {
            e.Cancel = true;
            HidePopup();
            return;
        }

        _tick.Stop();
        base.OnClosing(e);
    }
}
