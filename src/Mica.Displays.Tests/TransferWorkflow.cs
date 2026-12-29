using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mica.Brightness;
using Mica.Transfer;
using Xunit;

namespace Mica.Displays.Tests;

internal static class TransferWorkflow
{
    internal static async Task Exercise()
    {
        var directory = Environment.GetEnvironmentVariable("MICA_TRANSFER_SHOTS");
        using var fixture = new Samples();
        string folder = Directory.CreateDirectory(Path.Combine(fixture.Folder,"下载","Mica")).FullName;
        var paths = new[] { "折页设计.pdf", "概览.png", "封面.tif" }
            .Select(name => Path.Combine(fixture.Folder, name)).ToArray();
        foreach (var (path, mb) in paths.Zip(new[] { 8,14,26 }))
        {
            using var stream = File.Create(path);
            stream.Write(RandomNumberGenerator.GetBytes(1024));
            stream.SetLength(mb * 1048576L);
        }
        File.WriteAllText(Path.Combine(folder,"折页设计.pdf"),"keep");
        await using var left = new TransferTray("Studio Mac", Identity.Temporary(), () => paths);
        await using var right = new TransferTray("ThinkPad E16", Identity.Temporary(), () => paths, directory: () => folder);
        var a = left.View;
        var b = right.View;
        foreach (var tray in new[] { left,right })
        {
            tray.View.ShowActivated = false;
            tray.View.ShowInTaskbar = false;
            tray.View.WindowStartupLocation = WindowStartupLocation.Manual;
            tray.View.Top = directory == null ? -2000 : 65;
            tray.View.Left = tray == left ? 25 : 510;
            tray.Open();
        }

        async Task Until(Func<bool> ok)
        {
            for (int i=0;i<300 && !ok();i++) await Task.Delay(25);
            Assert.True(ok(), $"Sender {a.Heading.Text} / receiver {b.Heading.Text}");
        }

        async Task Invoke(Button button)
        {
            Assert.True(button.IsVisible && button.IsEnabled);
            var peer = new ButtonAutomationPeer(button);
            Assert.False(string.IsNullOrWhiteSpace(peer.GetName()));
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        }

        Task Click(TransferWindow w, string label) => Invoke(w.Actions.Children.Cast<Button>()
            .Single(button => button.Content?.ToString() == label));

        async Task Capture(string id)
        {
            if (directory == null) return;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                foreach (var (window,x) in new[] { (a,0),(b,479) })
                {
                    window.UpdateLayout();
                    Assert.True(window.IsVisible);
                    Assert.Equal(461,window.ActualWidth);
                    Assert.Equal(471,window.ActualHeight);
                    Assert.True(window.List.ScrollableHeight < 1);
                    var shot = new RenderTargetBitmap(461,471,96,96,PixelFormats.Pbgra32);
                    shot.Render(window.Shell);
                    dc.DrawImage(shot, new Rect(x,0,461,471));
                }
            }
            var pair = new RenderTargetBitmap(940,471,96,96,PixelFormats.Pbgra32);
            pair.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(pair));
            using var stream = File.Create(Path.Combine(directory,$"MT-{id}-impl.png"));
            png.Save(stream);
        }

        await Click(a,"打开接收");
        await Until(() => left.Endpoint != null);
        await Click(a,"接收设置");
        await Click(a,"用 Mica 发送");
        await Capture("06");
        await Click(b,"打开接收");
        await Until(() => right.Endpoint != null);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await left.Endpoint!.AnnounceLocalAsync(right.Endpoint!.LocalDiscovery!);
        await Until(() => left.Endpoint.Nearby.Length == 1 && right.Endpoint.Nearby.Length == 1);
        await Click(a,"重新检测");
        await Until(() => a.Heading.Text == "选择接收设备");
        await Capture("04");
        await Invoke((Button)((Border)a.Rows.Children[0]).Child);
        await Click(a,"兼容说明");
        await Click(b,"接收设置");
        await Invoke((Button)((Border)b.Rows.Children[0]).Child);
        await Capture("33");
        right.Open();
        await Click(a,"检查兼容性");
        await Until(() => a.Heading.Text == "确认发送");
        await Click(a,"确认发送");
        await Until(() => a.Heading.Text == "核对身份" && b.Heading.Text == "核对身份");
        Assert.Equal(((TextBlock)a.Rows.Children[0]).Text,((TextBlock)b.Rows.Children[0]).Text);
        await Capture("08");
        await Click(a,"号码一致");
        await Click(a,"仅此次允许");
        await Click(b,"号码一致");
        await Click(b,"信任设置");
        await Click(b,"确认信任");
        await Until(() => b.Heading.Text == "托盘收到请求");
        right.SetLocked(true);
        Assert.False(((Button)b.Actions.Children[1]).IsEnabled);
        await Capture("14");
        right.SetLocked(false);
        Assert.True(((Button)b.Actions.Children[1]).IsEnabled);
        await Click(b,"查看内容");
        await Click(b,"选接收目录");
        Assert.Equal("存在同名文件", b.Heading.Text);
        await Until(() => a.Detail.Text == "对方正在检查接收位置。");
        await Capture("17");
        // Slow only the test receiver's reads, never synthesize a progress event.
        if (directory != null)
        {
            long next = 0;
            right.Endpoint.Receiving += m =>
            {
                if (m.Bytes < next) return;
                next += 524288;
                Thread.Sleep(42);
            };
        }
        await Click(b,"保留两份");
        if (directory != null)
        {
            await Until(() => b.Heading.Text == "正在传输" && b.Bar.Width >= 198);
            await Capture("20");
        }
        await Until(() => a.Heading.Text == "传输完成" && b.Heading.Text == "传输完成");
        await Capture("24");
        foreach (var (path,name) in paths.Zip(new[] {"折页设计 (2).pdf","概览.png","封面.tif"}))
        {
            using var src = File.OpenRead(path);
            using var dst = File.OpenRead(Path.Combine(folder,name));
            Assert.Equal(SHA256.HashData(src),SHA256.HashData(dst));
        }
        Assert.Equal("keep",File.ReadAllText(Path.Combine(folder,"折页设计.pdf")));
        right.Open();
        await Click(b,"接收设置");
        await Invoke((Button)((Border)b.Rows.Children[0]).Child);
        Assert.Single(b.Rows.Children.Cast<Border>());
        await Click(b,"关闭发现与接收");
        await Until(() => b.Heading.Text == "接收已关闭");
        Assert.Null(right.Endpoint);

        // Match App.OnExit: no dispatcher pumping while the host stops.
        var quitting = new TransferTray("Exit", Identity.Temporary());
        quitting.View.ShowActivated = false;
        quitting.View.ShowInTaskbar = false;
        quitting.View.WindowStartupLocation = WindowStartupLocation.Manual;
        quitting.View.Top = -2000;
        quitting.Open();
        await Click(quitting.View, "打开接收");
        await Until(() => quitting.Endpoint != null);
        var discovery = quitting.Endpoint!.LocalDiscovery!;
        quitting.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        Assert.Null(quitting.Endpoint);
        using var rebound = new System.Net.Sockets.UdpClient(discovery);
    }
}
