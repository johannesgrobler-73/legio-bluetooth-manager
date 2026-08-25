using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace BtFlick.App.Services;

/// <summary>
/// Places the popup at the mouse cursor, kept inside the work area of whichever
/// monitor the cursor is on.
/// </summary>
/// <remarks>
/// The maths happens in physical pixels, because that is the only coordinate
/// space the cursor and the monitor work area agree on. The result is converted
/// back to DIPs and assigned to Window.Left/Top rather than pushed through
/// SetWindowPos: WPF keeps its own copy of those properties and re-asserts them
/// on the next layout pass, which silently undoes a raw SetWindowPos.
/// </remarks>
public static class PopupPlacement
{
    private const int MonitorDefaultToNearest = 0x00000002;

    /// <summary>Gap between the cursor and the popup edge, in DIPs.</summary>
    private const double CursorGap = 8;

    /// <summary>Where the popup was last parked while its size settled.</summary>
    public static readonly Point OffScreen = new(-32000, -32000);

    /// <summary>
    /// Positions <paramref name="window"/> near the cursor. Call once the
    /// window's size has settled - SizeToContent means ActualHeight is only
    /// correct after a layout pass.
    /// </summary>
    /// <returns>A description of what was computed, for the log.</returns>
    public static string PlaceAtCursor(Window window)
    {
        if (!GetCursorPos(out var cursor)) return "GetCursorPos failed";

        var monitor = MonitorFromPoint(cursor, MonitorDefaultToNearest);
        var info = MONITORINFO.Create();
        if (!GetMonitorInfo(monitor, ref info)) return "GetMonitorInfo failed";

        // VisualTreeHelper reports the scale WPF is actually rendering this
        // window at, which is what relates its DIPs to screen pixels.
        var dpi = VisualTreeHelper.GetDpi(window);
        var scaleX = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX;
        var scaleY = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY;

        var width = window.ActualWidth * scaleX;
        var height = window.ActualHeight * scaleY;
        var gapX = CursorGap * scaleX;
        var gapY = CursorGap * scaleY;

        var work = info.rcWork;

        // Prefer up-and-right of the cursor, the direction a tray popup grows.
        var left = cursor.X + gapX;
        if (left + width > work.right) left = cursor.X - width - gapX;
        left = Clamp(left, work.left, Math.Max(work.left, work.right - width));

        var top = cursor.Y - height - gapY;
        if (top < work.top) top = cursor.Y + gapY;
        top = Clamp(top, work.top, Math.Max(work.top, work.bottom - height));

        window.Left = left / scaleX;
        window.Top = top / scaleY;

        return $"cursor=({cursor.X},{cursor.Y}) work=({work.left},{work.top},{work.right},{work.bottom}) " +
               $"dpi={scaleX:0.##} size={window.ActualWidth:0}x{window.ActualHeight:0}dip " +
               $"placed=({window.Left:0},{window.Top:0})dip";
    }

    private static double Clamp(double value, double min, double max)
        => value < min ? min : value > max ? max : value;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        public static MONITORINFO Create()
            => new() { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
