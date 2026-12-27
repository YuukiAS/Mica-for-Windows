using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Mica.Headset;

public partial class SimulatorWindow
{
    // Drives the actual controls in the application window without showing it or using OS input.
    internal async Task<int> VerifyAsync(string output)
    {
        new WindowInteropHelper(this).EnsureHandle();
        var size = new Size(550, 558);
        Surface.Measure(size);
        Surface.Arrange(new Rect(size));
        Surface.UpdateLayout();
        int checkedStates = 0;

        void Expect(string title, int count)
        {
            if (IsVisible || StateLabel.Text != title || RequestCount.Text != $"当前耳机 · {count} 次请求")
                throw new InvalidOperationException($"Expected hidden {title} ({count}), got {StateLabel.Text}, {RequestCount.Text}.");
            checkedStates++;
        }

        async Task Press(Button button)
        {
            if (!button.IsEnabled)
                throw new InvalidOperationException($"Cannot invoke disabled {button.Name}.");
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }

        async Task Capture(string name)
        {
            await Task.Delay(400);
            Surface.UpdateLayout();
            if (Viewport.ExtentHeight > Viewport.ViewportHeight + 1 || IsVisible)
                throw new InvalidOperationException($"Clipped viewport {Viewport.ExtentHeight}/{Viewport.ViewportHeight}.");
            var target = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2,
                192, 192, PixelFormats.Pbgra32);
            target.Render(Surface);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(target));
            using var stream = File.Open(Path.Combine(output, name), FileMode.CreateNew);
            png.Save(stream);
        }

        Expect("自动回连已关闭", 0);
        EnabledSwitch.IsChecked = true;
        Expect("请选择一副耳机", 0);
        Target.SelectedIndex = 3;
        Expect("耳机尚未配对", 0);
        Computer.SelectedIndex = 2;
        Target.SelectedIndex = 1;
        Expect("已暂停自动回连", 0);
        Capacity.SelectedIndex = 1;
        Computer.SelectedIndex = 0;
        Expect("两个位置均已占用", 0);
        Capacity.SelectedIndex = 2;
        Expect("暂不连接", 0);
        Capacity.SelectedIndex = 0;
        Expect("等待驱动回应 · 00:10", 1);

        await Press(Accept);
        Expect("请求已受理 · 00:30", 1);
        if (Accept.IsEnabled || Audio.IsEnabled)
            throw new InvalidOperationException("Driver acceptance exposed an invalid transition.");
        await Capture("accepted.png");

        await Press(Connect);
        Expect("电脑已连接", 1);
        await Press(Audio);
        Expect("声音输出已就绪", 1);
        await Press(Disconnect);
        Expect("手动断开 · 暂停 15:00", 1);
        await Press(ThirtySeconds);
        Expect("手动断开 · 暂停 14:30", 1);
        await Capture("paused.png");

        EnabledSwitch.IsChecked = false;
        Expect("自动回连已关闭", 1);
        EnabledSwitch.IsChecked = true;
        Expect("手动断开 · 暂停 14:30", 1);
        Target.SelectedIndex = 2;
        Expect("等待驱动回应 · 00:10", 1);
        await Press(Reject);
        Expect("等待重试 · 00:10", 1);
        await Press(TenSeconds);
        Expect("等待驱动回应 · 00:10", 2);
        Target.SelectedIndex = 1;
        Expect("手动断开 · 暂停 14:20", 1);

        await Press(FifteenMinutes);
        Expect("等待驱动回应 · 00:10", 2);
        await Press(Connect);
        await Press(LoseConnection);
        Expect("等待驱动回应 · 00:10", 3);
        await Press(Restart);
        Expect("自动回连已关闭", 0);
        if (Clock.Text != "00:00:00" || EnabledSwitch.IsChecked != false || Target.SelectedIndex != 0)
            throw new InvalidOperationException("Reset did not clear the simulation.");
        // A manual PC connection established before sign-in must not be requested twice.
        Target.SelectedIndex = 1;
        Capacity.SelectedIndex = 3;
        await Press(Connect);
        await Press(Audio);
        EnabledSwitch.IsChecked = true;
        Expect("声音输出已就绪", 0);
        if (!Explanation.Text.StartsWith("电脑先连接", StringComparison.Ordinal))
            throw new InvalidOperationException("PC-first simulation incorrectly reports a phone connection.");
        Target.SelectedIndex = 2;
        Expect("等待驱动回应 · 00:10", 1);
        if (Capacity.SelectedIndex != 0)
            throw new InvalidOperationException("The second headset inherited the first one's slot state.");
        Capacity.SelectedIndex = 1;
        Target.SelectedIndex = 1;
        Expect("声音输出已就绪", 0);
        if (Capacity.SelectedIndex != 3 || Capacity.IsEnabled)
            throw new InvalidOperationException("Changing target lost the first headset's connection state.");
        // Manual reconnect explicitly ends the previous pause. A new accidental drop may retry.
        await Press(Disconnect);
        Expect("手动断开 · 暂停 15:00", 0);
        await Press(Connect);
        Expect("电脑已连接", 0);
        await Press(LoseConnection);
        Expect("等待驱动回应 · 00:10", 1);

        // Sleep before the driver timeout and resume after both timeout and backoff.
        Computer.SelectedIndex = 4;
        Expect("已暂停自动回连", 1);
        await Press(FifteenMinutes);
        Expect("已暂停自动回连", 1);
        Computer.SelectedIndex = 0;
        Expect("等待驱动回应 · 00:10", 2);
        await Press(Restart);
        Target.SelectedIndex = 1;
        Expect("自动回连已关闭", 0);
        return checkedStates;
    }
}
