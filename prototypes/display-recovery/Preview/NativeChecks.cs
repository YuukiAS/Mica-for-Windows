using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static Mica.Displays.Library;

namespace Mica.Displays;

public partial class PreviewWindow
{
    // Exercise the real controls without activating a window or touching the desktop.
    internal async Task<int> VerifyAsync(string output)
    {
        new WindowInteropHelper(this).EnsureHandle();
        var size = new Size(754, 620);
        Surface.Measure(size);
        Surface.Arrange(new Rect(size));
        Surface.UpdateLayout();
        int checks = 0;
        var left = Screen(Portable)!;
        var right = Screen(Laptop)!;

        void Check(string expected, int writes, bool extra = true)
        {
            if (IsVisible || Summary.Text != expected || WriteCount.Text != $"累计写入 {writes} 次" || !extra)
                throw new InvalidOperationException($"Expected {expected} ({writes}) at step {checks + 1}, got {Summary.Text}, {WriteCount.Text}.");
            checks++;
        }

        async Task Press(Button button)
        {
            if (!button.IsEnabled)
                throw new InvalidOperationException($"Control {button.Name} is disabled.");
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }

        async Task SetToggle(ToggleButton control, bool desired)
        {
            if (!control.IsEnabled || control.IsChecked == desired)
                throw new InvalidOperationException($"Cannot toggle {control.Name} to {desired}.");
            var peer = new ToggleButtonAutomationPeer(control);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (control.IsChecked != desired)
                throw new InvalidOperationException($"{control.Name} did not toggle to {desired}.");
        }

        async Task Capture(string name)
        {
            await Task.Delay(400);
            Surface.UpdateLayout();
            if (IsVisible || Viewport.ExtentHeight > Viewport.ViewportHeight + 1)
                throw new InvalidOperationException($"Clipped viewport {Viewport.ExtentHeight}/{Viewport.ViewportHeight}.");
            var target = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2,
                192, 192, PixelFormats.Pbgra32);
            target.Render(Surface);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(target));
            using var stream = File.Open(Path.Combine(output, name), FileMode.CreateNew);
            png.Save(stream);
        }

        Check("尚未应用方案", 0, !Restore.IsEnabled && !LockToggle.IsEnabled);
        await Press(Apply);
        Check("两屏均符合方案", 2, LockToggle.IsChecked == false && !Apply.IsEnabled &&
            PortableCard.Red.Text == "-10 / -10" && LaptopCard.Blue.Text == "-18 / -18");
        await SetToggle(LockToggle, true);
        Check("两屏调色已锁定", 2);
        await Press(Renumber);
        Check("两屏调色已锁定", 2, PortableCard.Connection.Text.Contains("显示器 1") &&
            LaptopCard.Connection.Text.Contains("显示器 2"));
        var unchanged = Screen(Portable);
        await Press(LaptopCard.Change);
        Check("仅恢复了右屏调色", 3, LaptopCard.Scale.Text == "225%");
        await Press(LaptopCard.Change);
        Check("仅恢复了右屏调色", 4, Screen(Portable) == unchanged && LaptopCard.Scale.Text == "250%" &&
            LaptopCard.Backlight.Text == "58%" && PortableCard.Scale.Text == "225%");
        await Capture("repaired.png");

        await Press(PortableCard.ResetTone);
        Check("仅恢复了左屏调色", 5);
        await Press(PortableCard.Change);
        Check("左屏暂停调色", 5, !PortableCard.ResetTone.IsEnabled);
        await Press(Restore);
        Check("左屏待还原", 6, !LockToggle.IsEnabled && LockToggle.IsChecked == false &&
            !Apply.IsEnabled && LaptopCard.Gamma.Text == "0.98" && PortableCard.Gamma.Text == "—");
        await Capture("pending.png");
        await Press(PortableCard.Change);
        Check("已还原两屏原色", 7, Apply.IsEnabled && Screen(Portable)!.Color == left.Color &&
            Screen(Laptop)!.Color == right.Color && PortableCard.Gamma.Text == "1.04");

        await SetToggle(Fault, true);
        await Press(Apply);
        Check("写入或回读异常，已回滚", 11, !Restore.IsEnabled && Screen(Portable)!.Color == left.Color &&
            Screen(Laptop)!.Color == right.Color && Fault.IsChecked == false);
        await Capture("rollback.png");

        await SetToggle(Hdr, true);
        await Press(Apply);
        Check("未应用方案", 11, !LaptopCard.ResetTone.IsEnabled && LaptopCard.Gamma.Text == "—");
        await SetToggle(Hdr, false);
        await Press(Apply);
        Check("两屏均符合方案", 13);
        await Press(PortableCard.ResetTone);
        Check("未开启调色锁定", 13, PortableCard.State.Text == "已偏离");
        await SetToggle(LockToggle, true);
        Check("仅恢复了左屏调色", 14);
        await Press(Wake);
        Check("已恢复两屏调色", 16);
        await SetToggle(Hdr, true);
        Check("右屏暂停调色", 16);
        await Press(Restore);
        Check("右屏待还原", 17, !Apply.IsEnabled && Restore.IsEnabled);
        await SetToggle(Hdr, false);
        Check("已还原两屏原色", 18, Screen(Portable)!.Color == left.Color && Screen(Laptop)!.Color == right.Color);

        await Press(PortableCard.Change);
        Check("尚未应用方案", 18, !LockToggle.IsEnabled);
        await SetToggle(Hdr, true);
        Check("尚未应用方案", 18, !LockToggle.IsEnabled);
        await Press(Apply);
        Check("未应用方案", 18, Details.Text.Contains("左屏、右屏") && !Restore.IsEnabled);
        await Capture("blocked.png");
        await Press(PortableCard.Change);
        await SetToggle(Hdr, false);
        Check("尚未应用方案", 18, !Restore.IsEnabled);

        await Press(Apply);
        Check("两屏均符合方案", 20);
        await SetToggle(LockToggle, true);
        Check("两屏调色已锁定", 20);
        await Press(PortableCard.Change);
        Check("左屏暂停调色", 20);
        await Press(Wake);
        Check("已恢复右屏调色，左屏暂停", 21, !PortableCard.ResetTone.IsEnabled && LaptopCard.Blue.Text == "-18 / -18");
        await Capture("mixed.png");
        await Press(PortableCard.Change);
        await SetToggle(Hdr, true);
        await Press(Wake);
        Check("已恢复左屏调色，右屏暂停", 22, !LaptopCard.ResetTone.IsEnabled && PortableCard.Red.Text == "-10 / -10");
        await SetToggle(LockToggle, false);
        Check("未开启调色锁定", 22);
        await SetToggle(Hdr, false);
        await Press(Restore);
        Check("已还原两屏原色", 24, Screen(Portable)!.Color == left.Color && Screen(Laptop)!.Color == right.Color);

        // Short off-screen layout only. Real cross-monitor DPI transitions need hardware.
        var shortSize = new Size(size.Width, 520);
        Surface.Measure(shortSize);
        Surface.Arrange(new Rect(shortSize));
        Surface.UpdateLayout();
        Viewport.ScrollToEnd();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Surface.UpdateLayout();
        var bottom = Details.TranslatePoint(new Point(0, Details.ActualHeight), Viewport);
        Check("已还原两屏原色", 24, Viewport.VerticalOffset > 0 && bottom.Y >= Details.ActualHeight &&
            bottom.Y <= Viewport.ViewportHeight);
        Viewport.ScrollToTop();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Surface.UpdateLayout();
        var top = LockToggle.TranslatePoint(new Point(), Viewport);
        Check("已还原两屏原色", 24, Viewport.VerticalOffset == 0 && top.Y >= 0 &&
            top.Y + LockToggle.ActualHeight <= Viewport.ViewportHeight);
        return checks;
    }
}
