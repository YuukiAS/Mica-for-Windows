using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mica.Brightness;
using Xunit;
using Panel = Mica.Brightness.Panel;

namespace Mica.Displays.Tests;

internal static class ColorWorkflow
{
    private static async Task Click(Button button)
    {
        Assert.True(button.IsEnabled);
        Assert.NotEqual(Visibility.Collapsed, button.Visibility);
        var peer = new ButtonAutomationPeer(button);
        Assert.False(string.IsNullOrWhiteSpace(peer.GetName()));
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        // Invoke queues work at Input priority. A fixed delay can expire before
        // the routed click when the desktop is rendering another window.
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private static async Task EnterName(ComboBox names, string name)
    {
        names.ApplyTemplate();
        var field = Assert.IsType<TextBox>(names.Template.FindName("PART_EditableTextBox", names));
        field.Focus();
        var peer = new TextBoxAutomationPeer(field);
        ((IValueProvider)peer.GetPattern(PatternInterface.Value)!).SetValue(name);
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.Equal(name, names.Text);
    }

    private static async Task WaitFor(Func<bool> ready)
    {
        for (int i = 0; i < 300 && !ready(); i++) await Task.Delay(30);
        Assert.True(ready());
    }

    private static async Task Capture(Panel panel, string? directory, string id)
    {
        if (directory == null) return;
        await Task.Delay(120);
        panel.UpdateLayout();
        Assert.True(panel.IsVisible);
        Assert.Equal(0, panel.Viewport.ScrollableHeight);
        Assert.Equal(Placement.Width, panel.ActualWidth);
        Assert.Equal(Placement.Height, panel.ActualHeight);
        var image = new RenderTargetBitmap(380, 540, 96, 96, PixelFormats.Pbgra32);
        image.Render(panel);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(directory, $"MW-{id}-impl.png"));
        png.Save(stream);
        Assert.InRange(stream.Length, 1000L, 999999L);
    }

    private static Window Host(Panel panel) => new()
    {
        Style = null, Content = panel, Width = Placement.Width, Height = Placement.Height,
        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
        Background = Brushes.Transparent, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen
    };

    // Explicit desktop probe only. The caller retains an independent rescue copy.
    // A single SDR output, neutral baseline and an allowlist of two ramps are mandatory.
    private sealed class GuardedDisplay(WindowsDisplays native, Display screen, GammaReading baseline)
        : IGammaOutput, IDisplayBackend
    {
        public ushort[] TestRamp { get; } = new Tone(6450).Compose(baseline.Ramp);
        public IReadOnlyList<Display> Read() => native.Read();
        public Display Write(string id, int percent) => throw new InvalidOperationException("No hardware writes");
        public GammaReading? ReadGamma(string id) => id == screen.Id ? native.ReadGamma(id) : null;
        public bool WriteGamma(string id, GammaReading expected, ushort[] ramp)
        {
            if (id != screen.Id || expected.Connection != baseline.Connection ||
                !(ramp.SequenceEqual(baseline.Ramp) || (ramp.SequenceEqual(TestRamp) &&
                  expected.Ramp.SequenceEqual(baseline.Ramp)))) return false;
            return native.WriteGamma(id, expected, ramp);
        }
    }

    public static async Task Desktop(string directory)
    {
        string log = Path.Combine(directory, "gamma.txt");
        void Log(string s) => File.AppendAllText(log, s + Environment.NewLine);
        var native = new WindowsDisplays();
        var screen = Assert.Single(native.Read());
        Log($"session={System.Diagnostics.Process.GetCurrentProcess().SessionId} {screen.Name}, hardware={screen.CanAdjust}");
        var baseline = native.ReadGamma(screen.Id);
        if (baseline == null || !baseline.Ramp.SequenceEqual(ColorRig.Linear()))
        {
            Log("REAL_GATE: no readable neutral SDR ramp. No write.");
            return;
        }
        var guarded = new GuardedDisplay(native, screen, baseline);
        string preset = Path.Combine(directory, "isolated-" + Guid.NewGuid() + ".json");
        var panel = new Panel(guarded, new(preset));
        var editor = panel.Editor!;
        var host = Host(panel);
        try
        {
            host.Show();
            panel.Refresh();
            await WaitFor(() => panel.Cards.IsEnabled);
            var row = Assert.IsType<DisplayCard>(Assert.Single(panel.Cards.Children.Cast<UIElement>()));
            Assert.Equal(screen.Id, row.Device.Id);
            await Click(row.Color);
            Assert.True(editor.Basic.IsVisible);
            await Capture(panel, directory, "006-native");
            editor.Warmth.Value = 6450;
            await Click(editor.AdvancedLink);
            Assert.True(editor.Advanced.IsVisible);
            await Capture(panel, directory, "007-native");
            Log("MW-006 and MW-007 opened via UI Automation");
            if (Environment.GetEnvironmentVariable("MICA_GUARDED_6450") != "1") return;
            Assert.Equal(baseline.Ramp, native.ReadGamma(screen.Id)!.Ramp);
            Log("immediate preflight 768/768");
            await Click(editor.Preview);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(guarded.TestRamp, native.ReadGamma(screen.Id)!.Ramp);
            Log("6450 K preview readback 768/768");
            await Click(editor.Preview);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(baseline.Ramp, native.ReadGamma(screen.Id)!.Ramp);
            Log("end preview restored 768/768");
            await Click(editor.PlanLink);
            await EnterName(editor.Names, "调色测试");
            await Capture(panel, directory, "008-native");
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(new Tone(6450), Assert.Single(new PresetStore(preset).Load()).Devices[screen.Id]);
            Assert.Equal(guarded.TestRamp, native.ReadGamma(screen.Id)!.Ramp);
            Log("save, reopen file and apply 768/768");
            await editor.CheckAsync();
            await Click(row.Color);
            await Click(editor.LockLink);
            Assert.True(editor.Summary.IsVisible);
            await Capture(panel, directory, "021-native");
            await Click(editor.Back);
            await Click(editor.State);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(baseline.Ramp, native.ReadGamma(screen.Id)!.Ramp);
            Log("off restored 768/768");
            await Click(panel.Presets);
            Assert.Equal("调色测试", editor.Names.Text);
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(guarded.TestRamp, native.ReadGamma(screen.Id)!.Ramp);
            Log("saved preset via tray readback 768/768 before shutdown");
        }
        finally
        {
            bool restored = panel.StopColors();
            host.Close();
            Assert.Equal(baseline.Ramp, native.ReadGamma(screen.Id)!.Ramp);
            Assert.True(restored);
            Log("shutdown restored 768/768");
        }
    }

    public static async Task Exercise()
    {
        var directory = Environment.GetEnvironmentVariable("MICA_COLOR_SHOTS");
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var rig = new ColorRig();
        var panel = new Panel(rig, new(file));
        var editor = panel.Editor!;
        var window = Host(panel);
        try
        {
            if (directory != null) window.Show();
            panel.Refresh();
            await WaitFor(() => panel.Cards.IsEnabled);
            var external = (DisplayCard)panel.Cards.Children[0];
            var laptop = (DisplayCard)panel.Cards.Children[1];
            await Click(external.Color);
            Assert.Equal("单屏调节", editor.Heading.Text);
            editor.Warmth.Value = 6200;
            Assert.Equal("46%", editor.Light.Text);
            await Capture(panel, directory, "006");
            await Click(editor.AdvancedLink);
            Assert.Equal(6200, editor.Temperature.Value);
            editor.Red.Value = -6;
            editor.Green.Value = -12;
            editor.Blue.Value = -8;
            await Capture(panel, directory, "007");
            await Click(editor.ChannelMode);
            editor.Green.Value = -7;
            await Click(editor.Preview);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(new Tone(6200, new(-6, 0), new(-12, -7), new(-8, 0)).Compose(ColorRig.Linear()),
                rig.Readings["portable"].Ramp);
            panel.Dismiss();
            Assert.Equal(ColorRig.Linear(), rig.Readings["portable"].Ramp);
            await Click(laptop.Color);
            editor.Warmth.Value = 6200;
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            var prior = rig.Readings["laptop"].Ramp;
            await Click(panel.Presets);
            Assert.Equal(ColorPreset.LibraryName, editor.Names.Text);
            await Capture(panel, directory, "008");
            rig.Refuse = "portable";
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            Assert.Equal("方案未全部应用", editor.Heading.Text);
            await Capture(panel, directory, "009");
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(prior, rig.Readings["laptop"].Ramp);
            Assert.Contains("6200 K", panel.Feedback.Text);
            await Capture(panel, directory, "009R");
            await Click(panel.Presets);
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            rig.Refuse = null;
            await Click(editor.Cancel);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(Visibility.Visible, panel.Home.Visibility);
            Assert.Equal(ColorPreset.Library(false), new PresetStore(file).Load().Single().Devices["portable"]);
            var target = rig.Readings["laptop"];
            rig.Readings["laptop"] = target with { Scale = 250, Ramp = ColorRig.Linear() };
            await editor.CheckAsync();
            Assert.True(editor.HasReset);
            await Click(laptop.Color);
            await Click(editor.LockLink);
            await Capture(panel, directory, "021");
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(target.Ramp, rig.Readings["laptop"].Ramp);
            await Click(panel.Presets);
            var editRows = editor.Items.Children.OfType<Grid>().ToArray();
            await Click(editRows[0].Children.OfType<Button>().Single());
            editor.Warmth.Value = 6000;
            await Click(editor.Back);
            await Click(editor.Items.Children.OfType<Grid>().Last().Children.OfType<Button>().Single());
            editor.Warmth.Value = 5900;
            await Click(editor.Plans);
            await EnterName(editor.Names, "双屏编辑");
            await Click(editor.Confirm);
            await WaitFor(() => !editor.Busy);
            Assert.Equal(Visibility.Visible, panel.Home.Visibility);
            var edited = new PresetStore(file).Load()[0];
            Assert.Equal("双屏编辑", edited.Name);
            Assert.Equal(6000, edited.Devices["portable"].Kelvin);
            Assert.Equal(5900, edited.Devices["laptop"].Kelvin);
            Assert.True(panel.StopColors());
            Assert.All(rig.Readings.Values, d => Assert.Equal(ColorRig.Linear(), d.Ramp));
        }
        finally
        {
            panel.StopColors();
            window.Close();
            File.Delete(file);
        }
    }
}
