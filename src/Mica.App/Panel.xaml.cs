using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Mica.Displays;

namespace Mica.Brightness;

public partial class Panel : UserControl
{
    private readonly IDisplayBackend backend;
    private readonly BrightnessGroup group = new();
    private readonly Dictionary<string, int> pending = [];
    private readonly DispatcherTimer feedbackTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private IEnumerable<DisplayCard> Rows => Cards.Children.Cast<DisplayCard>();
    // Keep the existing internal-first write order independent of visual order.
    private Display[] Devices => Rows.Select(row => row.Device).OrderByDescending(d => d.Internal).ToArray();
    private bool running, refreshRequested;
    private int generation;

    internal ColorEditor? Editor { get; }
    private readonly DispatcherTimer observer = new() { Interval = TimeSpan.FromSeconds(8) };

    private void OpenEditor(Display? screen, bool dim = false, bool check = false)
    {
        if (AudioHost.Visibility == Visibility.Visible || running || Editor is not { Busy: false } || Devices.Length == 0 ||
            Devices.DistinctBy(d => d.Id).Count() != Devices.Length)
        {
            Feedback.Text = "请等屏幕识别完成后重试";
            return;
        }
        feedbackTimer.Stop();
        Feedback.Text = "软件调暗不会更改硬件背光";
        EndRollback();
        Home.Visibility = Visibility.Collapsed;
        EditorHost.Visibility = Visibility.Visible;
        Editor.Open(Devices, screen, dim, check);
        Viewport.ScrollToTop();
    }

    private void EndRollback()
    {
        Cards.Margin = new Thickness(0);
        ModeLabel.Text = "显示调节";
        foreach (var row in Rows) row.Kind.Text = row.Device.Internal ? "内置屏" : "外接屏";
        UpdateActions();
    }

    private void CloseEditor(string? message)
    {
        EditorHost.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        Viewport.ScrollToTop();
        if (message == null) return;
        if (message.StartsWith("已回退") && Devices is [var a, var b] && a.CanAdjust && b.CanAdjust)
        {
            LinkRow.Visibility = Visibility.Collapsed;
            Cards.Margin = new Thickness(0, 17, 0, 0);
            ModeLabel.Text = "硬件亮度";
            if (a.Left != b.Left)
                foreach (var row in Rows)
                    row.Kind.Text = (row.Device.Left == Math.Min(a.Left, b.Left) ? "左侧" : "右侧") +
                        (row.Device.Primary ? "主屏" : row.Device.Internal ? "内屏" : "外屏");
        }
        Feedback.Text = message;
        feedbackTimer.Stop();
        feedbackTimer.Start();
    }

    internal HeadsetView AttachAudio(Mica.Audio.Reconnect controller, Mica.Audio.Preference preference)
    {
        var view = new HeadsetView(controller, preference, CloseAudio);
        AudioHost.Content = view;
        Headsets.Click += async (_, _) =>
        {
            Home.Visibility = Visibility.Collapsed;
            AudioHost.Visibility = Visibility.Visible;
            Viewport.ScrollToTop();
            await view.OpenAsync();
        };
        return view;
    }

    private void CloseAudio()
    {
        AudioHost.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
        Viewport.ScrollToTop();
    }

    internal void Dismiss()
    {
        if (AudioHost.Visibility == Visibility.Visible) CloseAudio();
        Editor?.Dismiss();
    }

    internal bool StopColors()
    {
        if (Editor?.Stop() == false)
        {
            CloseEditor("原始调色待恢复，请连接原屏幕后再退出");
            return false;
        }
        feedbackTimer.Stop();
        observer.Stop();
        return true;
    }

    internal async void CheckColors()
    {
        if (EditorHost.Visibility == Visibility.Visible || Editor == null) return;
        await Editor.CheckAsync();
    }

    internal Panel(IDisplayBackend backend, PresetStore? store = null)
    {
        this.backend = backend;
        InitializeComponent();
        if (backend is IGammaOutput output)
        {
            Editor = new ColorEditor(new ColorSession(output), store ?? new PresetStore(AppIdentity.Data("colors.json")), CloseEditor);
            EditorHost.Content = Editor;
            Presets.Click += (_, _) => OpenEditor(null);
            observer.Tick += (_, _) => CheckColors();
            observer.Start();
        }
        Link.IsEnabled = false;
        Link.Checked += (_, _) => group.Link(Devices);
        Link.Unchecked += (_, _) => group.Unlink();
        string hint = Feedback.Text;
        feedbackTimer.Tick += (_, _) =>
        {
            feedbackTimer.Stop();
            Feedback.Text = hint;
            if (!running) EndRollback();
        };
    }

    private void ShowComingSoon(object sender, RoutedEventArgs e)
    {
        Feedback.Text = "即将推出";
        Feedback.BringIntoView();
        feedbackTimer.Stop();
        feedbackTimer.Start();
    }

    internal void TopologyChanged()
    {
        Dismiss();
        CheckColors();
        generation++;
        pending.Clear();
        Link.IsChecked = false;
        Cards.Children.Clear();
        if (IsVisible || running)
            Refresh();
    }

    internal void Refresh()
    {
        Cards.Margin = new Thickness(0);
        refreshRequested = true;
        Status.Text = "正在读取亮度";
        Status.Visibility = Cards.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Cards.IsEnabled = Link.IsEnabled = false;
        ProcessQueue();
    }

    private void Enqueue(IEnumerable<Adjustment> plan)
    {
        foreach (var change in plan)
            pending[change.Id] = change.Percent;
        Link.IsEnabled = false;
        ProcessQueue();
    }

    // Only the dispatcher mutates the queue. Slow hardware calls run serially off
    // the UI thread. Intermediate pointer positions coalesce separately by device.
    private async void ProcessQueue()
    {
        if (running)
            return;
        running = true;
        try
        {
            while (refreshRequested || pending.Count > 0)
            {
                int epoch = generation;
                if (pending.Count == 0)
                {
                    refreshRequested = false;
                    try
                    {
                        var displays = await Task.Run(backend.Read);
                        if (epoch == generation)
                            Populate(displays);
                    }
                    catch (InvalidOperationException)
                    {
                        if (epoch == generation)
                        {
                            Link.IsChecked = false;
                            Cards.Children.Clear();
                            Status.Text = "请重新打开面板";
                            Status.Visibility = Visibility.Visible;
                        }
                    }
                    continue;
                }

                var batch = pending.ToArray();
                pending.Clear();
                foreach (var (id, percent) in batch)
                {
                    if (epoch != generation)
                        break;
                    Display measured;
                    try
                    {
                        measured = await Task.Run(() => backend.Write(id, percent));
                    }
                    catch (InvalidOperationException)
                    {
                        // A stale handle must not cancel a newer topology refresh.
                        if (epoch == generation)
                        {
                            pending.Remove(id);
                            Cards.Margin = new Thickness(0);
        refreshRequested = true;
                            if (group.Linked)
                            {
                                pending.Clear();
                                Link.IsChecked = false;
                                break;
                            }
                        }
                        continue;
                    }
                    if (epoch != generation)
                        break;
                    var card = Rows.Single(row => row.Device.Id == id);
                    card.Render(measured);
                    if (!measured.CanAdjust)
                    {
                        pending.Remove(id);
                        if (group.Linked)
                        {
                            pending.Clear();
                            Link.IsChecked = false;
                            break;
                        }
                    }
                }
            }
        }
        finally
        {
            running = false;
            UpdateActions();
            if (IsVisible && Devices.Length > 0 && Editor is { HasReset: true, Busy: false })
                OpenEditor(null, check: true);
        }
    }

    private void Populate(IReadOnlyList<Display> displays)
    {
        Cards.Children.Clear();
        foreach (var display in displays.OrderBy(d => d.Internal).ThenBy(d => d.Id))
        {
            var card = new DisplayCard(display, (id, value) => Enqueue(group.Plan(Devices, id, value)));
            card.Divider.Visibility = Cards.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            card.Color.Click += (_, _) => OpenEditor(card.Device);
            card.Dim.Click += (_, _) => OpenEditor(card.Device, true);
            Cards.Children.Add(card);
        }
        Status.Text = "未检测到屏幕";
        Status.Visibility = displays.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Cards.IsEnabled = true;
        if (Link.IsChecked == true)
            group.Link(displays);
        Rows.FirstOrDefault(row => row.Device.CanAdjust)?.Level.Focus();
    }

    private void UpdateActions()
    {
        var displays = Devices;
        int count = displays.Count(d => d.CanAdjust);
        Link.IsEnabled = count > 1;
        LinkRow.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (!Link.IsEnabled)
            Link.IsChecked = false;
        LinkLabel.Text = count > 2 ? $"联动 {count} 块屏幕" : "联动两块屏幕";
    }
}
