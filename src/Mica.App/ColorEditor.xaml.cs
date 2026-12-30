using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Mica.Displays;
using Shape = System.Windows.Shapes.Path;

namespace Mica.Brightness;

public partial class ColorEditor : UserControl
{
    private enum Page { Basic, Advanced, Save, Failure, Check }
    private readonly ColorSession session;
    private readonly PresetStore store;
    private readonly Action<string?> close;
    private Display[] screens = [];
    private Display selected = null!;
    private Tone draft = new();
    private Page page, previous;
    private bool contrast, loading, previewing, dismissed, editingPlan;
    private readonly Dictionary<string, Tone> plan = [];
    private readonly HashSet<string> failed = [], applied = [];
    private readonly Dictionary<string, Tone?> before = [];
    private ColorPreset[] saved = [];
    private string presetName = "";
    private IReadOnlyList<Recheck> checks = [];
    private Slider[] Channels => [Red, Green, Blue];
    internal bool Busy { get; private set; }
    internal bool NeedsCheck => session.HasWork && !previewing;
    internal bool HasReset => checks.Any(c => c.Changed && !c.Restored);

    internal ColorEditor(ColorSession session, PresetStore store, Action<string?> close)
    {
        this.session = session;
        this.store = store;
        this.close = close;
        InitializeComponent();
        Warmth.ValueChanged += (_, _) => Kelvin.Text = $"{Warmth.Value} K";
        Dim.ValueChanged += (_, _) => { if (Dim.Visibility == Visibility.Visible) Light.Text = $"{Dim.Value}%"; };
        AdvancedLink.Click += (_, _) => { ReadDraft(); Show(Page.Advanced); };
        Plans.Click += (_, _) => OpenSave(false);
        PlanLink.Click += (_, _) => OpenSave(false);
        LockLink.Click += (_, _) => { ReadDraft(); Show(Page.Check); };
        LockToggle.Click += (_, _) =>
        {
            session.Locked = !session.Locked;
            ShowCheck();
        };
        ChannelMode.Click += (_, _) =>
        {
            ReadDraft();
            contrast = !contrast;
            SetSliders();
        };
        foreach (var slider in new[] { Temperature, Red, Green, Blue, Gamma })
        {
            slider.ValueChanged += (_, _) => UpdateValues();
            slider.GotKeyboardFocus += (_, _) => Highlight(slider);
        }
        Preview.Click += async (_, _) =>
        {
            ReadDraft();
            await Run(() =>
            {
                if (previewing) return EndPreview();
                return previewing = session.Apply(selected.Id, draft);
            }, ok =>
            {
                if (ok) UpdateState();
                else Problem("预览未完成");
            });
        };
        State.Click += async (_, _) => await Run(() => session.Off(selected.Id), ok =>
        {
            if (ok) { previewing = false; checks = []; close("已恢复原始调色"); }
            else Problem("原始调色待恢复");
        });
        Names.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (Names.IsKeyboardFocusWithin && Names.HasItems && !Names.IsDropDownOpen)
                Names.IsDropDownOpen = true;
        };
        Names.SelectionChanged += (_, _) =>
        {
            if (loading || Names.SelectedIndex < 0) return;
            LoadPlan(Names.SelectedIndex);
        };
        Cancel.Click += CancelClicked;
        Confirm.Click += ConfirmClicked;
    }

    internal void Open(Display[] devices, Display? screen, bool dim, bool check = false)
    {
        screens = devices.OrderBy(d => d.Left).ThenBy(d => d.Internal).ToArray();
        selected = screen ?? screens[0];
        dismissed = contrast = editingPlan = false;
        draft = session.Current(selected.Id) ?? new();
        if (dim && draft.Dim == 100) draft = draft with { Dim = 90 };
        Show(Page.Basic);
        if (check) Show(Page.Check);
        else if (screen == null) OpenSave(true);
    }

    private string Side(Display device) => screens.Length == 2 && screens[0].Left != screens[1].Left
        ? device.Id == screens[0].Id ? "左" : "右" : "";

    private string Label(Display d) => screens.Length > 2 ? d.Name :
        Side(d) + (Side(d) != "" ? "侧" : "") + (d.Primary && screens.Length > 1 ? "主屏" : d.Internal ? "内屏" : "外屏");

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void Show(Page next)
    {
        page = next;
        Basic.Visibility = Visible(page == Page.Basic);
        Advanced.Visibility = Visible(page == Page.Advanced);
        Summary.Visibility = Visible(page is Page.Failure or Page.Save or Page.Check);
        Naming.Visibility = Visible(page == Page.Save);
        Banner.Visibility = Visible(page != Page.Save);
        Detail.Visibility = Separator.Visibility = Visible(page != Page.Failure);
        LockToggle.IsHitTestVisible = LockToggle.Focusable = page == Page.Check;
        State.Visibility = Visibility.Collapsed;
        Confirm.IsEnabled = true;
        Cancel.Width = page == Page.Advanced ? 149 : double.NaN;
        Confirm.Width = page == Page.Advanced ? 171 : double.NaN;
        Cancel.Content = "取消";
        Confirm.Content = "应用到" + (screens.Length == 2 ? Label(selected) : "此屏");
        switch (next)
        {
            case Page.Basic:
                Heading.Text = "单屏调节";
                BasicDevice.Content = DeviceRow(selected, false);
                LightLabel.Text = selected.CanAdjust ? "硬件亮度" : "软件调暗";
                Light.Text = selected.CanAdjust ? $"{selected.Percent}%" : $"{draft.Dim}%";
                Method.Text = selected.CanAdjust ? selected.Internal ? "WMI" : "DDC/CI" : "";
                Dim.Visibility = Visible(!selected.CanAdjust);
                Dim.Value = draft.Dim;
                Warmth.Value = draft.Kelvin;
                Plans.Content = screens.Length == 2 ? "双屏方案" : "调色方案";
                LockLink.Content = session.Locked ? "调色锁定已开启" : "开启调色锁定";
                UpdateState();
                break;
            case Page.Advanced:
                Heading.Text = "高级调色";
                AdvancedDevice.Content = DeviceRow(selected, false);
                Backlight.Text = selected.CanAdjust ? $"背光 {selected.Percent}%" : "背光不可调";
                SetSliders();
                UpdateState();
                Green.Focus();
                break;
            case Page.Save:
                Heading.Text = screens.Length == 2 ? "保存双屏方案" : "保存调色方案";
                Cancel.Content = "返回编辑";
                Confirm.Content = "保存并应用";
                break;
            case Page.Failure: ShowFailure(); break;
            case Page.Check: ShowCheck(); break;
        }
    }

    private void UpdateState()
    {
        bool active = session.Current(selected.Id) != null || session.Waiting(selected.Id);
        State.Visibility = Visible(page == Page.Advanced || active);
        State.Content = active ? "关闭调色" : "未应用";
        State.IsEnabled = active;
        Preview.Content = previewing ? "结束预览" : "预览";
    }

    private void SetSliders()
    {
        ChannelMode.Content = contrast ? "对比度" : "RGB";
        AutomationProperties.SetName(ChannelMode, contrast ? "对比度，切换到亮度" : "RGB 亮度，切换到对比度");
        Temperature.Value = draft.Kelvin;
        Gamma.Value = draft.Gamma * 100;
        Channel[] rgb = [draft.Red, draft.Green, draft.Blue];
        for (int i = 0; i < 3; i++)
            Channels[i].Value = contrast ? rgb[i].Contrast : rgb[i].Brightness;
        UpdateValues();
    }

    private void UpdateValues()
    {
        TemperatureValue.Text = $"{Temperature.Value} K";
        RedValue.Text = Red.Value.ToString();
        GreenValue.Text = Green.Value.ToString();
        BlueValue.Text = Blue.Value.ToString();
        GammaValue.Text = (Gamma.Value / 100).ToString("F2");
    }

    private void Highlight(Slider current)
    {
        foreach (var slider in new[] { Temperature, Red, Green, Blue, Gamma })
        {
            var brush = slider == current ? slider.Foreground : Foreground;
            ((TextBlock)FindName(slider.Name + "Label")).Foreground = brush;
            ((TextBlock)FindName(slider.Name + "Value")).Foreground = brush;
            ((Border)FindName(slider.Name + "Mark")).BorderThickness = new Thickness(0, 0, 0, slider == current ? 1 : 0);
        }
    }

    private void ReadDraft()
    {
        Channel Change(Channel c, Slider slider) => contrast
            ? c with { Contrast = (int)slider.Value } : c with { Brightness = (int)slider.Value };
        if (page == Page.Basic) draft = draft with { Kelvin = (int)Warmth.Value, Dim = (int)Dim.Value };
        if (page == Page.Advanced) draft = draft with
        {
            Kelvin = (int)Temperature.Value, Gamma = Gamma.Value / 100,
            Red = Change(draft.Red, Red), Green = Change(draft.Green, Green), Blue = Change(draft.Blue, Blue)
        };
    }

    private void OpenSave(bool presets)
    {
        ReadDraft();
        previous = page;
        Show(Page.Save);
        try { saved = store.Load(); }
        catch (Exception ex) when (StorageError(ex))
        {
            Note.Text = "方案无法读取，请检查保存位置。";
            Items.Children.Clear();
            Detail.Visibility = Separator.Visibility = Visibility.Collapsed;
            Confirm.IsEnabled = false;
            Names.ItemsSource = null;
            return;
        }
        if (!presets && editingPlan)
        {
            plan[selected.Id] = draft;
            RenderPlan(-1);
            return;
        }
        loading = true;
        Names.ItemsSource = saved.Select(p => p.Name).Append(ColorPreset.LibraryName).Distinct().ToArray();
        Names.SelectedIndex = presets ? 0 : -1;
        Names.Text = presets ? saved.FirstOrDefault()?.Name ?? ColorPreset.LibraryName : "我的方案";
        loading = false;
        LoadPlan(presets ? 0 : -1);
    }

    private static bool StorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;

    private void LoadPlan(int index)
    {
        plan.Clear();
        if (index >= 0 && index < saved.Length)
        {
            foreach (var pair in saved[index].Devices) plan.Add(pair.Key, pair.Value);
        }
        else
        {
            foreach (var d in screens)
                plan[d.Id] = index >= 0 ? ColorPreset.Library(d.Internal) :
                    d.Id == selected.Id ? draft : session.Current(d.Id) ?? new();
        }
        RenderPlan(index);
    }

    private void RenderPlan(int index)
    {
        Items.Children.Clear();
        foreach (var d in screens.Where(d => plan.ContainsKey(d.Id)))
        {
            var button = AddRow(d, $"{plan[d.Id].Kelvin} K");
            if (index < 0 ? selected.Id == d.Id : d.Primary)
            {
                button.Background = new SolidColorBrush(Color.FromRgb(237, 243, 250));
                button.BorderBrush = new SolidColorBrush(Color.FromRgb(218, 221, 224));
                button.BorderThickness = new Thickness(1);
                button.Width = 81;
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
            }
            button.Click += (_, _) =>
            {
                if (previewing && d.Id != selected.Id) { Note.Text = "请先返回编辑并结束预览。"; return; }
                editingPlan = true;
                selected = d;
                draft = plan[d.Id];
                Show(Page.Basic);
            };
        }
        DetailLabel.Text = "保存内容";
        DetailText.Text = "色温、RGB 与 Gamma";
        LockToggle.Content = plan.Count == 2 ? "两块屏" : $"{plan.Count} 块屏";
        Confirm.IsEnabled = plan.Count == Items.Children.OfType<Grid>().Count();
        Note.Text = Confirm.IsEnabled ? "只保存软件调色。应用方案不会改动背光。" : "方案中的屏幕未连接，请接入原屏幕后重试。";
    }

    private FrameworkElement DeviceRow(Display d, bool compact)
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(new Shape
        {
            Data = Geometry.Parse(d.Internal ? "M3,15 V4 H19 V15 Z M3,15 L1,18 H21 L19,15" :
                "M2,1 H20 Q22,1 22,3 V14 Q22,16 20,16 H2 Q0,16 0,14 V3 Q0,1 2,1 M11,16 V21 M6,21 H16"),
            Width = compact ? 18 : 22, Height = compact ? 17 : 21, Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Stroke = compact ? (Brush)new BrushConverter().ConvertFromString("#526175")! : Foreground,
            StrokeThickness = compact ? 1.4 : 1.8, Margin = new(2, 0, 0, 0)
        });
        grid.Children.Add(Lines(Label(d), d.Name, compact ? 33 : 38));
        return grid;
    }

    private StackPanel Lines(string name, string detail, int inset = 0)
    {
        var lines = new StackPanel { Margin = new(inset, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock { Text = name, FontSize = 15, ToolTip = name });
        lines.Children.Add(new TextBlock { Text = detail, Style = (Style)FindResource("Muted"), Margin = new(0, 3, 0, 0), ToolTip = detail });
        return lines;
    }

    private Button AddRow(Display d, string value, string? detail = null)
    {
        if (Items.Children.Count > 0) Items.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(218, 221, 224)) });
        var row = new Grid { Height = 68.5 };
        var device = detail == null ? DeviceRow(d, true) : Lines(Label(d), detail);
        device.Margin = new(0, 0, 115, 0);
        row.Children.Add(device);
        var button = new Button
        {
            Content = value, Foreground = Foreground, HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new(4, 0, 4, 0), IsHitTestVisible = page == Page.Save, Focusable = page == Page.Save
        };
        AutomationProperties.SetName(button, d.Name + " " + value);
        row.Children.Add(button);
        Items.Children.Add(row);
        return button;
    }

    private void ShowCheck()
    {
        Heading.Text = "缩放与调色";
        Icon.Data = Geometry.Parse("M4,4 H26 Q28,4 28,6 V21 Q28,23 26,23 H4 Q2,23 2,21 V6 Q2,4 4,4 M15,23 V28 M9,28 H21 M10,13 L13,16 L20,10");
        Icon.Stroke = new SolidColorBrush(Color.FromRgb(7, 95, 198));
        Headline.Foreground = Foreground;
        var reset = checks.FirstOrDefault(c => c.Changed);
        var affected = screens.FirstOrDefault(d => d.Id == reset?.Id);
        string which = affected == null ? "" : Side(affected);
        if (reset != null && which == "") which = "该";
        Headline.Text = reset == null ? "调色锁定" : which + (reset.Restored ? "屏调色已恢复" : "屏调色已重置");
        Subhead.Text = reset is { PreviousScale: > 0, Current.Scale: > 0 } && reset.PreviousScale != reset.Current.Scale
            ? $"缩放从 {reset.PreviousScale}% 改为 {reset.Current.Scale}%" : "显示变化后复验调色";
        Items.Children.Clear();
        foreach (var d in screens)
        {
            var check = checks.FirstOrDefault(c => c.Id == d.Id);
            var info = check?.Current;
            string desc = info is { Scale: > 0 } ? $"{info.Width} × {info.Height}，{info.Scale}%" : d.Name;
            AddRow(d, check switch
            {
                null => session.Current(d.Id) == null ? "未应用" : "待复验",
                { Current: null } => "无法读取",
                { Restored: true } => "已恢复",
                { Changed: true } => "待恢复",
                _ => "保持不变"
            }, desc);
        }
        DetailLabel.Text = "调色锁定";
        DetailText.Text = presetName.Length == 0 ? "当前调色" : presetName;
        LockToggle.Content = session.Locked ? "开启" : "关闭";
        string scope = screens.Length == 2 ? "两屏" : "";
        Note.Text = HasReset ? $"只恢复{which}屏 RGB 和 Gamma。{scope}硬件亮度、缩放均保留。" :
            "开启后，显示变化时自动恢复已应用的调色。硬件亮度、缩放均保留。";
        Cancel.Content = "返回";
        Confirm.Content = HasReset ? $"恢复{which}屏调色" : session.Locked ? "关闭调色锁定" : "开启调色锁定";
    }

    private void ShowFailure()
    {
        Heading.Text = "方案未全部应用";
        Icon.Data = Geometry.Parse("M2,24 L13,4 Q15,1 17,4 L28,24 Q29,27 26,27 H4 Q1,27 2,24 M15,10 V17 M15,20 V22");
        Headline.Foreground = Icon.Stroke = new SolidColorBrush(Color.FromRgb(172, 64, 0));
        var missing = screens.First(d => failed.Contains(d.Id));
        Headline.Text = failed.Count == 1 ? Label(missing) + "写入失败" : "多块屏幕写入失败";
        Subhead.Text = presetName;
        Items.Children.Clear();
        foreach (var d in screens.Where(d => plan.ContainsKey(d.Id)))
            AddRow(d, applied.Contains(d.Id) ? $"已应用 {plan[d.Id].Kelvin} K" :
                session.Waiting(d.Id) ? "原值待恢复" : "保留原值");
        var done = screens.FirstOrDefault(d => applied.Contains(d.Id));
        string unchanged = screens.Length == 2 ? "两屏背光不变。" : "硬件亮度不变。";
        Note.Text = done == null ? "硬件亮度未改变。" :
            applied.Count == 1 ? $"回退会将{Label(done)}恢复为{Prior(done.Id)}。{unchanged}" : "回退会恢复已应用屏幕的原值，硬件亮度不变。";
        Cancel.Content = failed.Count == 1 && Side(missing) != "" ? $"重试{Side(missing)}屏" : "重试";
        Confirm.Content = done == null ? "返回" : applied.Count == 1 && Side(done) != "" ? $"回退{Side(done)}屏" : "回退";
    }

    private string Prior(string id) => before[id] is { } tone ? $" {tone.Kelvin} K" : "原始调色";

    private void Problem(string text)
    {
        if (page is Page.Save or Page.Check or Page.Failure) Note.Text = text;
        else
        {
            State.Visibility = Visibility.Visible;
            State.IsEnabled = session.HasWork;
            State.Content = text;
        }
    }

    private async void ConfirmClicked(object sender, RoutedEventArgs args)
    {
        switch (page)
        {
            case Page.Basic:
            case Page.Advanced:
                ReadDraft();
                await Run(() => EndPreview() && session.Apply(selected.Id, draft), ok =>
                {
                    if (ok) { checks = []; presetName = ""; close("已应用调色，背光未改变"); }
                    else Problem(session.Waiting(selected.Id) ? "原值待恢复" : "调色未应用");
                });
                break;
            case Page.Save:
                string name = Names.Text.Trim();
                if (name.Length is 0 or > 48) { Note.Text = "请填写 1 到 48 个字的方案名称。"; return; }
                try { store.Save(new(name, plan)); }
                catch (Exception ex) when (StorageError(ex)) { Problem("方案未保存，请检查保存位置。"); return; }
                presetName = name;
                applied.Clear();
                failed.Clear();
                before.Clear();
                await ApplyPlan();
                break;
            case Page.Failure:
                var ids = applied.ToArray();
                await Run(() =>
                {
                    foreach (var id in ids)
                        if (session.Revert(id)) applied.Remove(id);
                    return applied.Count == 0;
                }, ok =>
                {
                    if (!ok) { Problem("回退未完成，请连接原屏幕后重试。"); return; }
                    string side = ids.Length == 1 ? Side(screens.Single(d => d.Id == ids[0])) : "";
                    close(ids.Length == 0 ? null : ids.Length == 1 ? $"已回退{side}屏调色至{Prior(ids[0])}，背光未改变" : "已回退调色，背光未改变");
                });
                break;
            case Page.Check:
                if (HasReset)
                    await Run(() =>
                    {
                        checks = session.Observe(true);
                        return checks.Count > 0 && checks.All(c => c.Current != null && (!c.Changed || c.Restored));
                    }, ok =>
                    {
                        if (ok) close("调色已恢复，背光未改变");
                        else { ShowCheck(); Problem("恢复未完成，请检查屏幕连接。"); }
                    });
                else { session.Locked = !session.Locked; Show(Page.Basic); }
                break;
        }
    }

    private async Task ApplyPlan()
    {
        await Run(() =>
        {
            if (!EndPreview()) return false;
            foreach (var (id, tone) in plan)
            {
                if (applied.Contains(id)) continue;
                before.TryAdd(id, session.Current(id));
                if (session.Apply(id, tone)) { applied.Add(id); failed.Remove(id); }
                else failed.Add(id);
            }
            return failed.Count == 0;
        }, ok =>
        {
            checks = [];
            if (ok) close("已保存并应用方案，背光未改变");
            else if (failed.Count > 0) Show(Page.Failure);
            else Problem("预览原值待恢复");
        });
    }

    private async void CancelClicked(object sender, RoutedEventArgs args)
    {
        if (page == Page.Failure) await ApplyPlan();
        else if (page is Page.Save or Page.Check) GoBack(sender, args);
        else await Run(EndPreview, ok => close(ok ? null : "预览原值待恢复"));
    }

    private void GoBack(object sender, RoutedEventArgs args)
    {
        if (page == Page.Basic && editingPlan) { OpenSave(false); return; }
        if (page == Page.Basic) { CancelClicked(sender, args); return; }
        if (page == Page.Failure) { close("方案未全部应用"); return; }
        if (page == Page.Save) editingPlan = false;
        ReadDraft();
        Show(page == Page.Save ? previous : Page.Basic);
    }

    private bool EndPreview()
    {
        if (!previewing) return true;
        previewing = false;
        return session.Revert(selected.Id);
    }

    // Background calls never read WPF controls. Drain the same lock before exit.
    private readonly object gate = new();
    private bool stopped;
    private async Task Run(Func<bool> operation, Action<bool> complete)
    {
        if (Busy || stopped) return;
        Busy = true;
        IsEnabled = false;
        try
        {
            bool ok = await Task.Run(() => { lock (gate) return !stopped && operation(); });
            if (!dismissed && !stopped) complete(ok);
        }
        finally
        {
            Busy = false;
            IsEnabled = true;
            if (dismissed && !stopped) Dismiss();
        }
    }

    internal void Dismiss()
    {
        dismissed = true;
        if (Busy) return;
        lock (gate) EndPreview();
        close(null);
    }

    internal async Task CheckAsync()
    {
        if (Busy || stopped || !NeedsCheck) return;
        Busy = true;
        try
        {
            var result = await Task.Run(() => { lock (gate) return stopped ? [] : session.Observe(); });
            if (!stopped) checks = result;
        }
        finally { Busy = false; }
    }

    internal bool Stop()
    {
        lock (gate)
        {
            stopped = true;
            previewing = false;
            for (int i = 0; i < 3; i++)
                if (session.RestoreAll()) return true;
            stopped = false;
            return false;
        }
    }
}
