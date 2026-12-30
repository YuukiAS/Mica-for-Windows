using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mica.Audio;
using Mica.Brightness;
using Xunit;
using Panel = Mica.Brightness.Panel;

namespace Mica.Displays.Tests;

internal static class HeadsetWorkflow
{
    internal static async Task Exercise(Panel panel)
    {
        var rig = new HeadsetRig();
        string? directory = Environment.GetEnvironmentVariable("MICA_HEADSET_SHOTS");
        var path = Path.Combine(Path.GetTempPath(), $"mica-headset-{Guid.NewGuid()}.txt");
        var preference = new Preference(path);
        var view = panel.AttachAudio(rig.Controller, preference);
        var host = new Window
        {
            Style = null, Content = panel, Width = Placement.Width, Height = Placement.Height,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
            Background = Brushes.Transparent, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

        async Task Click(Button button)
        {
            Assert.True(button.IsEnabled);
            Assert.Equal(Visibility.Visible, button.Visibility);
            if (directory != null) Assert.True(button.IsVisible);
            var peer = new ButtonAutomationPeer(button);
            Assert.False(string.IsNullOrWhiteSpace(peer.GetName()));
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        }

        async Task Capture(string id)
        {
            if (directory == null) return;
            await Task.Delay(120);
            panel.UpdateLayout();
            Assert.True(view.IsVisible);
            Assert.Equal(0, panel.Viewport.ScrollableHeight);
            Assert.Equal(380, panel.ActualWidth);
            Assert.Equal(540, panel.ActualHeight);
            var image = new RenderTargetBitmap(380, 540, 96, 96, PixelFormats.Pbgra32);
            image.Render(panel);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(directory, $"MW-{id}-impl.png"));
            png.Save(stream);
            File.AppendAllText(Path.Combine(directory, "desktop.log"),
                $"{id} session={System.Diagnostics.Process.GetCurrentProcess().SessionId} dpi={VisualTreeHelper.GetDpi(panel).PixelsPerInchX} scroll={panel.Viewport.ScrollableHeight}\n");
        }

        try
        {
            if (directory != null) host.Show();
            await Click(panel.Headsets);
            Assert.Equal("仅连接本次", view.Primary.Content);
            const string warning = "双设备满载时可能断开其他已连接设备。";
            Assert.Equal(warning, view.Note.Text);
            await Capture("011");
            await Click(view.Primary);
            Assert.Equal("启用自动回连", view.ToggleLabel.Text);
            Assert.Null(preference.Load());
            Assert.False(File.Exists(path));
            await Capture("011C");
            await Click(view.Toggle);
            Assert.Equal(rig.Id, preference.Load());
            Assert.Equal("关闭自动回连", view.ToggleLabel.Text);
            await Capture("012");
            await Click(view.Secondary);
            Assert.True(rig.Controller.Paused(rig.Id));
            Assert.Equal("已暂停回连", view.Heading.Text);
            await Capture("013");
            await Click(view.Secondary);
            Assert.Equal("双设备占用", view.Heading.Text);
            Assert.StartsWith(warning, view.Note.Text);
            await Capture("014");
            await Click(view.Primary);
            rig.Device = rig.Device with { Capacity = Capacity.Full };
            await Click(view.Primary);
            Assert.Equal("连接位置已满", view.Title.Text);
            Assert.Equal(warning + "请先腾出一个位置，再检查。", view.Note.Text);
            Assert.Equal(2, rig.Sent.Count);
            await Click(view.Secondary);
            rig.Device = rig.Device with { Capacity = Capacity.Available };
            await Click(view.Primary);
            Assert.Equal("连接与输出", view.Heading.Text);
            await Click(view.Toggle);
            Assert.Null(preference.Load());
            Assert.Null(rig.Controller.Automatic);
            await Click(view.Toggle);
            await Click(view.Secondary);
            await Click(view.Back);
            Assert.Equal("关闭自动回连", view.ToggleLabel.Text);
            await Click(view.Toggle);
            Assert.Null(rig.Controller.Automatic);
            await Click(view.Back);
            Assert.Equal(Visibility.Visible, panel.Home.Visibility);

            rig.Time += TimeSpan.FromMinutes(16);
            rig.Device = rig.Device with { Capacity = Capacity.Available };
            await Click(panel.Headsets);
            int sent = rig.Sent.Count;
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            rig.BeforeRead = _ => pending.Task;
            await Click(view.Primary);
            Assert.True(rig.Controller.Busy);
            await Click(view.Secondary);
            pending.SetResult();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Assert.False(rig.Controller.Busy);
            Assert.Equal(AttachResult.Cancelled, rig.Controller.Result);
            Assert.Equal(sent, rig.Sent.Count);
            Assert.Equal(Visibility.Visible, panel.Home.Visibility);
            rig.BeforeRead = null;
            rig.Device = rig.Device with { Capacity = Capacity.Unknown, ClassicId = "fixture" };
            rig.Accept = false;
            await Click(panel.Headsets);
            Assert.True(HeadsetView.ColdOnce.CanExecute(null, view.Primary));
            Assert.Equal(warning, view.Note.Text);
            HeadsetView.ColdOnce.Execute(null, view.Primary);
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Assert.Equal((rig.Id, Command.ColdConnect), rig.Sent.Last());
            Assert.Null(preference.Load());
            Assert.Null(rig.Controller.Automatic);
            await Click(view.Back);
            await Click(view.Back);
            rig.Accept = true;
            rig.Time += TimeSpan.FromMinutes(6);
            rig.Device = rig.Device with { Capacity = Capacity.Available };
            if (directory != null)
            {
                var other = rig.Device with { Id = Guid.NewGuid(), Name = "Example", Capacity = Capacity.Full };
                rig.Others = [other];
                await Click(panel.Headsets);
                Assert.False(view.Primary.IsEnabled);
                await Click(view.Choice);
                var menu = Assert.IsType<ContextMenu>(view.Choice.ContextMenu);
                var item = Assert.IsType<MenuItem>(menu.Items[1]);
                var peer = new MenuItemAutomationPeer(item);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                menu.IsOpen = false;
                Assert.Equal(other.Name, view.Title.Text);
                int before = rig.Sent.Count;
                await Click(view.Primary);
                Assert.Equal("连接位置已满", view.Title.Text);
                Assert.Equal(before, rig.Sent.Count);
            }
        }
        finally
        {
            host.Close();
            rig.Controller.Dispose();
            File.Delete(path);
        }
    }
}
