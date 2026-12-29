using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Mica.Transfer;
using static Mica.Brightness.TransferWindow;

namespace Mica.Brightness;

internal sealed partial class TransferTray : IAsyncDisposable
{
    readonly string alias;
    readonly bool isolated;
    readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(2) };
    Identity? identity;
    internal Node? Endpoint { get; private set; }
    internal readonly TransferWindow View;
    readonly Func<string[]?> pickFiles;
    readonly Func<string?> pickFolder;
    CancellationTokenSource? sending;
    bool receiving, locked, changing;
    Action? maskRequest;
    string[]? selection;
    Item[] files = [];
    string? folder;
    Meter? latest;
    string context = "";
    long lastTick;
    bool Busy => sending != null || receiving;

    internal TransferTray(string alias, Identity? testIdentity = null, Func<string[]?>? select = null, Func<string?>? directory = null)
    {
        this.alias = alias;
        isolated = testIdentity != null;
        identity = testIdentity;
        View = new TransferWindow(alias);
        View.Dismiss = Cancel;
        pickFiles = select ?? (() =>
        {
            var dialog = new OpenFileDialog { Multiselect = true, Title = "用 Mica 发送" };
            return dialog.ShowDialog(View) == true ? dialog.FileNames : null;
        });
        pickFolder = directory ?? (() =>
        {
            var dialog = new OpenFolderDialog { Title = "选接收目录" };
            return dialog.ShowDialog(View) == true ? dialog.FolderName : null;
        });
        refresh.Tick += (_,_) =>
        {
            if (selection != null && !Busy && View.IsVisible && View.ContextLine.Text == "本地网络")
                Devices();
        };
        if (!isolated) SystemEvents.SessionSwitch += SessionChanged;
    }

    void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            View.Dispatcher.InvokeAsync(() => SetLocked(e.Reason == SessionSwitchReason.SessionLock));
    }

    internal void SetLocked(bool value)
    {
        locked = value;
        if (maskRequest != null) maskRequest();
        else if (value) { Cancel(); View.Hide(); }
    }

    void Cancel()
    {
        sending?.Cancel();
        if (receiving) Endpoint?.Abort();
        selection = null;
        refresh.Stop();
    }

    public void Open()
    {
        if (locked || View.Exiting) return;
        if (!Busy && !changing) Home();
        App.ShowTrayWindow(View);
    }

    void Home()
    {
        selection = null;
        refresh.Stop();
        if (Endpoint == null)
        {
            View.Page(true,"本机身份","接收已关闭",identity == null
                ? "本机停止发现和接收。两端不会同步剪贴板。" : "只能看到设备名称和识别码。");
            View.Row(alias,identity == null ? "发现与接收已关闭" : $"设备码 {identity.Fingerprint[..4]}","\uE770");
            View.ActionButton("打开接收", () => Switch(true), true);
        }
        else
        {
            View.Page(true,"本机身份","允许被发现","只能看到设备名称和识别码。");
            View.Row(alias,$"设备码 {Endpoint.Self.Code}","\uE770");
            View.ActionButton("接收设置", Settings);

        }
    }

    async void Switch(bool enable)
    {
        if (changing || Busy) return;
        changing = true;
        View.Actions.IsEnabled = false;
        try
        {
            if (enable)
            {
                identity ??= await Identity.OpenAsync(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YuukiAS.Mica","transfer"));
                var node = new Node(identity, alias, isolated);
                node.Verify = (peer, code, token) => View.Dispatcher.InvokeAsync(() =>
                    Verify(peer, code, token, true)).Task.Unwrap();
                node.ConfirmSend = (peer, code, token) => View.Dispatcher.InvokeAsync(() =>
                    Verify(peer, code, token, false)).Task.Unwrap();
                node.Accept = (offer, token) => View.Dispatcher.InvokeAsync(() => Request(offer, token)).Task.Unwrap();
                node.CheckingDestination += () => View.Dispatcher.InvokeAsync(() =>
                {
                    if (sending != null && latest == null && !locked) View.Detail.Text = "对方正在检查接收位置。";
                });
                node.Receiving += m => Progress(m,true);
                node.Finished += names => View.Dispatcher.InvokeAsync(() =>
                {
                    if (!receiving || Endpoint != node) return;
                    maskRequest = null;
                    receiving = false;
                    if (names != null)
                    {
                        files = files.Zip(names, (f,n) => f with { FileName = n }).ToArray();
                        Complete(true);
                    }
                    else if (View.Heading.Text != "号码不匹配") Failed(true);
                });
                try { await node.StartAsync(); }
                catch { await node.DisposeAsync(); throw; }
                if (View.Exiting) { await node.DisposeAsync(); return; }
                Endpoint = node;
            }
            else if (Endpoint != null)
            {
                var node = Endpoint;
                Endpoint = null;
                await node.DisposeAsync();
            }
            Home();
        }
        catch (Exception) { Failed(false); }
        finally { View.Actions.IsEnabled = true; changing = false; }
    }

    void Settings()
    {
        View.Page(true,"接收设置","管理可信设备","撤销后，下次连接需要重新核对身份。");
        foreach (var entry in identity!.Trusted.Where(pair => pair.Key.Length == 64))
            View.Row(entry.Value, $"已信任　设备码 {entry.Key[..4]}", "撤销信任", () =>
            {
                try { identity.Forget(entry.Key); Settings(); }
                catch (Exception) { Failed(false); }
            });
        foreach (var peer in Endpoint!.Nearby)
            View.Row(peer.Info.Alias, $"设备码 {peer.Info.Code}", "兼容说明", () =>
            {
                context = $"接收自 {peer.Info.Alias}";
                Compatibility(peer, true);
            });
        View.ActionButton("用 Mica 发送",Pick);
        View.ActionButton("关闭发现与接收", () => Switch(false));
        View.ActionButton("完成", Home, true);
    }

    void Pick()
    {
        var paths = pickFiles();
        if (paths == null || Busy) return;
        selection = paths;
        Devices();
        refresh.Start();
    }

    string? rendered;
    void Devices()
    {
        var peers = Endpoint!.Nearby;
        string key = string.Join(",", peers.Select(p => p.ToString()));
        if (View.ContextLine.Text == "本地网络" && key == rendered) return;
        rendered = key;
        bool empty = peers.Length == 0;
        View.Page(false,"本地网络",empty ? "未发现附近设备" : "选择接收设备",empty
            ? "确认两端连接到同一局域网，并打开接收。" : "核对设备名称和识别码。此时对方看不到所选文件。");
        if (empty) View.Row("接收设备不可见","请在对方设备上打开互传。","\uE701");
        foreach (var peer in peers)
            View.Row(peer.Info.Alias,$"设备码 {peer.Info.Code}",click: () => Choose(peer), device:true);
        View.ActionButton("取消",Home);
        View.ActionButton(empty ? "重新检测" : "区分同名设备", () =>
        {
            rendered = null;
            Devices();
            if (!empty) View.Detail.Text = "核对设备名称和识别码。";
        },empty);
    }

    void Choose(Peer peer)
    {
        refresh.Stop();
        context = $"发送至 {peer.Info.Alias}";
        if (peer.Info.Mica != 1) { Compatibility(peer); return; }
        View.Page(false,context,"确认发送","只发送此清单。");
        try
        {
            files = selection!.Select(p => new FileInfo(p)).Select(f =>
                new Item("",f.Name,f.Length,"","")).ToArray();
            View.Files(files);
            View.ActionButton("取消", Home);
            View.ActionButton("兼容说明", () => Compatibility(peer));
            View.ActionButton("确认发送", () => Send(peer),true);
        }
        catch (Exception) { Failed(false); }
    }

    void Compatibility(Peer peer, bool incoming = false)
    {
        View.Page(incoming,context,"兼容模式","仅手动切换。对方可能不支持相同的设备核验和目录能力。");
        View.Row("LocalSend 兼容模式","版本和类型需双方确认","待验证");
        View.Row("隐私差异","身份保障不明确时停止发送。","\uEA18");
        View.ActionButton("保留直传", () => { if (incoming) Home(); else { Devices(); refresh.Start(); } });
        View.ActionButton("检查兼容性", async () =>
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try
            {
                var info = await Endpoint!.CheckAsync(peer, limit.Token);
                if (Busy || View.Heading.Text != "兼容模式") return;
                if (info.Mica == 1 && incoming) Home();
                else if (info.Mica == 1) Choose(new(info,peer.Address));
                else View.Detail.Text = "身份保障不明确时停止发送。";
            }
            catch (Exception) { if (!Busy && View.Heading.Text == "兼容模式") Failed(false); }
        },true);
    }

    async void Send(Peer peer)
    {
        if (Busy || selection == null) return;
        var paths = selection;
        var node = Endpoint!;
        using var cancel = sending = new CancellationTokenSource();
        node.ReceivingEnabled = false;
        folder = null;
        latest = null;
        View.Page(false,context,"等待接收","双方确认前隐藏文件名和内容。");
        View.ActionButton("取消传输", Cancel);
        try
        {
            await Task.Run(() => node.SendAsync(peer, paths, m => Progress(m,false), cancel.Token));
            Complete(false);
        }
        catch (Exception e)
        {
            if (View.Heading.Text != "号码不匹配")
                Failed(cancel.IsCancellationRequested || e is OperationCanceledException);
        }
        finally
        {
            node.ReceivingEnabled = true;
            selection = null;
            sending = null;
        }
    }

    void Failed(bool cancelled)
    {
        View.Page(true,context,cancelled ? "已取消" : "连接已中断",
            cancelled ? "已停止本次任务。未完成的文件不标为成功。" : "未完成。重新发送将从头开始。");
        View.ActionButton("返回",Home,true);
    }

    public async ValueTask DisposeAsync()
    {
        if (!isolated) SystemEvents.SessionSwitch -= SessionChanged;
        maskRequest = null;
        Cancel();
        View.Exiting = true;
        View.Close();
        // WPF OnExit waits synchronously. Start the host shutdown itself
        // off-dispatcher, not just the continuation after it completes.
        var node = Endpoint;
        Endpoint = null;
        try
        {
            if (node != null)
                await Task.Run(() => node.DisposeAsync().AsTask()).ConfigureAwait(false);
        }
        finally { identity?.Dispose(); }
    }
}
