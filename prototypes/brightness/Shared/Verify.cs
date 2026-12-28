using System.Drawing;
using System.IO;
#if WPF
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Threading;
using System.Windows.Controls;
#else
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
#endif

namespace Mica.Brightness;

public sealed partial class Panel
{
    // No tray creation or window activation on this path. Exercise the same native controls,
    // event handlers and percentage labels as the interactive UI.
    private async Task ClickAsync(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
#if WPF
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
#else
        await Task.Yield();
#endif
    }

    public async Task VerifyAsync(nint handle)
    {
        if (Placement.IsVisible(handle))
            throw new InvalidOperationException("Verification requires a hidden window.");

        void Expect(int laptop, int portable, bool linked)
        {
            if (Laptop.Value != laptop || LaptopPercent.Text != $"{laptop}%" ||
                Portable.Value != portable || PortablePercent.Text != $"{portable}%" || Linked != linked)
                throw new InvalidOperationException($"Expected {laptop}/{portable}, linked={linked}.");
        }

        Expect(58, 32, false);
        Laptop.Value = 67;
        Expect(67, 32, false);
        Portable.Value = 0;
        Expect(67, 0, false);
        Linked = true;
        Expect(67, 0, true);
        Portable.Value = 100;
        Expect(100, 100, true);
        Laptop.Value = 19;
        Expect(19, 19, true);
        Linked = false;
        Laptop.Value = 75;
        Expect(75, 19, false);
        bool dismissed = false;
        HideRequested += () => dismissed = true;
        await ClickAsync(Dismiss);
        if (!dismissed || Placement.IsVisible(handle))
            throw new InvalidOperationException("Dismiss event missing or the offscreen window became visible.");
        Expect(75, 19, false);

        Linked = true;
        await ClickAsync(Reset);
        Expect(58, 32, false);
        Portable.Value = 41;
        Expect(58, 41, false);
        await ClickAsync(Reset);
        Expect(58, 32, false);
        // Capture the stable post-reset state, after the native toggle animation finishes.
        await Task.Delay(400);
        UpdateLayout();
        if (Math.Abs(ActualWidth - Placement.Width) > 1 || Math.Abs(ActualHeight - Placement.Height) > 1 ||
            Viewport.ExtentHeight > Viewport.ViewportHeight + 1)
            throw new InvalidOperationException(
                $"Clipped panel {ActualWidth}x{ActualHeight}, content {Viewport.ExtentHeight}/{Viewport.ViewportHeight}.");

#if WPF
        if (Dismiss.BorderThickness != default || Quit.BorderThickness != default)
            throw new InvalidOperationException("Transparent flyout buttons should have no border.");

        foreach (var slider in new[] { Laptop, Portable })
        {
            var track = slider.Template.FindName("PART_Track", slider) as System.Windows.Controls.Primitives.Track;
            if (track is null || track.DecreaseRepeatButton.ActualWidth <= 0 ||
                track.IncreaseRepeatButton.ActualWidth <= 0 ||
                track.DecreaseRepeatButton.Background is not System.Windows.Media.SolidColorBrush fill ||
                fill.Color != System.Windows.Media.Color.FromRgb(7, 95, 198) ||
                track.IncreaseRepeatButton.Background == track.DecreaseRepeatButton.Background)
                throw new InvalidOperationException(
                    $"Expected a split WPF slider with the Mica accent. Widths: " +
                    $"{track?.DecreaseRepeatButton.ActualWidth}, {track?.IncreaseRepeatButton.ActualWidth}.");
            double filled = track.DecreaseRepeatButton.ActualWidth;
            double available = track.ActualWidth - track.Thumb.ActualWidth;
            if (Math.Abs(filled - available * slider.Value / 100) > 1)
                throw new InvalidOperationException($"Track fill {filled} does not match {slider.Value}%.");
        }
#endif

        var toggle = new TrayToggle();
        if (toggle.Click(false, 0) != TrayAction.Show ||
            toggle.Click(true, 10) != TrayAction.Hide ||
            toggle.Click(false, 11) != TrayAction.Ignore ||
            toggle.Click(false, 260) != TrayAction.Show)
            throw new InvalidOperationException("Tray click must toggle the visible flyout.");
        toggle.Deactivated(500);
        if (toggle.Click(false, 500) != TrayAction.Ignore ||
            toggle.Click(false, 749) != TrayAction.Ignore ||
            toggle.Click(false, 750) != TrayAction.Show)
            throw new InvalidOperationException("Unexpected handling of deactivation before icon selection.");

        var fallback = Placement.Near(new Point(500, 800), new Rectangle(0, 0, 1000, 800), 0);
        if (Placement.WindowScale(0) != 1.0 || fallback.Size != new Size(Placement.Width, Placement.Height))
            throw new InvalidOperationException("Zero DPI should map to a 96 DPI window.");

        var desktop = new Rectangle(-2560, 0, 2560, 1490);
        var framed = Placement.Near(new Point(-1, 1500), desktop, 192, new SizeF(14, 7));
        if (!desktop.Contains(framed) || framed.Size != new Size(764, 738))
            throw new InvalidOperationException($"Frame should scale with the content: {framed}.");

        foreach (var dpi in new uint[] { 192, 216, 240 })
        foreach (var screen in new[] { new Rectangle(-2560, 0, 2560, 1490),
                                       new Rectangle(0, -320, 2560, 1480),
                                       new Rectangle(0, 0, 840, 720) })
        foreach (var anchor in new[] { new Point(screen.Left, screen.Top - 10),
                                       new Point(screen.Right - 1, screen.Bottom + 10) })
        {
            var bounds = Placement.Near(anchor, screen, dpi);
            if (!screen.Contains(bounds) || bounds.Width <= 0 || bounds.Height <= 0 ||
                (screen.Width > 1000 && bounds.Width != Placement.Width * dpi / 96))
                throw new InvalidOperationException($"Incorrect placement: {bounds} for {screen} at {dpi} dpi.");
        }
    }
}

internal static class Probe
{
    public static string? Output()
    {
        string[] args = Environment.GetCommandLineArgs()[1..];
        return args switch
        {
            [] => null,
            ["--verify", var directory] when Directory.Exists(directory) => Path.GetFullPath(directory),
            _ => throw new ArgumentException("Expected --verify <existing output directory> or no arguments.")
        };
    }

    public static async Task<int> Run(string output, Func<Task> test)
    {
        using var file = new StreamWriter(File.Open(Path.Combine(output, "result.txt"), FileMode.CreateNew));
        try
        {
            await test();
            file.WriteLine("PASS | 11 native control states | window settings | 7 tray decisions | 19 placements | DPI fallback | no tray or monitor writes");
            return 0;
        }
        catch (Exception error)
        {
            file.WriteLine(error);
            return 1;
        }
    }
}
