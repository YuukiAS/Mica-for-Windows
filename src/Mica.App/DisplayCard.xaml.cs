using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Mica.Displays;

namespace Mica.Brightness;

public partial class DisplayCard : UserControl
{
    private bool syncing;
    internal Display Device { get; private set; }

    internal DisplayCard(Display display, Action<string, int> change)
    {
        InitializeComponent();
        Device = display;
        if (!display.Internal)
            Symbol.Data = Geometry.Parse("M4,3.5 H22 Q24,3.5 24,5.5 V16 Q24,18 22,18 H4 Q2,18 2,16 V5.5 Q2,3.5 4,3.5 Z M13,18 V23 M8,23 H18");
        Kind.Text = display.Internal ? "内置屏" : "外接屏";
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
        bool unavailable = !display.Internal && display.Error is "DDC/CI 不可用" or "DDC/CI 亮度不可读";
        Details.Text = unavailable ? "不支持 DDC/CI，背光不可调" : display.Error;
        Details.ToolTip = display.Error;
        Details.Visibility = display.Error is null ? Visibility.Collapsed : Visibility.Visible;
        Dim.Visibility = unavailable ? Visibility.Visible : Visibility.Collapsed;
        AdjustmentRow.Visibility = unavailable ? Visibility.Collapsed : Visibility.Visible;
        Percent.Text = display.Percent is int value ? $"{value}%" : "—";
        AutomationProperties.SetHelpText(Level, display.Error ?? Kind.Text);
        Level.IsEnabled = display.CanAdjust;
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
