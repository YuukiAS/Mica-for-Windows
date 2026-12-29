using System.Runtime.InteropServices;
using System.Windows.Threading;
using Mica.Audio;
using Microsoft.Win32;

namespace Mica.Brightness;

internal sealed class AudioMonitor : IDisposable
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool locked, asleep, disposed;
    private readonly Reconnect controller;

    internal AudioMonitor(Reconnect controller, Preference preference)
    {
        this.controller = controller;
        timer.Tick += Poll;
        controller.Changed += Schedule;
        SystemEvents.SessionSwitch += Switch;
        SystemEvents.PowerModeChanged += Power;
        var settings = preference.LoadSettings();
        controller.SetAutomatic(settings.Id, settings.AllowColdAttachWhenOccupancyUnknown);
        Poll(null, EventArgs.Empty);
    }

    private void Schedule() => timer.IsEnabled = !disposed && controller.Automatic.HasValue && !locked && !asleep;

    private void Switch(object sender, SessionSwitchEventArgs e) => dispatcher.InvokeAsync(() =>
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff) locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect
            or SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionLogon) locked = false;
        else return;
        Poll(sender, e);
    });

    private void Power(object sender, PowerModeChangedEventArgs e) => dispatcher.InvokeAsync(() =>
    {
        if (e.Mode == PowerModes.Suspend) asleep = true;
        else if (e.Mode == PowerModes.Resume) asleep = false;
        else return;
        Poll(sender, e);
    });

    private async void Poll(object? sender, EventArgs e)
    {
        if (disposed) return;
        Schedule();
        var state = asleep ? Session.Asleep : locked ? Session.Locked :
            controller.Automatic.HasValue && (IsIdle() || !CanAccessDesktop()) ? Session.Idle : Session.Active;
        await controller.ActivityAsync(state);
    }

    // Starting while locked (or resuming before SessionSwitch) must not be
    // treated as an unlocked workstation solely because the last input is recent.
    private static bool CanAccessDesktop()
    {
        nint handle = OpenInputDesktop(0, false, 1); // DESKTOP_READOBJECTS
        if (handle == 0) return false;
        return CloseDesktop(handle);
    }

    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);

    private static bool IsIdle()
    {
        var input = new LastInput { Size = 8 };
        return !GetLastInputInfo(ref input) || unchecked((uint)Environment.TickCount - input.Tick) >= 300000;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size, Tick; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);

    public void Dispose()
    {
        disposed = true;
        SystemEvents.SessionSwitch -= Switch;
        SystemEvents.PowerModeChanged -= Power;
        controller.Changed -= Schedule;
        timer.Stop();
        controller.Dispose();
    }
}
