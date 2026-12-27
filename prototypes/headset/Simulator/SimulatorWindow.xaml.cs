using System.Windows;

namespace Mica.Headset;

public partial class SimulatorWindow : Window
{
    private ReconnectPolicy policy = new(Timing.Sample);
    private readonly Dictionary<string, Link> links = new();
    private readonly Dictionary<string, int> capacityByDevice = new();
    private readonly Dictionary<string, long> requestCounts = new();
    private Attempt? lastRequest;
    private TimeSpan now;
    private bool resetting;

    private static readonly string?[] Targets = [null, "sample-daily", "sample-spare", "sample-unpaired"];
    private static readonly Slots[] Capacities = [Slots.Available, Slots.Full, Slots.Unknown, Slots.Available];
    private static readonly Session[] Sessions = [Session.Active, Session.SignedOut, Session.Locked,
        Session.Idle, Session.Asleep];

    public SimulatorWindow()
    {
        InitializeComponent();
        EnabledSwitch.Checked += (_, _) => Update();
        EnabledSwitch.Unchecked += (_, _) => Update();
        Target.SelectionChanged += (_, _) =>
        {
            if (resetting)
                return;
            int capacity = Targets[Target.SelectedIndex] is { } id ? capacityByDevice.GetValueOrDefault(id) : 0;
            // A changed selection will issue its own update. Don't dispatch it twice.
            if (Capacity.SelectedIndex != capacity)
                Capacity.SelectedIndex = capacity;
            else
                Update();
        };
        Capacity.SelectionChanged += (_, _) =>
        {
            if (!resetting && Targets[Target.SelectedIndex] is { } id)
                capacityByDevice[id] = Capacity.SelectedIndex;
            Update();
        };
        Computer.SelectionChanged += (_, _) => Update();
        Accept.Click += (_, _) => Update(new Reply(lastRequest!, true));
        Reject.Click += (_, _) => Update(new Reply(lastRequest!, false));
        Connect.Click += (_, _) => SetLink(Link.Connected);
        Audio.Click += (_, _) => SetLink(Link.AudioReady);
        Disconnect.Click += (_, _) => SetLink(Link.Disconnected, manual: true);
        LoseConnection.Click += (_, _) => SetLink(Link.Disconnected);
        TenSeconds.Click += (_, _) => Advance(TimeSpan.FromSeconds(10));
        ThirtySeconds.Click += (_, _) => Advance(TimeSpan.FromSeconds(30));
        FifteenMinutes.Click += (_, _) => Advance(TimeSpan.FromMinutes(15));
        Restart.Click += (_, _) => Reset();
        Update();
    }

    private void Advance(TimeSpan increment)
    {
        now += increment;
        Update();
    }

    private void SetLink(Link link, bool manual = false)
    {
        if (Targets[Target.SelectedIndex] is not { } id)
            return;
        links[id] = link;
        Update(manualDisconnectId: manual ? id : null);
    }

    private void Reset()
    {
        resetting = true;
        try
        {
            EnabledSwitch.IsChecked = false;
            Target.SelectedIndex = Capacity.SelectedIndex = Computer.SelectedIndex = 0;
            now = TimeSpan.Zero;
            links.Clear();
            capacityByDevice.Clear();
            requestCounts.Clear();
            lastRequest = null;
            policy = new(Timing.Sample);
        }
        finally { resetting = false; }
        Update();
    }

    private void Update(Reply? reply = null, string? manualDisconnectId = null)
    {
        if (resetting)
            return;
        string? id = Targets[Target.SelectedIndex];
        Device? device = id is null ? null : new(id, id != "sample-unpaired",
            Capacities[Capacity.SelectedIndex], links.GetValueOrDefault(id));
        var input = new Observation(EnabledSwitch.IsChecked == true, id, Sessions[Computer.SelectedIndex], device);
        Decision result = policy.Step(now, input, reply, manualDisconnectId);
        if (result.Send is { } send)
        {
            lastRequest = send;
            requestCounts[send.DeviceId] = requestCounts.GetValueOrDefault(send.DeviceId) + 1;
        }

        (StateLabel.Text, Explanation.Text) = Describe(result);
        long count = id is null ? 0 : requestCounts.GetValueOrDefault(id);
        RequestCount.Text = $"当前耳机 · {count} 次请求";
        Clock.Text = $"{(int)now.TotalHours:D2}:{now.Minutes:D2}:{now.Seconds:D2}";

        Accept.IsEnabled = Reject.IsEnabled = result.Status == Status.RequestPending;
        Connect.IsEnabled = device is { Paired: true, Link: Link.Disconnected, Slots: Slots.Available };
        Audio.IsEnabled = device?.Link == Link.Connected;
        Disconnect.IsEnabled = LoseConnection.IsEnabled = device?.Link is Link.Connected or Link.AudioReady;
        Capacity.IsEnabled = device is { Paired: true, Link: Link.Disconnected };
    }

    private (string Title, string Detail) Describe(Decision d)
    {
        string wait = $"{(int)d.Remaining.TotalMinutes:D2}:{d.Remaining.Seconds:D2}";
        return d.Status switch
        {
            Status.Disabled => ("自动回连已关闭", "开启后只对选定的已配对耳机生效。"),
            Status.NoSelection => ("请选择一副耳机", "先从列表中选择已配对的模拟耳机。"),
            Status.AwaitingDevice => ("等待所选耳机", "忽略其他耳机的状态。"),
            Status.Unpaired => ("耳机尚未配对", "请选择已配对的耳机，模拟器不会发起配对。"),
            Status.SessionPaused => ("已暂停自动回连", "电脑恢复使用时重新检查，期间不会发送新请求。"),
            Status.ManuallyPaused => ($"手动断开 · 暂停 {wait}", "暂停结束后再检查连接位置，期间可以手动连接。"),
            Status.SlotsUnknown => ("暂不连接", "无法确认剩余位置，避免挤掉已连接的设备。"),
            Status.SlotsFull => ("两个位置均已占用", "保留已有连接，等位置空出后再试。"),
            Status.BackingOff => ($"等待重试 · {wait}", "本次没有连上。推进模拟时间后再检查。"),
            Status.RequestPending => ($"等待驱动回应 · {wait}", "选择驱动受理或请求失败，也可以推进时间模拟超时。"),
            Status.Accepted => ($"请求已受理 · {wait}", "尚未确认电脑连接。连接成功后还需检查声音输出。"),
            Status.Connected => ("电脑已连接", "等待声音输出就绪，不重复发送连接请求。"),
            Status.AudioReady when Capacity.SelectedIndex == 3 =>
                ("声音输出已就绪", "电脑先连接，手机仍有一个可用位置。"),
            Status.AudioReady => ("声音输出已就绪", "手机仍保持连接。可以模拟手动断开或意外掉线。"),
            _ => throw new ArgumentOutOfRangeException(nameof(d))
        };
    }
}
