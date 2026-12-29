using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using H.NotifyIcon;
using Microsoft.Win32;
using Mica.Displays;
using Mica.Audio;

namespace Mica.Brightness;

public partial class App : Application
{
    private readonly TrayToggle toggle = new();
    private TaskbarIcon? tray;
    private Mutex? instance;
    private EventWaitHandle? activate;
    private RegisteredWaitHandle? listener;
    private Panel? panel;
    private AudioMonitor? audio;
    private TransferTray? transfer;
    private readonly GeminiTray gemini = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--startup-on"] or ["--startup-off"])
        {
            bool enable = e.Args[0] == "--startup-on";
            try
            {
                if (enable)
                    StartupEntry.Enable();
                else
                    StartupEntry.Disable();
                Shutdown(StartupEntry.Enabled == enable ? 0 : 1);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Shutdown(1);
            }
            return;
        }

#if MICA_SMOKE
        var suffix = ".Smoke." + Environment.ProcessId;
        PrepareSmoke();
#else
        const string suffix = "";
#endif
        // Create the event first. A second launch during initialization is queued.
        var scope = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = true };
        activate = new EventWaitHandle(false, EventResetMode.AutoReset, "YuukiAS.Mica.Show" + suffix, scope);
        instance = new Mutex(false, "YuukiAS.Mica.Tray" + suffix, scope, out bool first);
        if (!first)
        {
            activate.Set();
            Shutdown();
            return;
        }

        var window = CreateWindow();
        var handle = new WindowInteropHelper(window).EnsureHandle();
        System.Drawing.Rectangle bounds = default;
        void FitContent()
        {
            if (bounds.IsEmpty)
                return;
            double height = panel!.Body.ActualHeight + 2; // Outer border
            Placement.Move(handle, bounds, height);
        }
        panel!.Body.SizeChanged += (_, _) => FitContent();
        void ShowPanel()
        {
            if (Dispatcher.HasShutdownStarted)
                return;
#if MICA_SMOKE
            bounds = new((int)SystemParameters.VirtualScreenLeft - 3000, -3000, Placement.Width, Placement.Height);
#else
            bounds = Placement.AtPointer(default);
#endif
            Placement.Move(handle, bounds, Placement.Height);
            ShowTrayWindow(window);
            FitContent();
            panel.Refresh();
        }

        var click = new TrayCommand(() =>
        {
            switch (toggle.Click(window.IsVisible, Environment.TickCount64))
            {
                case TrayAction.Hide:
                    window.Hide();
                    break;
                case TrayAction.Show:
                    ShowPanel();
                    break;
            }
        });
        tray = CreateTray(click, () => (transfer ??= new TransferTray(Environment.MachineName)).Open(),
            Modifiers, gemini.Open);
        listener = ThreadPool.RegisterWaitForSingleObject(activate,
            (_, _) => Dispatcher.InvokeAsync(ShowPanel), null, Timeout.Infinite, false);
        SystemEvents.DisplaySettingsChanged += OnDisplayChange;
        SystemEvents.PowerModeChanged += OnPowerChange;
#if MICA_SMOKE
        Dispatcher.InvokeAsync(RunSmoke);
#endif
    }

    internal static void ShowTrayWindow(Window window)
    {
#if MICA_SMOKE
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Topmost = false;
        window.Opacity = 0;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = SystemParameters.VirtualScreenLeft - 3000;
        window.Top = SystemParameters.VirtualScreenTop - 3000;
        window.Show();
#else
        window.Show();
        window.Activate();
#endif
    }

    internal static TaskbarIcon CreateTray(ICommand panelCommand, Action openTransfer, Func<ModifierKeys> modifiers, Action? openGemini = null)
    {
        var click = new TrayCommand(() =>
        {
            if (modifiers() == ModifierKeys.Shift) openTransfer();
            else panelCommand.Execute(null);
        });
        var icon = new TaskbarIcon
        {
            ToolTipText = "Mica 屏幕亮度　Shift + 单击打开局域网互传",
            IconSource = BitmapFrame.Create(new Uri(Path.Combine(AppContext.BaseDirectory, "Mica.ico"))),
            NoLeftClickDelay = true,
            LeftClickCommand = new TrayCommand(() =>
            {
                if (modifiers() == ModifierKeys.Control && openGemini != null) openGemini();
                else click.Execute(null);
            }),
            RightClickCommand = click
        };
        icon.ForceCreate(enablesEfficiencyMode: false);
        return icon;
    }

    private void OnDisplayChange(object? sender, EventArgs args) =>
        Dispatcher.InvokeAsync(() => panel?.TopologyChanged());

    private void OnPowerChange(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume)
            OnDisplayChange(sender, args);
    }

#if !MICA_SMOKE
    private static ModifierKeys Modifiers() => Keyboard.Modifiers;
#endif

    private Window CreateWindow()
    {
#if MICA_SMOKE
        panel = new Panel(guard, new PresetStore(Path.Combine(smokeRoot, "preset.json")));
        var controller = smokeController = new Reconnect(new ReadOnlyAudio(), () => TimeSpan.FromMilliseconds(Environment.TickCount64));
        var preference = new Preference(Path.Combine(smokeRoot, "headset.txt"));
        Check(preference.Save(Guid.NewGuid()), "isolated timer preference");
#else
        panel = new Panel(new WindowsDisplays());
        var controller = new Reconnect(new WindowsHeadsets(), () => TimeSpan.FromMilliseconds(Environment.TickCount64));
        var preference = new Preference(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "YuukiAS.Mica", "headset.txt"));
#endif
        panel.AttachAudio(controller, preference);
        audio = new AudioMonitor(controller, preference);
        var window = new Window
        {
            Title = "Mica 屏幕亮度",
            Style = null, // The themed window minimum size exceeds the tray frame.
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
        window.DpiChanged += (_, _) => panel.CheckColors();
        window.IsVisibleChanged += (_, _) => { if (!window.IsVisible) panel.Dismiss(); };
        window.Closing += (_, args) => { if (!panel.StopColors()) args.Cancel = true; };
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
        window.Closed += (_, _) =>
        {
            if (tray != null)
                Shutdown();
        };
        return window;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (tray != null)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChange;
            SystemEvents.PowerModeChanged -= OnPowerChange;
            tray.Dispose();
        }
        audio?.Dispose();
        panel?.StopColors();
#if MICA_SMOKE
        Log("audio and display stopped");
#endif
        if (transfer != null) transfer.DisposeAsync().AsTask().GetAwaiter().GetResult();
#if MICA_SMOKE
        Log("transfer stopped");
#endif
        listener?.Unregister(null);
        activate?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }

    private sealed class TrayCommand(Action click) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => click();
    }
}
