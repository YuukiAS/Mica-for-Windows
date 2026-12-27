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

namespace Mica.Transfer;

public partial class TransferWindow
{
    CheckBox East => boxes["east"];
    CheckBox West => boxes["west"];
    CheckBox Series => boxes["series"];

    internal async Task<string> VerifyAsync(string output)
    {
        int protocol = await Checks.ProtocolAsync();
        new WindowInteropHelper(this).EnsureHandle();
        var size = new Size(700, 675);
        int count = 0;
        void Check(bool ok, string detail)
        {
            if (IsVisible || !ok) throw new CheckFailed($"WPF step {count + 1}: {detail}");
            count++;
        }
        async Task Layout()
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Surface.Measure(size);
            Surface.Arrange(new Rect(size));
            Surface.UpdateLayout();
        }
        async Task Press(Button button)
        {
            Check(button.IsEnabled, $"disabled button {button.Name}");
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            await Layout();
        }
        async Task Toggle(ToggleButton button)
        {
            Check(button.IsEnabled, $"disabled toggle {button.Name}");
            bool? before = button.IsChecked;
            ((IToggleProvider)new ToggleButtonAutomationPeer(button).GetPattern(PatternInterface.Toggle)).Toggle();
            await Layout();
            Check(button.IsChecked != before, "toggle did not change");
        }
        async Task Offer()
        {
            await Press(Send);
            await Checks.Until(() => receiver.Waiting, "review");
            Check(!Send.IsEnabled && !Direction.IsEnabled && Accept.IsEnabled && Cancel.IsEnabled &&
                  receiver.Received == 0 && receiver.Pending?.Files.Count == 3, "offer is metadata only");
        }
        async Task Finish(string expected)
        {
            await Checks.Until(() => sender == null, "finish");
            await Layout();
            Check(!receiver.Busy && TitleText.Text == expected, $"expected {expected}, got {TitleText.Text}");
        }
        async Task Capture(string file)
        {
            await Task.Delay(340);
            await Layout();
            Check(Viewport.ViewportHeight > 0, "hidden viewport");
            var bitmap = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(Surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Open(Path.Combine(output, file), FileMode.CreateNew);
            encoder.Save(stream);
        }

        await Layout();
        Check(!Send.IsEnabled && !inbox.Created && !Accept.IsEnabled, "off by default");
        await Toggle(EnabledToggle);
        await Offer();
        await Capture("review.png");
        Check(Viewport.ExtentHeight <= Viewport.ViewportHeight + 1, "review fits");
        await Toggle(East);
        await Toggle(West);
        await Toggle(Series);
        Check(!Accept.IsEnabled && Reject.IsEnabled && Selection.Text == "已选 0 / 3 项", "no selection");
        await Press(Reject);
        await Finish("接收方已拒绝");
        Check(!inbox.Created && !Inspect.IsEnabled, "no write on rejection");

        await Offer();
        await Press(Cancel);
        await Finish("已取消发送");
        Check(!inbox.Created && receiver.CancelCount == 0, "withdraw before ticket");
        Check(Direction.IsEnabled, "choose unpaired");
        Direction.SelectedIndex = 2;
        await Press(Send);
        await Finish("已拒绝同名陌生设备");
        Check(!inbox.Created && !Accept.IsEnabled, "no trust by alias");

        Direction.SelectedIndex = 1;
        await Offer();
        await Press(Accept);
        await Checks.Until(() => receiver.Received > 8192, "content started");
        await Capture("progress.png");
        Check(Meter.Value > 0 && Meter.Value < 100 && !inbox.Created, "ongoing transfer");
        await Press(Cancel);
        await Finish("已取消发送");
        Check(receiver.CancelCount == 1 && !inbox.Created && !Inspect.IsEnabled, "in-flight protocol cancel");

        await Offer();
        await Press(Accept);
        await Checks.Until(() => receiver.Received > 8192, "disable in flight");
        await Toggle(EnabledToggle);
        await Finish("演练已关闭");
        Check(receiver.CancelCount == 2 && !Send.IsEnabled && !inbox.Created, "off stops receipt");
        await Toggle(EnabledToggle);
        await Toggle(BreakStream);
        await Offer();
        await Press(Accept);
        await Finish("传输未完成");
        Check(!inbox.Created && !Inspect.IsEnabled, "short last file publishes nothing");
        await Toggle(BreakStream);

        await Offer();
        await Press(Accept);
        await Finish("已接收 3 个文件");
        Check(receipt is { Names.Length: 3 } && Meter.Value == 100 && Inspect.IsEnabled, "retry");
        var complete = receipt!;
        Check(Path.GetFileName(complete.Folder) == "观测资料 (2)" &&
            File.ReadAllText(Path.Combine(inbox.Root, "观测资料", "观测记录.md")).Contains("保留本文件"),
            "previous folder retained");
        Check(File.ReadAllText(Path.Combine(complete.Folder, "观测记录.md")).Contains("东侧观测点") &&
            File.ReadAllText(Path.Combine(complete.Folder, "观测记录 (2).md")).Contains("西侧观测点"), "both same-name notes");
        string[] rows = File.ReadAllLines(Path.Combine(complete.Folder, "光度曲线.csv"));
        Check(rows.Length == 20001 && rows[0] == "sample,light" && rows[^1].StartsWith("19999,"), "CSV readback");
        await Press(Inspect);
        Check(Contents.Visibility == Visibility.Visible && Contents.Text.Contains("西侧观测点"), "preview received files");
        await Capture("received.png");
        Check(Viewport.VerticalOffset == 0 && Viewport.ExtentHeight <= Viewport.ViewportHeight + 1,
            "full receipt fits at default size");

        Direction.SelectedIndex = 0;
        await Offer();
        await Toggle(Series);
        await Toggle(East);
        await Press(Accept);
        await Finish("已接收 1 个文件");
        Check(receipt is { Names.Length: 1 } && Path.GetFileName(receipt.Folder) == "观测资料 (3)" &&
            File.ReadAllText(Path.Combine(receipt.Folder, receipt.Names[0])).Contains("西侧观测点") &&
            Directory.GetFiles(receipt.Folder).Length == 1, "approved subset only");
        Check(Directory.GetDirectories(inbox.Root).Length == 3, "old and two receipts only");
        size = new Size(650, 400);
        await Layout();
        Viewport.ScrollToEnd();
        await Layout();
        Check(Viewport.VerticalOffset > 0 && Inspect.TranslatePoint(new Point(0, Inspect.ActualHeight), Viewport).Y
            <= Viewport.ViewportHeight, "small viewport scroll");
        await Toggle(EnabledToggle);
        Check(Meter.Value == 0 && Counter.Text == "" && Contents.Visibility == Visibility.Collapsed &&
            !Inspect.IsEnabled && !Send.IsEnabled, "off clears receipt status");
        var empty = new TransferWindow([new Parcel(new("empty", "空白.custom", 0, "application/octet-stream"), [])], 650);
        new WindowInteropHelper(empty).EnsureHandle();
        await Toggle(empty.EnabledToggle);
        await Press(empty.Send);
        await Checks.Until(() => empty.receiver.Waiting, "empty batch review");
        Check(empty.FileRows.Children.Count == 1 && empty.boxes.Count == 1 &&
            Equals(empty.boxes["empty"].Content, "空白.custom") && empty.Selection.Text == "已选 1 / 1 项",
            "arbitrary pending item rendered");
        await Press(empty.Accept);
        await Checks.Until(() => empty.receiver.Issued, "zero-byte ticket");
        Check(empty.Cancel.IsEnabled && empty.Meter.Value == 0 && empty.TitleText.Text == "正在传输", "empty transfer cancellable");
        await Press(empty.Cancel);
        await Checks.Until(() => empty.sender == null, "empty cancellation");
        Check(empty.TitleText.Text == "已取消发送" && !empty.inbox.Created && !empty.receiver.Busy,
            "cancel empty transfer before publish");
        empty.Close();

        var closing = new TransferWindow();
        new WindowInteropHelper(closing).EnsureHandle();
        await Toggle(closing.EnabledToggle);
        await Press(closing.Send);
        await Checks.Until(() => closing.receiver.Waiting, "second hidden window waiting");
        await Press(closing.Accept);
        await Checks.Until(() => closing.receiver.Received > 4096, "close during upload");
        Check(!closing.IsVisible && !closing.inbox.Created, "hidden, not published");
        closing.Close();
        await Checks.Until(() => closing.sender == null, "close drains upload");
        Check(closing.closed && !closing.inbox.Created && !closing.receiver.Busy, "closing cannot publish a late receipt");
        return $"{protocol} in-process protocol checks | {count} hidden WPF checks | no network";
    }
}
