using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using H.NotifyIcon;

namespace Mica.Brightness;

public partial class App : Application
{
    private TaskbarIcon? tray;
    private readonly TrayToggle toggle = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var output = Probe.Output();
        if (output != null)
        {
            Shutdown(await Probe.Run(output, async () =>
            {
                var window = CreateWindow(out var panel);
                var handle = new WindowInteropHelper(window).EnsureHandle();
                if (!window.Topmost || window.ShowInTaskbar)
                    throw new InvalidOperationException("Expected topmost WPF flyout outside the taskbar.");
                var size = new Size(Placement.Width, Placement.Height);
                panel.Measure(size);
                panel.Arrange(new Rect(size));
                panel.UpdateLayout();
                await panel.VerifyAsync(handle);
                panel.UpdateLayout();

                var target = new RenderTargetBitmap(Placement.Width * 2, Placement.Height * 2,
                    192, 192, PixelFormats.Pbgra32);
                target.Render(panel);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(target));
                using var stream = File.Open(Path.Combine(output, "panel.png"), FileMode.CreateNew);
                png.Save(stream);
                window.Close();
            }));
            return;
        }

        var popup = CreateWindow(out var controls);
        var handle = new WindowInteropHelper(popup).EnsureHandle();
        var click = new TrayCommand(() =>
        {
            switch (toggle.Click(popup.IsVisible, Environment.TickCount64))
            {
                case TrayAction.Hide:
                    popup.Hide();
                    return;
                case TrayAction.Ignore:
                    return;
            }
            Placement.Move(handle);
            popup.Show();
            popup.Activate();
            controls.FocusBrightness();
        });
        tray = new TaskbarIcon
        {
            ToolTipText = "Mica · 屏幕亮度模拟 (WPF)",
            IconSource = BitmapFrame.Create(new Uri(Path.Combine(AppContext.BaseDirectory, "Mica.ico"))),
            NoLeftClickDelay = true,
            LeftClickCommand = click,
            RightClickCommand = click
        };
        tray.ForceCreate(enablesEfficiencyMode: false);
    }

    private Window CreateWindow(out Panel panel)
    {
        panel = new Panel();
        var window = new Window
        {
            Title = "Mica · 屏幕亮度模拟 (WPF)",
            Content = panel,
            ShowInTaskbar = false,
            Topmost = true,
            Width = Placement.Width,
            Height = Placement.Height,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape)
                return;
            args.Handled = true;
            window.Hide();
        };
        window.Deactivated += (_, _) =>
        {
            if (window.IsVisible)
            {
                toggle.Deactivated(Environment.TickCount64);
                window.Hide();
            }
        };
        panel.HideRequested += window.Hide;
        panel.QuitRequested += () => Shutdown();
        window.Closed += (_, _) =>
        {
            if (tray != null)
                Shutdown();
        };
        return window;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        base.OnExit(e);
    }

    private sealed class TrayCommand(Action click) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => click();
    }
}
