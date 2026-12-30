using System.Threading;
using System.Windows.Threading;
using Mica.Brightness;
using Xunit;

namespace Mica.Displays.Tests;

public class PanelTests
{
    private sealed class FakeDisplays : IDisplayBackend, IGammaOutput
    {
        public GammaReading? ReadGamma(string id) => null;
        public bool WriteGamma(string id, GammaReading expected, ushort[] ramp) =>
            throw new InvalidOperationException("No write without a readable backup");

        public Display[] Screens =
        [
            new("a", "Example", true, 60),
            new("b", "Example", false, 30),
            new("c", "Other", false, null, "DDC/CI 不可用")
        ];

        public IReadOnlyList<Display> Read() => Screens;
        public readonly List<string> Writes = [];

        public Func<string, Display?>? Intercept;

        public Display Write(string id, int percent)
        {
            if (Intercept?.Invoke(id) is { } result)
                return result;
            int index = Array.FindIndex(Screens, d => d.Id == id);
            Assert.True(Screens[index].CanAdjust);
            Writes.Add(id);
            // Emulate a monitor with coarse steps. Its response differs from the request.
            return Screens[index] = Screens[index] with { Percent = percent / 5 * 5 };
        }
    }

    [Fact]
    public async Task SlidersUseReadbackAndFollowPhysicalIds()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    // A real App posts OnStartup to the dispatcher and would signal or
                    // register a tray instance. Only load the controls in this test host.
                    var host = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                    host.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
                    host.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                    var backend = new FakeDisplays();
                    var panel = new Panel(backend);
                    panel.Refresh();
                    await WaitFor(() => panel.Cards.Children.Count == 3);
                    var rows = panel.Cards.Children.Cast<DisplayCard>().OrderBy(r => r.Device.Id).ToArray();
                    Assert.False(rows[2].Level.IsEnabled);
                    Assert.Equal("—", rows[2].Percent.Text);
                    Assert.False(panel.Link.IsChecked);
                    rows[0].Level.Value = 72;
                    await WaitFor(() => rows[0].Percent.Text == "70%");
                    Assert.Equal(70, rows[0].Level.Value);
                    Assert.Equal("30%", rows[1].Percent.Text);
                    Assert.Equal("a", Assert.Single(backend.Writes));
                    panel.Link.IsChecked = true;
                    rows[0].Level.Value = 35;
                    await WaitFor(() => rows[1].Percent.Text == "15%");
                    Assert.Equal("35%", rows[0].Percent.Text);
                    panel.Link.IsChecked = false;
                    rows[1].Level.Value = 55;
                    await WaitFor(() => rows[1].Percent.Text == "55%");
                    Assert.Equal("35%", rows[0].Percent.Text);
                    backend.Screens = [backend.Screens[1]];
                    panel.TopologyChanged();
                    panel.Refresh();
                    await WaitFor(() => panel.Cards.IsEnabled);
                    Assert.Single(panel.Cards.Children.Cast<DisplayCard>());
                    var remaining = (DisplayCard)panel.Cards.Children[0];
                    Assert.Equal("b", remaining.Device.Id);
                    Assert.Equal("55%", remaining.Percent.Text);
                    Assert.False(panel.Link.IsEnabled);
                    Assert.Equal(new[] { "a", "a", "b", "b" }, backend.Writes);
                    Assert.Equal(System.Windows.Visibility.Collapsed, panel.LinkRow.Visibility);
                    await VerifyTrayActions();
                    await VerifyConcurrentChanges();
                    await ColorWorkflow.Exercise();
                    await TransferWorkflow.Exercise();
                    await GeminiTests.Desktop();
                    if (Environment.GetEnvironmentVariable("MICA_TRANSFER_TRAY") == "1")
                    {
                        await using var target = new TransferTray("Test", Mica.Transfer.Identity.Temporary());
                        target.View.ShowActivated = false;
                        using var icon = App.CreateTray(System.Windows.Input.ApplicationCommands.NotACommand,
                            target.Open, () => System.Windows.Input.ModifierKeys.Shift);
                        icon.LeftClickCommand!.Execute(null);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Assert.True(target.View.IsVisible);
                        Assert.Equal("接收已关闭", target.View.Heading.Text);
                        Assert.Null(target.Endpoint);
                    }
                    await HeadsetWorkflow.Exercise(new Panel(new FakeDisplays()));
                    if (Environment.GetEnvironmentVariable("MICA_PROBE_DIR") is { Length: > 0 } probe)
                        await ColorWorkflow.Desktop(probe);
                    if (Environment.GetEnvironmentVariable("MICA_NATIVE_SHOTS") is { Length: > 0 } directory)
                        await NativeProbe.CaptureAsync(directory);
                    done.SetResult();
                }
                catch (Exception error) { done.SetException(error); }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    private static async Task VerifyTrayActions()
    {
        var backend = new FakeDisplays
        {
            Screens =
            [
                new("internal", "ThinkPad E16", true, 68),
                new("external", "18 英寸便携屏", false, null, "DDC/CI 亮度不可读")
            ]
        };
        var panel = new Panel(backend);
        panel.Refresh();
        await WaitFor(() => panel.Cards.IsEnabled);
        var external = (DisplayCard)panel.Cards.Children[0];
        Assert.Equal("不支持 DDC/CI，背光不可调", external.Details.Text);
        Assert.Equal(System.Windows.Visibility.Collapsed, external.AdjustmentRow.Visibility);
        Assert.Equal(System.Windows.Visibility.Visible, external.Dim.Visibility);
        Assert.Equal(System.Windows.Visibility.Collapsed, panel.LinkRow.Visibility);
        Assert.Equal("软件调暗不会更改硬件背光", panel.Feedback.Text);
        panel.Measure(new System.Windows.Size(Placement.Width, double.PositiveInfinity));
        Assert.Equal(Placement.Height, panel.DesiredSize.Height);
        if (Environment.GetEnvironmentVariable("MICA_MW004_SHOTS") is { Length: > 0 } directory)
        {
            // Closing a WPF host suspends layout on its descendants. Keep the
            // panel used for topology assertions independent of that host.
            var preview = new Panel(backend);
            preview.Refresh();
            await WaitFor(() => preview.Cards.IsEnabled);
            await NativeProbe.CaptureFixtureAsync(preview, directory);
        }
        panel.Identify.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Assert.Equal("即将推出", panel.Feedback.Text);
        external.Dim.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Assert.Equal("单屏调节", panel.Editor!.Heading.Text);
        Assert.Equal(90, panel.Editor.Dim.Value);
        panel.Editor.Confirm.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await WaitFor(() => !panel.Editor.Busy);
        Assert.Equal("调色未应用", panel.Editor.State.Content);
        panel.Dismiss();
        Assert.Empty(backend.Writes);
        backend.Screens = [backend.Screens[1]];
        panel.Refresh();
        await WaitFor(() => panel.Cards.IsEnabled);
        var frame = new System.Windows.Size(Placement.Width, Placement.Height);
        panel.Measure(frame);
        panel.Arrange(new System.Windows.Rect(frame));
        Assert.Equal(385, panel.Body.ActualHeight + 2);
        Assert.Equal(System.Windows.Visibility.Collapsed, panel.LinkRow.Visibility);
    }

    private static async Task VerifyConcurrentChanges()
    {
        var backend = new FakeDisplays();
        var panel = new Panel(backend);
        panel.Refresh();
        await WaitFor(() => panel.Cards.Children.Count == 3);
        var rows = panel.Cards.Children.Cast<DisplayCard>().OrderBy(r => r.Device.Id).ToArray();
        using var release = new ManualResetEventSlim();
        backend.Intercept = id =>
        {
            if (id != "a") return null;
            Assert.True(release.Wait(2000));
            return backend.Screens[0] with { Error = "Write failed" };
        };
        rows[0].Level.Value = 81;
        rows[1].Level.Value = 56;
        release.Set();
        await WaitFor(() => rows[1].Percent.Text == "55%");
        Assert.False(rows[0].Level.IsEnabled);
        Assert.Equal("b", Assert.Single(backend.Writes));

        release.Reset();
        backend.Intercept = _ =>
        {
            Assert.True(release.Wait(2000));
            throw new InvalidOperationException("Disconnected during write");
        };
        rows[1].Level.Value = 75;
        backend.Screens = [backend.Screens[0]];
        panel.TopologyChanged();
        release.Set();
        await WaitFor(() => panel.Cards.Children.Count == 1);
        Assert.Equal("a", ((DisplayCard)panel.Cards.Children[0]).Device.Id);
    }

    private static async Task WaitFor(Func<bool> ready)
    {
        for (int i = 0; i < 150 && !ready(); i++)
            await Task.Delay(20);
        Assert.True(ready());
    }
}
