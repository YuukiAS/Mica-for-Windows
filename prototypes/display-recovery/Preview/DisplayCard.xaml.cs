using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Mica.Displays;

public partial class DisplayCard : UserControl
{
    public DisplayCard() => InitializeComponent();

    internal void Show(string key, Display? screen, ColorSession session)
    {
        bool left = key == Library.Portable;
        string name = left ? "左侧便携屏" : "右侧笔记本";
        NameLabel.Text = name;
        AutomationProperties.SetName(ResetTone, name + "模拟调色丢失");
        Connection.Text = screen == null ? "已拔出" :
            $"显示器 {screen.Number}  ·  {(left ? "HDMI" : "内置屏")}  ·  {(screen.Hdr ? "HDR" : "SDR")}";
        State.Text = session.Pending(key) ? "待还原" :
            screen == null ? "离线" :
            !screen.CanAdjust ? "暂停调色" :
            session.Mode != Mode.Applied ? "当前颜色" :
            screen.Color == Library.Targets[key] ? "符合方案" : "已偏离";
        Backlight.Text = screen is null ? "—" : $"{screen.Backlight}%";
        Scale.Text = screen is null ? "—" : $"{screen.Scale}%";
        Tone? color = screen is { Hdr: false, Readable: true } ? screen.Color : null;
        Red.Text = Pair(color?.Red);
        Green.Text = Pair(color?.Green);
        Blue.Text = Pair(color?.Blue);
        Gamma.Text = color?.Gamma.ToString("F2", CultureInfo.InvariantCulture) ?? "—";
        ResetTone.IsEnabled = screen?.CanAdjust == true;
        Change.Content = left ? (screen == null ? "接回便携屏" : "拔出便携屏")
                              : (screen?.Scale == 250 ? "缩放至 225%" : "缩放至 250%");
    }

    private static string Pair(Channel? c) => c is null ? "—" : $"{c.Brightness} / {c.Contrast}";
}
