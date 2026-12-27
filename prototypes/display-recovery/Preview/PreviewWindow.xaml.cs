using System.Windows;
using static Mica.Displays.Library;

namespace Mica.Displays;

public partial class PreviewWindow : Window
{
    private readonly SampleDesktop desktop = new();
    private readonly ColorSession session;
    private Display? detached;
    private bool rendering;

    public PreviewWindow()
    {
        InitializeComponent();
        session = new ColorSession(desktop);
        Apply.Click += (_, _) =>
        {
            desktop.MismatchNextWriteTo = Fault.IsChecked == true ? Laptop : null;
            Fault.IsChecked = false;
            Render(session.Apply());
            desktop.MismatchNextWriteTo = null;
        };
        Restore.Click += (_, _) => Render(session.Restore());
        LockToggle.Checked += (_, _) => ChangeLock(true);
        LockToggle.Unchecked += (_, _) => ChangeLock(false);
        PortableCard.ResetTone.Click += (_, _) => ResetColor(Portable);
        LaptopCard.ResetTone.Click += (_, _) => ResetColor(Laptop);
        PortableCard.Change.Click += (_, _) => TogglePortable();
        LaptopCard.Change.Click += (_, _) =>
        {
            // The scale itself belongs to the simulated OS, not the recovery engine.
            Change(Laptop, d => d with
            {
                Scale = d.Scale == 225 ? 250 : 225,
                Color = d.CanAdjust ? Tone.Neutral : d.Color
            });
            Render(session.Observe());
        };
        Hdr.Checked += (_, _) => SetHdr(true);
        Hdr.Unchecked += (_, _) => SetHdr(false);
        Renumber.Click += (_, _) =>
        {
            Change(Portable, d => d with { Number = 3 - d.Number });
            Change(Laptop, d => d with { Number = 3 - d.Number });
            desktop.Screens.Reverse();
            Render(session.Observe());
        };
        Wake.Click += (_, _) =>
        {
            foreach (Display d in desktop.Snapshot().Where(d => d.CanAdjust))
                Change(d.Key, current => current with { Color = Tone.Neutral });
            Render(session.Observe());
        };
        Render(null);
    }

    private void ChangeLock(bool enabled)
    {
        if (!rendering)
            Render(session.SetLock(enabled));
    }

    private Display? Screen(string key) => desktop.Screens.SingleOrDefault(d => d.Key == key);

    private void Change(string key, Func<Display, Display> update)
    {
        int i = desktop.Screens.FindIndex(d => d.Key == key);
        desktop.Screens[i] = update(desktop.Screens[i]);
    }

    private void SetHdr(bool enabled)
    {
        Change(Laptop, d => d with { Hdr = enabled });
        Render(session.Observe());
    }

    private void ResetColor(string key)
    {
        Change(key, d => d with { Color = Tone.Neutral });
        Render(session.Observe());
    }

    private void TogglePortable()
    {
        if (detached is null)
        {
            detached = Screen(Portable)!;
            desktop.Screens.Remove(detached);
        }
        else
        {
            desktop.Screens.Add(detached with { Connection = detached.Connection + 1 });
            detached = null;
        }
        Render(session.Observe());
    }

    private void Render(Report? report)
    {
        rendering = true;
        try
        {
            Apply.IsEnabled = Fault.IsEnabled = session.Mode == Mode.Idle;
            LockToggle.IsEnabled = session.Mode == Mode.Applied;
            LockToggle.IsChecked = session.Locked;
            Restore.IsEnabled = session.Mode != Mode.Idle;
            Restore.Content = session.Mode == Mode.Restoring ? "重试还原" : "关闭调色并还原";
            Renumber.IsEnabled = detached is null;
            PortableCard.Show(Portable, Screen(Portable), session);
            LaptopCard.Show(Laptop, Screen(Laptop), session);
            WriteCount.Text = $"累计写入 {desktop.Writes} 次";
            (Summary.Text, Details.Text) = Describe(report);
        }
        finally { rendering = false; }
    }

    private (string Title, string Detail) Describe(Report? report)
    {
        if (report == null || report.Result == Result.Idle)
            return ("尚未应用方案", "应用时会分别保存两块屏幕的原色。关闭调色后可还原。");
        static string Names(IReadOnlyList<string> keys) =>
            string.Join("、", keys.Select(k => k == Portable ? "左屏" : "右屏"));
        string waiting = Names(report.Waiting);
        return report.Result switch
        {
            Result.NotApplied => ("未应用方案", $"{waiting}不满足条件。请确认两屏均已连接、处于 SDR 且能回读颜色。"),
            Result.Applied => ("两屏均符合方案", "已核对 RGB 和伽马。开启锁定后，调色丢失时才会自动恢复。"),
            Result.Unlocked => ("未开启调色锁定", "保留当前颜色，不会自动恢复。"),
            Result.Checked when waiting.Length > 0 && report.Changed.Count > 0 =>
                ($"已恢复{Names(report.Changed)}调色，{waiting}暂停",
                 "已回读确认恢复结果。暂停的屏幕恢复可用后再检查。"),
            Result.Checked when waiting.Length > 0 => ($"{waiting}暂停调色",
                "只对可识别且能回读颜色的 SDR 屏幕生效。屏幕恢复可用时再检查。"),
            Result.Checked when report.Changed.Count == 0 => ("两屏调色已锁定", "当前颜色符合方案，本次无需写入。"),
            Result.Checked => (report.Changed.Count == 2 ? "已恢复两屏调色" :
                report.Changed[0] == Portable ? "仅恢复了左屏调色" : "仅恢复了右屏调色",
                "已回读确认 RGB 和伽马，保留当前硬件亮度和缩放。"),
            Result.RestorePending => ($"{waiting}待还原", "已停止锁定。原设备接回或恢复 SDR 后，只继续还原尚未完成的屏幕。"),
            Result.Restored => ("已还原两屏原色", "已逐屏确认应用前的 RGB 和伽马，保留当前硬件亮度和缩放。"),
            Result.RolledBack => ("写入或回读异常，已回滚", "已停止锁定，受影响的屏幕已恢复应用前的颜色。"),
            _ => throw new ArgumentOutOfRangeException(nameof(report))
        };
    }
}
