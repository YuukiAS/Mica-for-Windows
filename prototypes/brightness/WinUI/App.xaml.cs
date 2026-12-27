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
    private readonly TrayToggle toggle = new();

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var output = Probe.Output();
        if (output != null)
        {
            Environment.ExitCode = await Probe.Run(output, async () =>
            {
                popup = CreateWindow(out var panel);
                var presenter = (OverlappedPresenter)popup.AppWindow.Presenter;
                if (!presenter.IsAlwaysOnTop || !presenter.HasBorder || presenter.HasTitleBar)
                    throw new InvalidOperationException("Expected topmost WinUI frame without a title bar.");
                // Before the first layout XamlRoot can still be null on an unshown window.
                var handle = WinRT.Interop.WindowNative.GetWindowHandle(popup);
                var scale = Placement.WindowScale(handle);
                var outer = Placement.OuterSize(scale, Frame(popup, scale));
                popup.AppWindow.Resize(new SizeInt32(outer.Width, outer.Height));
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
        void Click(TrayIcon _, TrayIconEventArgs args)
        {
            switch (toggle.Click(popup.AppWindow.IsVisible, Environment.TickCount64))
            {
                case TrayAction.Hide:
                    popup.AppWindow.Hide();
                    return;
                case TrayAction.Ignore:
                    return;
            }
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(popup);
            Placement.Move(handle, Frame(popup, Placement.WindowScale(handle)));
            popup.Activate();
            controls.FocusBrightness();
        }

        tray = new TrayIcon(1u, Path.Combine(AppContext.BaseDirectory, "Mica.ico"),
            "Mica · 屏幕亮度模拟 (WinUI)");
        tray.Selected += Click;
        tray.ContextMenu += Click;
        tray.IsVisible = true;
    }

    private static System.Drawing.SizeF Frame(Window window, double scale)
    {
        // ResizeClient assumes a caption even for our border-only presenter. Measure the
        // actual non-client area instead of hardcoding it for one Windows theme or DPI.
        var size = window.AppWindow.Size;
        var client = window.AppWindow.ClientSize;
        return new((float)(Math.Max(0, size.Width - client.Width) / scale),
            (float)(Math.Max(0, size.Height - client.Height) / scale));
    }

    private Window CreateWindow(out Panel panel)
    {
        panel = new Panel();
        var window = new Window { Title = "Mica · 屏幕亮度模拟 (WinUI)", Content = panel };
        window.AppWindow.IsShownInSwitchers = false;
        var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(true, false);
        presenter.IsAlwaysOnTop = true;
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
            {
                toggle.Deactivated(Environment.TickCount64);
                window.AppWindow.Hide();
            }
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
