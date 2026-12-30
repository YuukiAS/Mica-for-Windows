using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mica.Brightness;
using Mica.Brightness.Gemini;
using Xunit;

namespace Mica.Displays.Tests;

internal static class GeminiWorkflow
{
    static async Task Click(Button button)
    {
        Assert.True(button.IsVisible && button.IsEnabled);
        var peer = new ButtonAutomationPeer(button);
        Assert.False(string.IsNullOrWhiteSpace(peer.GetName()));
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
    }

    internal static async Task Exercise(Conversation chat, string phrase, string folder, string? directory)
    {
        var fields = new StackPanel();
        foreach (var turn in chat.Turns)
        {
            var field = new TextBox { Text = turn.Text, IsReadOnly = true, Height = 32 };
            AutomationProperties.SetName(field, turn.Label);
            fields.Children.Add(field);
        }
        var source = new Window
        {
            Title = chat.Name, Content = fields, Width = 600, Height = 650,
            ShowActivated = false, ShowInTaskbar = false, Left = -3000, Top = -2000,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        source.Show();
        GeminiWindow? view = null;
        try
        {
            var handle = new WindowInteropHelper(source).Handle;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            ((TextBox)fields.Children[5]).Select(0, phrase.Length);
            var capture = await Task.Run(() => NativeSelection.Read(handle, Environment.ProcessId));
            Assert.NotNull(capture);
            Assert.Equal(chat.Turns, capture.Chat.Turns);
            Assert.Equal(new Selection(6, phrase, "", true), capture.Selected);
            var session = new ReadingSession(capture.Chat);
            Assert.NotNull(session.Add(capture.Selected!));
            string PathFor(string ext) => Path.Combine(folder, $"会话.{ext}");
            Task<Capture?> Read() => Task.FromResult<Capture?>(new(session.Chat, null));
            view = new GeminiWindow(session, Read, PathFor)
            {
                ShowActivated = false, ShowInTaskbar = false, Top = -2000, Left = -2400,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            if (directory != null)
            {
                using var icon = App.CreateTray(ApplicationCommands.NotACommand,
                    () => throw new InvalidOperationException(), () => ModifierKeys.Control, view.Show);
                icon.LeftClickCommand!.Execute(null);
            }
            else view.Show();

            async Task Shot(string id, string heading)
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                view.UpdateLayout();
                Assert.True(view.IsVisible);
                Assert.Equal(heading, view.Heading.Text);
                Assert.Equal(380, view.ActualWidth);
                Assert.Equal(540, view.ActualHeight);
                Assert.True(view.Viewport.ScrollableHeight < 1);
                if (directory == null) return;
                var shot = new RenderTargetBitmap(380, 540, 96, 96, PixelFormats.Pbgra32);
                shot.Render(view.Shell);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(shot));
                using var file = File.Create(Path.Combine(directory, $"MW-{id}-actual.png"));
                encoder.Save(file);
            }

            async Task Save()
            {
                await Click(view.Primary);
                for (int i = 0; i < 500 && view.Busy; i++) await Task.Delay(40);
                Assert.True(view.Heading.Text == "导出完成", view.Hint.Text);
            }

            await Shot("015", "导出当前会话");
            await Click(view.Format);
            Assert.False(view.Include.IsEnabled);
            await Save();
            Assert.Equal(session.Chat.Markdown(), File.ReadAllText(PathFor("md")));
            await Click(view.Back);
            await Click(view.Format);
            Assert.True(view.Include.IsChecked);
            await Click(view.ViewSelection);
            await Shot("016", "临时高亮");
            await Click(view.Primary);
            Assert.Empty(session.Marks);
            Assert.NotNull(session.Add(capture.Selected! with { HasBounds = false }));
            view.Home();
            await Click(view.ViewSelection);
            Assert.Equal("只能读取文字", view.Summary.Text);
            await Shot("017", "临时高亮");
            await Save();
            Assert.Equal(phrase, File.ReadAllText(PathFor("txt")));
            await Click(view.Back);

            var updated = chat.Turns.ToArray();
            updated[5] = new(6, true, phrase + phrase);
            session.Update(session.Chat with { Turns = updated });
            session.Add(new(2, "中文样本", "FIRST ", true));
            session.Add(new(16, "混合文字", "", true));
            await Click(view.ViewSelection);
            Assert.Equal(3, view.Cards.Children.Count);
            await Click((Button)view.Cards.Children[2]);
            Assert.Equal("只能读取文字", view.Summary.Text);
            await Click(view.Back);
            await Click(view.Primary);
            Assert.Equal("已匹配 2 处，共 3 处", view.Description.Text);
            await Shot("018", "核对 PDF 高亮");
            await Click(view.Secondary);
            Assert.False(File.Exists(PathFor("pdf")));
            await Click(view.Primary);
            await Save();
            Assert.Equal("2 处", view.Kept.Text);
            await Shot("018C", "导出完成");

            byte[] saved = File.ReadAllBytes(PathFor("pdf"));
            var read = Pdf.Inspect(saved, directory == null ? null : folder);
            Assert.Equal(Pdf.Compact(session.Review(true).Plan(true).Text), read.Text);
            Assert.Contains(phrase + phrase, read.Text);
            Assert.Contains("END-16", read.Text);
            Assert.Equal(2, read.Notes.Count);
            foreach (var expected in new[] { "中文样本", "混合文字" })
            {
                var note = Assert.Single(read.Notes, n => n.Contents == expected);
                Assert.Equal(expected, new string(note.Covered.Order().Select(i => read.Text[i]).ToArray()));
                Assert.NotEmpty(note.Lines);
            }
            if (directory != null)
            {
                File.WriteAllBytes(Path.Combine(directory, "gemini-test.pdf"), saved);
                File.WriteAllText(Path.Combine(directory, "gemini-readback.txt"),
                    $"Session {System.Diagnostics.Process.GetCurrentProcess().SessionId}, DPI {VisualTreeHelper.GetDpi(view).PixelsPerInchX}, " +
                    $"{read.Pages} pages, {read.Text.Length} characters, {read.Notes.Count} annotations\n" +
                    string.Join("\n", read.Notes.Select(n => $"{n.Contents} {n.Lines.Count} quads")) + "\n" + read.Text);
            }
            await Assert.ThrowsAsync<IOException>(() => LocalExport.SaveAsync(PathFor("pdf"), session.Review(false),
                false, "replacement", handle, CancellationToken.None));
            Assert.Equal(read.Text, Pdf.Inspect(File.ReadAllBytes(PathFor("pdf"))).Text);
            await Click(view.Primary);
            Assert.False(view.IsVisible);
        }
        finally { view?.Close(); source.Close(); }
    }
}
