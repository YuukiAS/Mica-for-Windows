#if MICA_RC
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mica.Audio;
using Mica.Displays;
using Mica.Transfer;

namespace Mica.Brightness;

public partial class App
{
    // RC-only opt-in. Exercise the installed app, including its real single-instance
    // event and tray commands, without interacting with the user's desktop or devices.
    private sealed class InstalledCheck : IDisplayBackend, IGammaOutput, IHeadsetBackend
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("Mica-RC-");
        private readonly ushort[] original = Enumerable.Range(0, 768).Select(i => (ushort)(i % 256 * 257)).ToArray();
        private ushort[] ramp;
        internal string Data(string name) => Path.Combine(root.FullName, name);
        internal IDisplayBackend Displays => this;
        internal IHeadsetBackend Headsets => this;
        internal TransferTray Transfer { get; } = new("Studio PC", Identity.Temporary(), () => null, () => null);
        internal ModifierKeys Keys { get; private set; }

        internal InstalledCheck()
        {
            ramp = original;
            Log("start");
        }

        private void Log(string text) => File.AppendAllText(Data("app.log"), $"{Environment.ProcessId} {text}\\n");
        public IReadOnlyList<Display> Read() => [new("fixture", "Studio Display", false, 68)];
        public Display Write(string id, int percent) => throw new InvalidOperationException();
        public GammaReading? ReadGamma(string id) => new("fixture", ramp.ToArray(), 100, 1920, 1080);
        public bool WriteGamma(string id, GammaReading expected, ushort[] next)
        {
            if (id != "fixture" || !expected.Ramp.SequenceEqual(ramp)) return false;
            ramp = next.ToArray();
            return true;
        }

        public Task<Snapshot> ReadAsync(CancellationToken token) => Task.FromResult(new Snapshot(true,
            [new(Guid.Parse("5260cd92-02ec-45ca-9600-32b883a0193b"), "WH-1000XM4", Capacity.Unknown, false, Output.Speakers)]));
        public Task<AttachResult> RequestAsync(Guid id, Command command, CancellationToken token) =>
            throw new InvalidOperationException();

        private async Task Shot(FrameworkElement surface, string name)
        {
            await Task.Delay(250);
            surface.UpdateLayout();
            if (!surface.IsVisible) throw new InvalidOperationException(name);
            var image = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth * 2),
                (int)Math.Ceiling(surface.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            image.Render(surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Data(name + ".png"));
            encoder.Save(stream);
            Log($"{name} {image.PixelWidth}x{image.PixelHeight}");
        }

        private static async Task Until(Func<bool> ready, string stage)
        {
            for (int i = 0; i < 900 && !ready(); i++) await Task.Delay(50);
            if (!ready()) throw new TimeoutException(stage);
        }

        private static async Task Click(Button button)
        {
            await Until(() => button.IsVisible && button.IsEnabled, button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        internal async void Start(App app)
        {
            app.Exit += (_, _) => Log($"fixture restored={ramp.SequenceEqual(original)}");
            try
            {
                var panel = app.panel!;
                Log("tray ready");
                // Only the listener for the second launch should show this window.
                await Until(() => panel.IsVisible && panel.Cards.IsEnabled && panel.Cards.Children.Count == 1, "wake");
                Log("awake");
                await Shot(panel, "main");
                await Click(((DisplayCard)panel.Cards.Children[0]).Color);
                var editor = panel.Editor!;
                await Until(() => editor.Basic.IsVisible, "color");
                editor.Warmth.Value = 6450;
                await Click(editor.AdvancedLink);
                await Click(editor.PlanLink);
                await Until(() => editor.Naming.IsVisible, "preset");
                await Shot(panel, "presets");
                await Click(editor.Confirm);
                await Until(() => !editor.Busy && panel.Home.IsVisible, "apply");
                if (!ramp.SequenceEqual(new Tone(6450).Compose(original))) throw new InvalidOperationException("preview");
                await Click(panel.Headsets);
                var view = (HeadsetView)panel.AudioHost.Content;
                await Until(() => view.IsVisible && view.Primary.IsEnabled, "headset");
                await Shot(panel, "bluetooth");
                await Click(view.Back);
                Keys = ModifierKeys.Shift;
                app.tray!.LeftClickCommand!.Execute(null);
                await Shot(Transfer.View.Shell, "localsend");
                await Click(Transfer.View.Actions.Children.Cast<Button>().Single(b => b.Content?.ToString() == "打开接收"));
                await Until(() => Transfer.Endpoint != null, "loopback");
                Log($"tcp={Transfer.Endpoint!.Self.Port}");
                Keys = ModifierKeys.Control;
                app.tray.LeftClickCommand.Execute(null);
                var export = app.Windows.OfType<GeminiWindow>().Single();
                await Shot(export.Shell, "gemini");
                await Until(() => File.Exists(Data("checked")), "external checks");
                app.Shutdown(0);
            }
            catch (Exception error)
            {
                Log("FAILED " + error);
                app.Shutdown(1);
            }
        }
    }
}
#endif
