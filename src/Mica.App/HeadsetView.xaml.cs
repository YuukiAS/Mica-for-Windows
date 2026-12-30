using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Mica.Audio;

namespace Mica.Brightness;

public partial class HeadsetView : UserControl
{
    private record Row(string Label, string? Detail, string Value, string? Icon = null, bool Last = false)
    {
        public double Height => Detail == null ? 56.5 : 69;
        public double IconWidth => Icon == null ? 0 : 33;
        public Visibility DetailVisible => Detail == null ? Visibility.Collapsed : Visibility.Visible;
        public Thickness Divider => new(0, 0, 0, Last ? 0 : 1);
    }

    private const string MultipointWarning = "双设备满载时可能断开其他已连接设备。";
    private const string Bluetooth = "M5.5,5.5 L15,15 10.5,19.5 10.5,1.5 15,6 5.5,15.5";
    private const string Check = "M3,10 L8,15 18,5";
    private const string Volume = "M2,7 H6 L10,3 V17 L6,13 H2 Z M14,7 Q19,10 14,13 M16,3 Q24,10 16,17";
    private const string Clock = "M2,10.5 A8.5,8.5 0 1 1 19,10.5 A8.5,8.5 0 1 1 2,10.5 M10.5,5 V10.5 H15";
    private static readonly Geometry Phones = Geometry.Parse(
        "M4,23 V16 A12,12 0 0 1 28,16 V23 M4,19 H8 Q11,19 11,22 V25 Q11,28 8,28 H7 Q4,28 4,25 Z " +
        "M28,19 H24 Q21,19 21,22 V25 Q21,28 24,28 H25 Q28,28 28,25 Z");
    private static readonly Geometry Blocked = Geometry.Parse(
        "M3,3 L29,29 M16,10 V3 L23,10 20,13 M9,23 L16,16 V29 L23,23");
    private readonly Reconnect controller;
    private readonly Preference preference;
    private Guid? selection;
    private bool checking, attempted, saveFailed, showSelection;
    private Headset? Device => selection is Guid id ? controller.Last.Find(id) : null;
    private bool Auto => selection != null && controller.Automatic == selection;
    private bool Paused => !showSelection && selection is Guid id && controller.Paused(id);
    private bool Connected => Device?.AudioReady == true;

    internal HeadsetView(Reconnect controller, Preference preference, Action close)
    {
        InitializeComponent();
        this.controller = controller;
        this.preference = preference;
        Back.Click += (_, _) =>
        {
            controller.CancelOnce();
            if (checking) Return();
            else if (Paused && Auto) { showSelection = true; Render(); }
            else close();
        };
        // Explicit gesture on the existing one-shot button only. A plain
        // click, a retry check and resuming auto reconnect grant no permission.
        Primary.InputBindings.Add(new KeyBinding(ColdOnce, Key.Enter, ModifierKeys.Control | ModifierKeys.Shift));
        Primary.CommandBindings.Add(new CommandBinding(ColdOnce,
            async (_, _) => await ConnectAsync(coldOnce: true),
            (_, e) => e.CanExecute = CanColdConnect));
        controller.Changed += Render;
    }

    internal static readonly RoutedCommand ColdOnce = new(nameof(ColdOnce), typeof(HeadsetView));
    private bool CanColdConnect => !controller.Busy && !checking && !Paused && !showSelection
        && Device is { AudioReady: false, Capacity: Capacity.Unknown } && controller.Last.BluetoothOn;

    internal async Task OpenAsync()
    {
        checking = attempted = saveFailed = showSelection = false;
        selection = controller.Automatic;
        await controller.RefreshAsync();
        Render();
    }

    private void Return()
    {
        checking = attempted = showSelection = false;
        Render();
    }

    private void Choose(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = Choice };
        foreach (var item in controller.Last.Devices.Where(d => controller.Last.Find(d.Id) != null))
        {
            var option = new MenuItem { Header = item.Name, IsChecked = item.Id == selection };
            option.Click += (_, _) => { selection = item.Id; Return(); };
            menu.Items.Add(option);
        }
        Choice.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private async void ChangeAutomatic(object sender, RoutedEventArgs e)
    {
        Guid? next = Auto ? null : selection;
        saveFailed = !preference.Save(next);
        showSelection = false;
        if (!saveFailed || next == null) controller.SetAutomatic(next);
        Render();
        if (!saveFailed) await controller.TickAsync();
    }

    private async void Alternate(object sender, RoutedEventArgs e)
    {
        if (checking) Return();
        else if (Connected) await controller.DisconnectAsync(selection!.Value);
        else if (Paused)
        {
            checking = true;
            await controller.RefreshAsync();
        }
        else Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private async void Proceed(object sender, RoutedEventArgs e)
    {
        if (checking)
        {
            await controller.RefreshAsync();
            if (Device?.Capacity == Capacity.Available || Connected) Return();
            return;
        }
        if (Connected)
        {
            // The user selects the output in Windows. Never write an undocumented audio policy.
            try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { Note.Text = "请在 Windows 声音设置中切换输出"; }
            return;
        }
        await ConnectAsync(coldOnce: false);
    }

    private async Task ConnectAsync(bool coldOnce)
    {
        if (selection is not Guid id || (coldOnce && !CanColdConnect)) return;
        attempted = true;
        if (coldOnce) await controller.ColdOnceAsync(id);
        else if (Paused) await controller.ResumeAsync(id);
        else await controller.OnceAsync(id);
        if (controller.Result == AttachResult.Cancelled) return;
        checking = Device is { AudioReady: false, Capacity: not Capacity.Available };
        Render();
    }

    private void Render()
    {
        if (!controller.Busy && selection == null && controller.Last.Devices is [var single] && single.Paired)
            selection = single.Id;
        var device = Device;
        bool busy = controller.Busy;
        if (Connected) checking = attempted = showSelection = false;
        bool connected = Connected, paused = Paused && !connected;
        bool deliberate = paused && selection is Guid id && controller.Manual(id);
        bool full = device?.Capacity == Capacity.Full;
        string name = device?.Name ?? "选择已配对耳机";
        string enabled = Auto ? "已开启" : "关闭";
        string output = device?.Output switch
        {
            Output.Headset => "耳机", Output.Speakers => "扬声器", Output.Other => "其他设备", _ => "未知"
        };

        Heading.Text = checking ? "双设备占用" : connected ? "连接与输出" : paused ? "已暂停回连" : "耳机回连";
        Glyph.Data = checking ? Blocked : Phones;
        Glyph.Stroke = new SolidColorBrush(checking ? Color.FromRgb(150, 62, 8) : Color.FromRgb(7, 95, 198));
        Title.Text = checking ? (full ? "连接位置已满" : "占用情况未知") : name;
        Title.Foreground = checking ? Glyph.Stroke : Foreground;
        Subtitle.Text = checking ? name : connected ? "已连接" : paused ? (deliberate ? "已手动断开" : "连接已断开") :
            device == null ? "仅使用已有配对" : "已配对";
        AutomationProperties.SetName(Choice, Title.Text);
        if (Choice.ContextMenu is { IsOpen: false }) Choice.ContextMenu = null;
        Choice.IsHitTestVisible = Choice.Focusable = !checking && (controller.Last.Devices.Count > 1 ||
            device == null && controller.Last.Devices.Count > 0);
        More.Visibility = Choice.Focusable ? Visibility.Visible : Visibility.Collapsed;

        Row[] rows = checking ? [
            new("连接位置一", "手机", device?.PhoneKnown == true ? "已连接" : "未核实"),
            new("连接位置二", "设备信息不可读", full ? "已占用" : "未知"),
            new("本机策略", deliberate ? "仍在手动暂停期" : paused ? "已暂停回连" : "只对所选设备生效", "暂不连接", Last:true)
        ] : connected ? [
            new("连接请求", "已检查音频设备", "成功", Check),
            new("当前输出", device?.Output == Output.Headset ? name : output, output, Volume),
            new("自动回连", "手动断开后暂停", enabled, Last:true)
        ] : paused ? [
            new("本次暂停", "避免抢占其他电脑", "已生效", Clock),
            new("电脑输出", null, output),
            new("原有配对", null, device == null ? "未核实" : "保留", Last:true)
        ] : [
            new("Windows 蓝牙", "仅使用已有配对", controller.ReadFailed ? "未知" : controller.Last.BluetoothOn ? "已开启" : "关闭", Bluetooth),
            new("自动回连", "只对所选设备生效", enabled),
            new("锁屏或闲置时", null, "暂停尝试", Last:true)
        ];
        Rows.ItemsSource = rows;
        Toggle.Visibility = connected || (!checking && !paused && Auto) ? Visibility.Visible : Visibility.Collapsed;
        ToggleLabel.Text = Auto ? "关闭自动回连" : "启用自动回连";
        AutomationProperties.SetName(Toggle, ToggleLabel.Text);
        Note.Text = saveFailed ? "未能保存自动回连设置" :
            controller.ReadFailed ? "无法读取耳机，请重新打开面板。" :
            checking ? MultipointWarning + "请先腾出一个位置，再检查。" :
            connected ? "" : paused ? "暂停期间不自动尝试。可以主动恢复，系统配对保持不变。" :
            attempted && !busy ? "未连接，请在 Windows 蓝牙设置中检查连接。" :
            MultipointWarning;
        Primary.Content = checking ? "重新检查" : connected ? "切回扬声器" : paused ? "恢复回连" : "仅连接本次";
        Secondary.Content = checking ? "返回" : connected ? "手动断开" : paused ? "检查占用" : "取消";
        Primary.ToolTip = connected ? "在 Windows 声音设置中选择扬声器" : null;
        Primary.IsEnabled = !busy && !showSelection && (checking || device != null && controller.Last.BluetoothOn);
        Secondary.IsEnabled = !busy || !connected && !paused;
        Toggle.IsEnabled = Auto || !busy;
        Choice.IsEnabled = !busy;
    }
}
