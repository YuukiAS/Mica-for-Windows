using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Mica.Transfer;

public partial class TransferWindow : Window
{
    readonly Inbox inbox = new();
    readonly Receiver receiver;
    readonly Parcel[] items;
    readonly Dictionary<string, CheckBox> boxes = new();
    Offer? shown;
    Sender? sender;
    Receipt? receipt;
    bool closed, stopping, accepting;
    string title = "演练已关闭";
    string hint = "开启后选择方向，再发起发送。接收方确认前不传输文件内容。";
    int progress;

    public TransferWindow() : this(Samples.Batch(), 65) { }

    internal TransferWindow(Parcel[] fixtures, int delayMs)
    {
        InitializeComponent();
        items = fixtures;
        receiver = new(inbox, delayMs);
        receiver.Changed += Render;
        ShowFiles(items.Select(p => p.Metadata));
        EnabledToggle.Checked += (_, _) => Ready();
        EnabledToggle.Unchecked += async (_, _) =>
        {
            Contents.Text = "";
            Contents.Visibility = Visibility.Collapsed;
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

    void ShowFiles(IEnumerable<Item> entries)
    {
        FileRows.Children.Clear();
        boxes.Clear();
        foreach (Item file in entries)
        {
            var row = new DockPanel { Margin = new Thickness(0, boxes.Count == 0 ? 0 : 6, 0, 0) };
            var size = new TextBlock
            {
                Text = SizeOf(file.Size), Style = (Style)FindResource("Sub"), VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            // Only our fixture knows these friendly disambiguators.
            string suffix = file.Id switch { "east" => "     ·    东侧", "west" => "     ·    西侧", _ => "" };
            var box = new CheckBox { Content = file.FileName + suffix, IsChecked = true };
            box.Checked += (_, _) => Render();
            box.Unchecked += (_, _) => Render();
            boxes.Add(file.Id, box);
            row.Children.Add(box);
            FileRows.Children.Add(row);
        }
    }

    static string SizeOf(long n) => n < 1024 ? $"{n} B" : $"{n / 1024.0:0.0} KiB";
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

    string[] Chosen() => boxes.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToArray();

    async Task BeginAsync()
    {
        if (sender != null || EnabledToggle.IsChecked != true) return;
        shown = null;
        ShowFiles(items.Select(p => p.Metadata));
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
                408 => ("接收会话超时", "长时间没有传输进度，已放弃本批次。"),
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
        accepting = yes;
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
        if (receiver.Pending is { } incoming && !ReferenceEquals(incoming, shown))
        {
            shown = incoming;
            ShowFiles(incoming.Files.Values);
        }
        bool moving = running && accepting && receiver.Busy && !receiver.Waiting;
        Direction.IsEnabled = Send.IsEnabled = BreakStream.IsEnabled = on && !running;
        Cancel.IsEnabled = running && !stopping && (pending || moving);
        Reject.IsEnabled = pending;
        foreach (var box in boxes.Values) box.IsEnabled = pending;
        Accept.IsEnabled = pending && Chosen().Length != 0;
        Inspect.IsEnabled = on && receipt != null && !running;
        Pairing.Text = Source.Paired ? "已配对样例 · 每次接收前都要确认" : "同名但未配对 · 不允许接收";
        Review.Text = $"{Destination} · 接收清单";
        Selection.Text = $"已选 {Chosen().Length} / {boxes.Count} 项";
        string status = title, detail = hint;
        if (!on) (status, detail) = ("演练已关闭", "不再接收新请求。之前保存的演练文件保持原样。");
        else if (stopping) (status, detail) = ("正在取消", "正在停止传输。");
        else if (pending) (status, detail) = ("等待接收方确认", "只发送了清单。请勾选需要接收的文件，再点「接收所选」。");
        else if (moving) (status, detail) = ("正在传输", "全部所选文件收齐后才会保存。取消会放弃整批。");
        TitleText.Text = status;
        Hint.Text = detail;
        Meter.Value = !on ? 0 : moving && receiver.Expected > 0 ? 100.0 * receiver.Received / receiver.Expected : progress;
        Counter.Text = !on ? "" : moving ? $"{SizeOf(receiver.Received)} / {SizeOf(receiver.Expected)}" :
            receipt == null ? "" : "接收完成";
    }

    internal static string Preview(Stream stream)
    {
        // One bounded read, including files with no line break or a huge first line.
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true, 1024, leaveOpen: true);
        Span<char> buffer = stackalloc char[257];
        int count = reader.Read(buffer);
        ReadOnlySpan<char> text = buffer[..count];
        int end = text.IndexOfAny('\r', '\n');
        if (end >= 0) text = text[..end];
        if (text.Contains('\0') || text.Contains('\uFFFD')) return "二进制内容";
        bool cut = text.Length > 256;
        if (cut) text = text[..255];
        if (!text.IsEmpty && char.IsHighSurrogate(text[^1])) text = text[..^1];
        return text.ToString().TrimStart('#', ' ') + (cut ? "…" : "");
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
                rows.Add($"{leaf}   ·   {Preview(file)}   ·   {SizeOf(file.Length)}");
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
