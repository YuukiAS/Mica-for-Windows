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
    public const int Width = 368;
    public const int Height = 362;

    // Work area, pointer and native window bounds all use virtual-desktop pixels.
    public static Rectangle Near(Point anchor, Rectangle work, uint dpi)
    {
        int Scale(int dip) => (int)Math.Round(dip * (dpi / 96.0));
        int pad = Math.Min(Scale(8), (Math.Min(work.Width, work.Height) - 1) / 2);
        int width = Math.Min(Scale(Width), work.Width - 2 * pad);
        int height = Math.Min(Scale(Height), work.Height - 2 * pad);
        int x = Math.Clamp(anchor.X - width / 2, work.Left + pad, work.Right - pad - width);
        int y = anchor.Y - pad - height;
        if (y < work.Top + pad)
            y = anchor.Y + pad;
        y = Math.Clamp(y, work.Top + pad, work.Bottom - pad - height);
        return new(x, y, width, height);
    }

    public static unsafe Rectangle AtPointer()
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
        return Near(pointer, Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom), dpi);
    }

    public static bool IsVisible(nint hwnd) => PInvoke.IsWindowVisible(new HWND(hwnd));

    public static double WindowScale(nint hwnd) => PInvoke.GetDpiForWindow(new HWND(hwnd)) / 96.0;

    public static void Move(nint hwnd)
    {
        var r = AtPointer();
        if (!PInvoke.SetWindowPos(new HWND(hwnd), default, r.X, r.Y, r.Width, r.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER))
            throw new System.ComponentModel.Win32Exception();
    }
}
