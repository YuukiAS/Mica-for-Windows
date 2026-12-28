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

    internal Panel(IDisplayBackend backend)
    {
        this.backend = backend;
        InitializeComponent();
        Link.IsEnabled = false;
        Link.Checked += (_, _) => group.Link(Devices);
        Link.Unchecked += (_, _) => group.Unlink();
        string hint = Feedback.Text;
        feedbackTimer.Tick += (_, _) =>
        {
            feedbackTimer.Stop();
            Feedback.Text = hint;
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
        generation++;
        pending.Clear();
        Link.IsChecked = false;
        Cards.Children.Clear();
        if (IsVisible || running)
            Refresh();
    }

    internal void Refresh()
    {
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
        }
    }

    private void Populate(IReadOnlyList<Display> displays)
    {
        Cards.Children.Clear();
        foreach (var display in displays.OrderBy(d => d.Internal).ThenBy(d => d.Id))
        {
            var card = new DisplayCard(display, (id, value) => Enqueue(group.Plan(Devices, id, value)));
            card.Divider.Visibility = Cards.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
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
