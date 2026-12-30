using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using H.NotifyIcon.Core;
using Mica.Brightness;
using Xunit;

namespace Mica.Displays.Tests;

// Opt in on a workstation with the installed tray app already running.
// Read-only: never sends input, invokes setters or captures the desktop.
internal static class NativeProbe
{
    // Opt-in WPF simulator for the two-device layout. No hardware reads or writes.
    public static async Task CaptureFixtureAsync(Panel panel, string directory)
    {
        var window = new Window
        {
            Style = null, Content = panel, Width = Placement.Width, Height = Placement.Height,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false
        };
        try
        {
            window.Show();
            await Task.Delay(400);
            Assert.Equal(Placement.Width, panel.ActualWidth);
            Assert.Equal(Placement.Height, panel.ActualHeight);
            Assert.Equal(0, panel.Viewport.ScrollableHeight);
            var image = new RenderTargetBitmap(Placement.Width, Placement.Height, 96, 96, PixelFormats.Pbgra32);
            image.Render(panel);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(directory, "MW-004-impl.png"));
            png.Save(stream);
        }
        finally { window.Close(); }
    }

    public static async Task CaptureAsync(string directory)
    {
        var panel = new Panel(new WindowsDisplays());
        var size = new Size(Placement.Width, Placement.Height);
        panel.Refresh();
        for (int i = 0; i < 200 && !panel.Cards.IsEnabled; i++)
            await Task.Delay(25);
        Assert.NotEmpty(panel.Cards.Children);
        panel.Measure(size);
        panel.Arrange(new Rect(size));
        panel.UpdateLayout();
        await Task.Delay(400);

        var report = new List<string>();
        foreach (DisplayCard row in panel.Cards.Children)
        {
            report.Add($"{row.Model.Text} | {row.Details.Text} | {row.Percent.Text} | enabled={row.Level.IsEnabled}");
            Assert.Equal(row.Device.CanAdjust, row.Level.IsEnabled);
            Assert.Equal(row.Device.Percent is int p ? $"{p}%" : "—", row.Percent.Text);
            if (!row.Level.IsEnabled)
                Assert.False(string.IsNullOrWhiteSpace(row.Device.Error));
        }
        report.Add($"linked={panel.Link.IsChecked}, link enabled={panel.Link.IsEnabled}, feedback={panel.Feedback.Text}");
        var bitmap = new RenderTargetBitmap(Placement.Width * 2, Placement.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(panel);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(directory, "brightness-native.png")))
            png.Save(stream);

        // Resolve the same standard tray identity as the installed entry assembly,
        // without creating a second notification icon.
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "YuukiAS.Mica", "current", "Mica.App.exe");
        using var icon = new TrayIcon(path + "_"); // H.NotifyIcon 2.4.1 appends '_' and the optional postfix.
        var identifier = new Identifier { Size = Marshal.SizeOf<Identifier>(), Id = icon.Id };
        int result = Shell_NotifyIconGetRect(ref identifier, out var rect);
        report.Add($"Shell_NotifyIconGetRect=0x{result:X8}, bounds={rect.Left},{rect.Top},{rect.Right},{rect.Bottom}");
        File.WriteAllLines(Path.Combine(directory, "brightness-native.txt"), report);
        Assert.True(result >= 0 && rect.Right > rect.Left && rect.Bottom > rect.Top, report[^1]);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Identifier
    {
        public int Size;
        public nint Window;
        public uint Number;
        public Guid Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref Identifier identifier, out Bounds rect);
}
