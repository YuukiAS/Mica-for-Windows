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
            throw new InvalidOperationException("Dismiss button did not request a hidden window.");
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
            file.WriteLine("PASS | 11 native control states | 18 placement cases | no tray or monitor writes");
            return 0;
        }
        catch (Exception error)
        {
            file.WriteLine(error);
            return 1;
        }
    }
}
