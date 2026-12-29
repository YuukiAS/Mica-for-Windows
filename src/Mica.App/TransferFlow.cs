using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Mica.Transfer;
using static Mica.Brightness.TransferWindow;

namespace Mica.Brightness;

internal sealed partial class TransferTray
{
    async Task<bool> Verify(Device peer, string code, CancellationToken token, bool incoming)
    {
        if (locked || View.Exiting || token.IsCancellationRequested || incoming && (Busy || changing)) return false;
        if (incoming)
        {
            receiving = true;
            latest = null;
            folder = null;
            selection = null;
            refresh.Stop();
            context = $"接收自 {peer.Alias}";
            if (!isolated)
            {
                View.WindowStartupLocation = WindowStartupLocation.Manual;
                var area = SystemParameters.WorkArea;
                View.Left = Math.Max(area.Left, area.Right - View.Width - 16);
                View.Top = Math.Max(area.Top, area.Bottom - View.Height - 16);
                View.Topmost = true;
            }
            View.Show();
        }
        bool known = identity!.Trusted.ContainsKey(peer.Fingerprint);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Confirm(bool remember)
        {
            if (token.IsCancellationRequested || locked) return;
            if (remember)
            {
                try { identity.Remember(peer); }
                catch (Exception) { answer.TrySetResult(false); return; }
            }
            View.Page(incoming,context,"等待接收","身份已核对，等待对方确认。");
            if (!incoming) View.Files(files);
            View.ActionButton("取消传输",Cancel);
            answer.TrySetResult(true);
        }
        void Trust()
        {
            View.Page(incoming,"接收设置","信任这台设备？","信任仅对这台设备有效。自动接收默认关闭。");
            View.Row(peer.Alias,$"未信任　设备码 {peer.Code}");
            View.ActionButton("取消",Once);
            View.ActionButton("确认信任",() => Confirm(true),true);
        }
        void Once()
        {
            View.Page(incoming,context,"身份已核对","允许本次连接不会自动信任设备。");
            View.Row(peer.Alias,"仅对本次连接有效");
            View.ActionButton("取消",Cancel);
            View.ActionButton("信任设置",Trust);
            View.ActionButton("仅此次允许",() => Confirm(false),true);
        }
        {
            View.Page(incoming,context,"核对身份",known
                ? "已信任。请核对两台设备上的号码。" : "请核对两台设备上的号码。");
            View.Number(code);
            View.ActionButton("不匹配", () =>
            {
                View.Page(incoming,context,"号码不匹配","此次连接已退出，没有发送任何内容。");
                View.ActionButton("重新选择设备",Home,true);
                answer.TrySetResult(false);
            });
            View.ActionButton("号码一致",known ? () => Confirm(false) : Once,true);
        }
        return await answer.Task.WaitAsync(token);
    }

    Task<Destination?> Request(Offer offer, CancellationToken token)
    {
        if (locked || !receiving || token.IsCancellationRequested) return Task.FromResult<Destination?>(null);
        var decision = new TaskCompletionSource<Destination?>(TaskCreationOptions.RunContinuationsAsynchronously);
        files = offer.Files.Values.ToArray();
        long total = files.Sum(f => f.Size);
        void Reject() => decision.TrySetResult(null);
        void ChooseFolder()
        {
            Endpoint!.ChoosingFolder();
            maskRequest = null;
            var path = pickFolder();
            if (path == null || token.IsCancellationRequested || locked) return;
            folder = path;
            try
            {
                var space = Inbox.Available(path);
                if (space < total)
                {
                    View.Page(true,context,"可用空间不足",$"需要 {Size(total)}，目前仅剩 {Size(space)}。尚未写入。");
                    View.Row(path,$"可用 {Size(space)}","\uE8B7");
                    View.ActionButton("拒绝",Reject);
                    View.ActionButton("更换目录",ChooseFolder,true);
                    return;
                }
                var keep = new Destination(path, new HashSet<string>());
                var plan = new Inbox(offer, keep);
                var names = plan.Names;
                plan.Dispose();
                var replace = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Resolve(int start)
                {
                    int i = start;
                    while (i < files.Length && files[i].FileName == names[i]) i++;
                    if (i == files.Length)
                    {
                        decision.TrySetResult(new(path,replace));
                        return;
                    }
                    string name = files[i].FileName;
                    View.Page(true,context,"存在同名文件",$"已有{name}，保留两份可以避免覆盖。");
                    View.Row(path,$"可用 {Size(space)}","\uE8B7");
                    View.ActionButton("拒绝",Reject);
                    string existing = Path.Combine(path,name);
                    bool canReplace = File.Exists(existing) && files.Count(f =>
                        string.Equals(f.FileName,name,StringComparison.OrdinalIgnoreCase)) == 1;
                    if (canReplace)
                        View.Row(names[i],"保留原文件","新名称", () =>
                        {
                            var save = new SaveFileDialog { FileName = name, InitialDirectory = path,
                                OverwritePrompt = true, AddExtension = false, Title = "覆盖" };
                            if (save.ShowDialog(View) == true && !token.IsCancellationRequested &&
                                string.Equals(save.FileName,existing,StringComparison.OrdinalIgnoreCase))
                            {
                                replace.Add(name);
                                Resolve(i+1);
                            }
                        }, action: $"覆盖 {name}");
                    else View.Row(names[i],"保留原文件","新名称");
                    View.ActionButton("保留两份",() => Resolve(i+1),true);
                }
                Resolve(0);
            }
            catch (Exception) { Reject(); }
        }

        void Reveal()
        {
            if (locked || token.IsCancellationRequested) return;
            View.Page(true,context,$"允许接收 {files.Length} 项？",$"{files.Length} 项，共 {Size(total)}。仅保存到所选目录。");
            View.Files(files);
            View.ActionButton("拒绝",Reject);
            View.ActionButton("选接收目录",ChooseFolder,true);
        }
        maskRequest = () =>
        {
            View.Page(true,context,"托盘收到请求",locked
                ? "设备已锁定。解锁并核对后可查看内容。" : "核对后可查看内容。");
            View.Row("已隐藏内容","本次局域网请求","\uE72E");
            View.ActionButton("拒绝",Reject);
            View.ActionButton(locked ? "解锁后查看" : "查看内容",Reveal,true).IsEnabled = !locked;
        };
        maskRequest();
        View.Show();
        return decision.Task.WaitAsync(token);
    }

    void Progress(Meter m, bool incoming)
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref lastTick) < 60 && m.Bytes < m.Total) return;
        Interlocked.Exchange(ref lastTick,now);
        View.Dispatcher.InvokeAsync(() =>
        {
            if (locked || View.Exiting || (incoming ? !receiving : sending == null)) return;
            if (latest == null)
            {
                View.Page(incoming,context,"正在传输","");
                View.Files(files);
                View.ActionButton("取消传输",Cancel);
            }
            latest = m;
            View.UpdateMeter(m,false,null);
        });
    }

    void Complete(bool incoming)
    {
        var total = files.Sum(f => f.Size);
        View.Page(incoming,context,"传输完成",$"{files.Length} 项文件，共 {Size(total)}");
        View.Files(files);
        View.UpdateMeter(latest ?? new(total,total,TimeSpan.Zero),true,folder);
        if (incoming) View.ActionButton("打开目录", () =>
        {
            try
            {
                Inbox.Available(folder!);
                Process.Start(new ProcessStartInfo(folder!) { UseShellExecute = true });
                View.Heading.Text = "已打开目录";
            }
            catch (Exception) { View.Detail.Text = "接收位置不可用。"; }
        },true);
        else View.ActionButton("重新选择设备",Home,true);
    }
}
