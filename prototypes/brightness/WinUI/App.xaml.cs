using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.System;
using WinUIEx;

namespace Mica.Brightness;

public partial class App : Application
{
    private Window? popup;
    private TrayIcon? tray;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var output = Probe.Output();
        if (output != null)
        {
            Environment.ExitCode = await Probe.Run(output, async () =>
            {
                popup = CreateWindow(out var panel);
                // Before the first layout XamlRoot can still be null on an unshown window.
                var handle = WinRT.Interop.WindowNative.GetWindowHandle(popup);
                var scale = Placement.WindowScale(handle);
                popup.AppWindow.ResizeClient(new SizeInt32((int)Math.Ceiling(Placement.Width * scale),
                    (int)Math.Ceiling(Placement.Height * scale)));
                var size = new Windows.Foundation.Size(Placement.Width, Placement.Height);
                panel.Measure(size);
                panel.Arrange(new Windows.Foundation.Rect(default, size));
                panel.UpdateLayout();
                await panel.VerifyAsync(handle);
                panel.UpdateLayout();
                await SavePanel(panel, output, scale);
            });
            popup?.Close();
            Exit();
            return;
        }

        popup = CreateWindow(out var controls);
        void Open(TrayIcon _, TrayIconEventArgs args)
        {
            Placement.Move(WinRT.Interop.WindowNative.GetWindowHandle(popup));
            popup.Activate();
            controls.FocusBrightness();
        }

        tray = new TrayIcon(1u, Path.Combine(AppContext.BaseDirectory, "Mica.ico"),
            "Mica · 屏幕亮度模拟 (WinUI)");
        tray.Selected += Open;
        tray.ContextMenu += Open;
        tray.IsVisible = true;
    }

    private Window CreateWindow(out Panel panel)
    {
        panel = new Panel();
        var window = new Window { Title = "Mica · 屏幕亮度模拟 (WinUI)", Content = panel };
        window.AppWindow.IsShownInSwitchers = false;
        var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        panel.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, args) =>
        {
            if (args.Key != VirtualKey.Escape)
                return;
            args.Handled = true;
            window.AppWindow.Hide();
        }), true);
        window.Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated && window.AppWindow.IsVisible)
                window.AppWindow.Hide();
        };
        panel.HideRequested += window.AppWindow.Hide;
        panel.QuitRequested += window.Close;
        window.Closed += (_, _) => tray?.Dispose();
        return window;
    }

    private static async Task SavePanel(Panel panel, string output, double scale)
    {
        var target = new RenderTargetBitmap();
        await target.RenderAsync(panel);
        var pixels = await target.GetPixelsAsync();
        using var stream = File.Open(Path.Combine(output, "panel.png"), FileMode.CreateNew);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream.AsRandomAccessStream());
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)target.PixelWidth, (uint)target.PixelHeight,
            scale * 96, scale * 96, pixels.ToArray());
        await encoder.FlushAsync();
    }
}
