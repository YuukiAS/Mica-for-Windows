using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Mica.Transfer;

public partial class TransferWindow : Window
{
    readonly Inbox inbox = new();
    readonly Receiver receiver;
    readonly Parcel[] items = Samples.Batch();
    readonly CheckBox[] boxes;
    Sender? sender;
    Receipt? receipt;
    bool closed, stopping, accepting;
    string title = "演练已关闭";
    string hint = "开启后选择方向，再发起发送。接收方确认前不传输文件内容。";
    int progress;

    public TransferWindow()
    {
        InitializeComponent();
        boxes = [East, West, Series];
        receiver = new(inbox, 65);
        receiver.Changed += Render;
        EastSize.Text = SizeOf(items[0].Metadata.Size);
        WestSize.Text = SizeOf(items[1].Metadata.Size);
        SeriesSize.Text = SizeOf(items[2].Metadata.Size);
        foreach (var box in boxes)
        {
            box.Checked += (_, _) => Render();
            box.Unchecked += (_, _) => Render();
        }
        EnabledToggle.Checked += (_, _) => Ready();
        EnabledToggle.Unchecked += async (_, _) =>
        {
            if (sender != null) await StopAsync();
            else Render();
        };
        Direction.SelectionChanged += (_, _) => Ready();
        Send.Click += async (_, _) => await BeginAsync();
        Accept.Click += (_, _) => Decide(true);
        Reject.Click += (_, _) => Decide(false);
        Cancel.Click += async (_, _) => await StopAsync();
        Inspect.Click += (_, _) => InspectFiles();
        Closed += (_, _) =>
        {
            closed = true;
            receiver.Shutdown();
            sender?.Dispose();
        };
        Render();
    }

    static string SizeOf(int n) => n < 1024 ? $"{n} B" : $"{n / 1024.0:0.0} KiB";
    Peer Source => Direction.SelectedIndex switch { 0 => Samples.Desktop, 1 => Samples.Phone, _ => Samples.Unknown };
    string Destination => Direction.SelectedIndex == 0 ? "我的手机" : "演练电脑";

    void Ready()
    {
        receipt = null;
        progress = 0;
        Contents.Visibility = Visibility.Collapsed;
        (title, hint) = Source.Paired
            ? ("准备发送", "先发送文件清单。接收方可以选择部分文件，也可以拒绝。")
            : ("未配对的同名设备", "名称相同不能证明身份。发起请求后，接收方将拒绝这台模拟设备。");
        Render();
    }

    string[] Chosen() => items.Where((_, i) => boxes[i].IsChecked == true).Select(p => p.Metadata.Id).ToArray();

    async Task BeginAsync()
    {
        if (sender != null || EnabledToggle.IsChecked != true) return;
        foreach (var box in boxes) box.IsChecked = true;
        Ready();
        var job = new Sender(receiver, Source);
        sender = job;
        (title, hint) = ("正在发送清单", "尚未发送文件内容。");
        Render();
        try
        {
            var outcome = await job.SendAsync(items, BreakStream.IsChecked == true);
            if (closed) return;
            receipt = outcome.Receipt;
            (title, hint) = outcome.Code switch
            {
                200 when receipt != null => ($"已接收 {receipt.Names.Length} 个文件",
                    $"已保存到「{Path.GetFileName(receipt.Folder)}」。已有同名批次保持原样。"),
                0 => ("已取消发送", "本次没有保存文件，可以重新发起发送。"),
                403 when !Source.Paired => ("已拒绝同名陌生设备", "未通过模拟身份核对，没有接收文件内容。"),
                403 => ("接收方已拒绝", "仅收到了文件清单，没有传输文件内容。"),
                400 => ("传输未完成", "内容长度与清单不符，整批未保存。可关闭中断模拟后重试。"),
                _ => ("无法完成接收", "本次未发布文件。请检查演练目录后重试。")
            };
            progress = receipt != null ? 100 : 0;
        }
        catch (Exception) when (closed) { }
        catch (Exception)
        {
            receiver.Shutdown();
            (title, hint) = ("收发异常", "请重新发起演练。");
            progress = 0;
        }
        finally
        {
            if (receiver.Busy) receiver.Shutdown();
            job.Dispose();
            sender = null;
            stopping = accepting = false;
            Render();
        }
    }

    void Decide(bool yes)
    {
        if (sender == null || !receiver.Waiting) return;
        string[] files = yes ? Chosen() : [];
        if (yes && files.Length == 0) return;
        accepting = true;
        receiver.Decide(files);
    }

    async Task StopAsync()
    {
        if (sender == null || stopping) return;
        stopping = true;
        Render();
        try { await sender.CancelAsync(); }
        catch (ObjectDisposedException) when (closed || sender == null) { }
        catch (OperationCanceledException) when (closed || sender == null) { }
    }

    void Render()
    {
        if (closed) return;
        bool on = EnabledToggle.IsChecked == true;
        bool running = sender != null;
        bool pending = running && receiver.Waiting && !stopping;
        bool moving = running && accepting && receiver.Expected > 0 && receiver.Busy;
        Direction.IsEnabled = Send.IsEnabled = BreakStream.IsEnabled = on && !running;
        Cancel.IsEnabled = running && !stopping && (pending || moving);
        Reject.IsEnabled = pending;
        foreach (var box in boxes) box.IsEnabled = pending;
        Accept.IsEnabled = pending && Chosen().Length != 0;
        Inspect.IsEnabled = receipt != null && !running;
        Pairing.Text = Source.Paired ? "已配对样例 · 每次接收前都要确认" : "同名但未配对 · 不允许接收";
        Review.Text = $"{Destination} · 接收清单";
        Selection.Text = $"已选 {Chosen().Length} / {items.Length} 项";
        string status = title, detail = hint;
        if (!on) (status, detail) = ("演练已关闭", "不再接收新请求。之前保存的演练文件保持原样。");
        else if (stopping) (status, detail) = ("正在取消", "正在停止传输。");
        else if (pending) (status, detail) = ("等待接收方确认", "只发送了清单。请勾选需要接收的文件，再点「接收所选」。");
        else if (moving) (status, detail) = ("正在传输", "全部所选文件收齐后才会保存。取消会放弃整批。");
        TitleText.Text = status;
        Hint.Text = detail;
        Meter.Value = moving ? 100.0 * receiver.Received / receiver.Expected : progress;
        Counter.Text = moving ? $"{SizeOf(receiver.Received)} / {SizeOf(receiver.Expected)}" :
            receipt == null ? "" : "接收完成";
    }

    void InspectFiles()
    {
        if (receipt == null) return;
        try
        {
            if (File.GetAttributes(receipt.Folder).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(inbox.Root).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            var rows = new List<string>();
            foreach (string leaf in receipt.Names)
            {
                string path = Path.Combine(receipt.Folder, leaf);
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                using var file = File.OpenRead(path);
                using var reader = new StreamReader(file);
                rows.Add($"{leaf}   ·   {reader.ReadLine()?.TrimStart('#', ' ')}   ·   {SizeOf((int)file.Length)}");
            }
            Contents.Text = string.Join(Environment.NewLine, rows);
            Contents.Visibility = Visibility.Visible;
            Viewport.ScrollToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Hint.Text = "无法重新打开该批次，请检查演练文件是否仍在。";
        }
    }
}
