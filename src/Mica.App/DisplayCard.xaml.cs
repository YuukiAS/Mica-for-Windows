using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Mica.Displays;

namespace Mica.Brightness;

public partial class DisplayCard : UserControl
{
    private bool syncing;
    private readonly Brush accent;
    internal Display Device { get; private set; }

    internal DisplayCard(Display display, Action<string, int> change)
    {
        InitializeComponent();
        Device = display;
        accent = Level.Foreground;
        if (!display.Internal)
            Symbol.Data = Geometry.Parse("M 1,2 H 19 V 14 H 1 Z M 10,14 V 18 M 5,18 H 15");
        Model.Text = display.Name;
        AutomationProperties.SetName(Level, display.Name + "亮度");
        Render(display);
        Level.ValueChanged += (_, _) =>
        {
            if (!syncing && Device.CanAdjust)
                change(Device.Id, (int)Math.Round(Level.Value));
        };
        Level.LostMouseCapture += (_, _) => SyncThumb();
    }

    internal void Render(Display display)
    {
        Device = display;
        Details.Text = display.Error ?? (display.Internal ? "内置屏" : "外接屏");
        Percent.Text = display.Percent is int value ? $"{value}%" : "—";
        AutomationProperties.SetHelpText(Level, Details.Text);
        Level.IsEnabled = display.CanAdjust;
        Level.Foreground = display.CanAdjust ? accent : SystemColors.GrayTextBrush;
        if (!Level.IsMouseCaptureWithin || !display.CanAdjust)
            SyncThumb();
    }

    private void SyncThumb()
    {
        syncing = true;
        try { Level.Value = Device.Percent ?? 0; }
        finally { syncing = false; }
    }
}
