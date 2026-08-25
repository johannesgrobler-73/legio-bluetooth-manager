using System;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace BtFlick.App.Services;

/// <summary>
/// A system-wide hotkey, registered against a message-only window so the app
/// can stay window-less until the popup is actually needed.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private const int HotkeyId = 0xB77F;

    private HwndSource? _source;
    private bool _registered;

    /// <summary>Raised on the UI thread when the gesture fires.</summary>
    public event EventHandler? Pressed;

    /// <summary>
    /// Set when registration failed - almost always because another app owns
    /// the same gesture. The tray menu surfaces this rather than failing silently.
    /// </summary>
    public string? LastError { get; private set; }

    public HotkeyGesture Current { get; private set; }

    /// <summary>
    /// Registers the gesture, replacing any previous one. Returns false if the
    /// gesture is already taken; the app stays usable via the tray icon.
    /// </summary>
    public bool Register(HotkeyGesture gesture)
    {
        LastError = null;
        Unregister();

        if (!gesture.IsValid)
        {
            LastError = "Hotkey needs at least one modifier.";
            return false;
        }

        _source ??= CreateMessageOnlyWindow();

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(gesture.Key);
        // MOD_NOREPEAT stops a held key from reopening the popup every repeat tick.
        var modifiers = ToNativeModifiers(gesture.Modifiers) | ModNoRepeat;

        if (!RegisterHotKey(_source.Handle, HotkeyId, modifiers, virtualKey))
        {
            var error = Marshal.GetLastWin32Error();
            LastError = error == 1409
                ? $"{gesture} is already used by another application."
                : $"Could not register {gesture} (error {error}).";
            return false;
        }

        Current = gesture;
        _registered = true;
        return true;
    }

    public void Unregister()
    {
        if (!_registered || _source is null) return;
        UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    private HwndSource CreateMessageOnlyWindow()
    {
        var source = new HwndSource(new HwndSourceParameters("btflick.hotkey")
        {
            // HWND_MESSAGE - never shown, never in the taskbar, still pumps messages.
            ParentWindow = new IntPtr(-3),
            Width = 0,
            Height = 0
        });
        source.AddHook(WndProc);
        return source;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey || wParam.ToInt32() != HotkeyId) return IntPtr.Zero;
        handled = true;
        Pressed?.Invoke(this, EventArgs.Empty);
        return IntPtr.Zero;
    }

    private static uint ToNativeModifiers(ModifierKeys modifiers)
    {
        uint value = 0;
        if (modifiers.HasFlag(ModifierKeys.Alt)) value |= 0x0001;
        if (modifiers.HasFlag(ModifierKeys.Control)) value |= 0x0002;
        if (modifiers.HasFlag(ModifierKeys.Shift)) value |= 0x0004;
        if (modifiers.HasFlag(ModifierKeys.Windows)) value |= 0x0008;
        return value;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public void Dispose()
    {
        Unregister();
        _source?.RemoveHook(WndProc);
        _source?.Dispose();
        _source = null;
    }
}
