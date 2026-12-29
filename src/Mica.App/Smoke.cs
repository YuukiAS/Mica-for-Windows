#if MICA_SMOKE
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Mica.Audio;
using Mica.Displays;
using Mica.Transfer;

namespace Mica.Brightness;

// Compiled only for the desktop smoke build. Run offscreen with
// an external monitor guard. Do not expose a test switch in the shipping app.
public partial class App
{
    private readonly string smokeRoot = Environment.GetEnvironmentVariable("MICA_SMOKE_ROOT")
        ?? throw new InvalidOperationException("External guard required");
    private Reconnect smokeController = null!;
    private GuardedDisplay guard = null!;
    private ModifierKeys keys;
    private ModifierKeys Modifiers() => keys;
    private void Log(string text) => File.AppendAllText(Path.Combine(smokeRoot, "app.log"),
        $"{Environment.ProcessId} {text}\n");
    private static void Check(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
    }

    private sealed class GuardedDisplay : IDisplayBackend, IGammaOutput
    {
        private readonly WindowsDisplays native = new();
        private readonly Display screen;
        private readonly GammaReading before;
        internal readonly ushort[] Preview;
        internal GuardedDisplay(string root)
        {
            screen = native.Read().Single();
            before = native.ReadGamma(screen.Id) ?? throw new InvalidOperationException("SDR required");
            var backup = JsonSerializer.Deserialize<ushort[]>(File.ReadAllText(Path.Combine(root, "before.json")))!;
            Check(backup.Length == 768 && before.Ramp.SequenceEqual(backup) &&
                backup.Select((v, i) => v == i % 256 * 257).All(x => x), "Original gamma");
            Preview = new Tone(6450).Compose(backup);
            File.WriteAllText(Path.Combine(root, "preview.json"), JsonSerializer.Serialize(Preview));
        }

        public IReadOnlyList<Display> Read() => native.Read();
        public Display Write(string id, int percent) => throw new InvalidOperationException("No backlight writes");
        public GammaReading? ReadGamma(string id) => id == screen.Id ? native.ReadGamma(id) : null;
        public bool WriteGamma(string id, GammaReading expected, ushort[] ramp) =>
            id == screen.Id && expected.Connection == before.Connection &&
            (expected.Ramp.SequenceEqual(before.Ramp) && ramp.SequenceEqual(Preview) ||
             expected.Ramp.SequenceEqual(Preview) && ramp.SequenceEqual(before.Ramp)) &&
            native.WriteGamma(id, expected, ramp);
    }

    private sealed class ReadOnlyAudio : IHeadsetBackend
    {
        public Task<Snapshot> ReadAsync(CancellationToken token) => new WindowsHeadsets().ReadAsync(token);
        public Task<AttachResult> RequestAsync(Guid id, Command command, CancellationToken token) =>
            throw new InvalidOperationException("No native requests");
    }

    private void PrepareSmoke()
    {
        DispatcherUnhandledException += (_, e) => Log("UNHANDLED " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("UNHANDLED " + e.ExceptionObject);
        Log("start");
        guard = new(smokeRoot);
        var file = Path.Combine(smokeRoot, "sample.txt");
        File.WriteAllText(file, "fixture");
        transfer = new TransferTray("Fixture", Identity.Temporary(), () => [file]);
        Exit += (_, e) =>
        {
            var timers = new object[] { panel!, audio!, transfer }.SelectMany(x => x.GetType()
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Select(field => field.GetValue(x)).OfType<DispatcherTimer>()).ToArray();
            int live = timers.Count(t => t.IsEnabled);
            Log($"exit timers={live}/{timers.Length} code={e.ApplicationExitCode}");
            if (live != 0 || timers.Length != 4) e.ApplicationExitCode = 2;
        };
    }

    private async void RunSmoke()
    {
        static async Task Until(Func<bool> ready, string step)
        {
            for (int i = 0; i < 400 && !ready(); i++) await Task.Delay(25);
            Check(ready(), step);
        }
        static async Task Click(Button button)
        {
            await Until(() => button.IsLoaded && button.IsVisible && button.IsEnabled, button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
        }
        void Open(ModifierKeys modifier)
        {
            keys = modifier;
            tray!.LeftClickCommand!.Execute(null);
        }

        try
        {
            Open(ModifierKeys.None);
            var p = panel!;
            await Until(() => p.IsVisible && p.Cards.IsEnabled && p.Cards.Children.Count == 1, "brightness");
            var row = (DisplayCard)p.Cards.Children[0];
            Log("brightness");
            await Click(row.Color);
            var editor = p.Editor!;
            await Until(() => editor.Basic.IsLoaded && editor.Basic.IsVisible, "color");
            Log("color");
            editor.Warmth.Value = 6450;
            await Click(editor.AdvancedLink);
            await Click(editor.PlanLink);
            await Until(() => editor.Naming.IsVisible, "preset");
            await Click(editor.Confirm);
            await Until(() => !editor.Busy && p.Home.IsVisible, "apply preset");
            Check(guard.ReadGamma(row.Device.Id)!.Ramp.SequenceEqual(guard.Preview), "6450K");
            Log("preset 6450K 768/768");

            await Until(() => !smokeController.Busy, "first scan");
            await Click(p.Headsets);
            var view = (HeadsetView)p.AudioHost.Content;
            await Until(() => view.IsVisible && !smokeController.Busy, "headset");
            Check(!smokeController.ReadFailed, "headset scan");
            Log("headset read only");
            await Click(view.Back);

            Open(ModifierKeys.Shift);
            var t = transfer!;
            Button Action(string label) => t.View.Actions.Children.Cast<Button>()
                .Single(b => b.Content?.ToString() == label);
            await Click(Action("打开接收"));
            await Until(() => t.Endpoint != null, "loopback");
            int tcp = t.Endpoint!.Self.Port;
            await Click(Action("接收设置"));
            await Click(Action("用 Mica 发送"));
            Check(t.View.ContextLine.Text == "本地网络", "discovery");
            Log($"LocalSend tcp={tcp}");
            Open(ModifierKeys.Control);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var export = Windows.OfType<GeminiWindow>().Single();
            Check(export.IsVisible && export.Heading.Text == "导出当前会话", "Gemini");
            Log("Gemini");
            await Until(() => File.Exists(Path.Combine(smokeRoot, "checked")), "external socket check");
            Check(guard.ReadGamma(row.Device.Id)!.Ramp.SequenceEqual(guard.Preview), "gamma before exit");
            Log("before exit 6450K 768/768");
            Shutdown(0);
        }
        catch (Exception error)
        {
            Log("FAILED " + error);
            Shutdown(1);
        }
    }
}
#endif
