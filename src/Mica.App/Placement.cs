using System.Drawing;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Mica.Brightness;

public static class Placement
{
    public const int Width = 380;
    public const int Height = 540;

    // The native frame occupies space outside the XAML content. Its thickness is measured
    // in logical units on the current monitor, then scaled with the panel for the target.
    public static Size OuterSize(double scale, SizeF frame) => new(
        (int)Math.Round((Width + frame.Width) * scale, MidpointRounding.AwayFromZero),
        (int)Math.Round((Height + frame.Height) * scale, MidpointRounding.AwayFromZero));

    // Work area, pointer and native window bounds all use virtual-desktop pixels.
    public static Rectangle Near(Point anchor, Rectangle work, uint dpi, SizeF frame = default)
    {
        double scale = ScaleFor(dpi);
        Size outer = OuterSize(scale, frame);
        int pad = Math.Min((int)Math.Round(8 * scale), (Math.Min(work.Width, work.Height) - 1) / 2);
        int width = Math.Min(outer.Width, work.Width - 2 * pad);
        int height = Math.Min(outer.Height, work.Height - 2 * pad);
        int x = Math.Clamp(anchor.X - width / 2, work.Left + pad, work.Right - pad - width);
        int y = anchor.Y - pad - height;
        if (y < work.Top + pad)
            y = anchor.Y + pad;
        y = Math.Clamp(y, work.Top + pad, work.Bottom - pad - height);
        return new(x, y, width, height);
    }

    public static unsafe Rectangle AtPointer(SizeF frame)
    {
        if (!PInvoke.GetCursorPos(out var pointer))
            throw new System.ComponentModel.Win32Exception();

        var monitor = PInvoke.MonitorFromPoint(pointer, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        MONITORINFO info = new() { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo(monitor, ref info))
            throw new System.ComponentModel.Win32Exception();

        if (PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out var dpi, out _).Failed)
            dpi = 96;
        var r = info.rcWork;
        return Near(pointer, Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom), dpi, frame);
    }

    public static bool IsVisible(nint hwnd) => PInvoke.IsWindowVisible(new HWND(hwnd));

    private static double ScaleFor(uint dpi) => dpi == 0 ? 1.0 : dpi / 96.0;

    public static double WindowScale(nint hwnd) => ScaleFor(PInvoke.GetDpiForWindow(new HWND(hwnd)));

    public static void Move(nint hwnd, Rectangle bounds, double contentHeight)
    {
        // Keep the tray edge fixed when the asynchronous display list changes.
        int height = Math.Clamp((int)Math.Ceiling(contentHeight * WindowScale(hwnd)), 1, bounds.Height);
        if (!PInvoke.SetWindowPos(new HWND(hwnd), default, bounds.X, bounds.Bottom - height, bounds.Width, height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER))
            throw new System.ComponentModel.Win32Exception();
    }
}
