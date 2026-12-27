using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Automation.Text;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Rectangle = System.Windows.Shapes.Rectangle;
using Microsoft.Win32;

namespace Mica.Reader;

public partial class ReaderWindow : Window
{
    readonly ReadingSession session = new();
    readonly Conversation[] chats = [Conversation.Reading(), Conversation.Long()];
    readonly Dictionary<TextBox, (Turn Turn, Canvas Layer)> fields = new();
    TextBox? selected;
    readonly CancellationTokenSource lifetime = new();
    bool busy;
    Exception? verificationError;
    int nativeRectangles;
    internal Func<string, string?>? ChooseFile;
    internal Func<int, bool>? ContinueWithoutMissing;
    internal Func<ExportScope, bool>? AllowPartial;

    public ReaderWindow()
    {
        InitializeComponent();
        Lock.Checked += (_, _) => { session.Enable(true); Refresh(); };
        Lock.Unchecked += (_, _) => { session.Enable(false); Refresh("已清除所有会话的高亮。"); };
        Chats.SelectionChanged += (_, _) =>
        {
            Scenario.IsEnabled = Chats.SelectedIndex == 0;
            if (!Scenario.IsEnabled && Scenario.SelectedIndex != 0) Scenario.SelectedIndex = 0;
            else ShowChat();
        };
        Scenario.SelectionChanged += (_, _) => ShowChat();
        Viewport.ScrollChanged += (_, _) => Paint();
        AddMark.Click += (_, _) => AddSelection();
        Undo.Click += (_, _) => { session.Undo(); Refresh(); };
        Regenerate.Click += (_, _) =>
        {
            var turns = session.Current.Turns;
            turns[1] = turns[1] with { Text = Regenerated };
            ShowChat();
        };
        SaveMd.Click += async (_, _) => await ExportAsync(false);
        SavePdf.Click += async (_, _) => await ExportAsync(true);
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            session.Enable(false);
        };
        ShowChat();
    }

    static SolidColorBrush Ink(string color) => new((Color)ColorConverter.ConvertFromString(color));

    void ShowChat()
    {
        selected = null;
        Thread.Children.Clear();
        fields.Clear();
        var source = chats[Chats.SelectedIndex];
        session.Switch(Scenario.SelectedIndex switch
        {
            1 => source with
            {
                Branch = "另一分支",
                Turns = source.Turns.Select(t => t.Id == 2
                    ? t with { Text = "另一分支的观察建议。先让眼睛适应黑暗。记下观测地点。" } : t).ToArray()
            },
            2 => source with { Turns = source.Turns.Where(t => t.Id != 2).ToArray() },
            3 => source with
            {
                Turns = source.Turns.Select(t => t.Id == 4
                    ? t with { Text = "还在生成这条回答…", Complete = false } : t).ToArray()
            },
            4 => source with { Expected = null },
            _ => source
        });
        foreach (var turn in session.Current.Turns)
        {
            var heading = new TextBlock
            {
                Text = turn.Label, FontSize = 13, FontWeight = FontWeights.SemiBold,
                Foreground = Ink(turn.Answer ? "#075FC6" : "#526175"), Margin = new Thickness(0, 0, 0, 6)
            };
            var layer = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            var box = new TextBox
            {
                Text = turn.Text, IsReadOnly = true, IsUndoEnabled = false, AcceptsReturn = true,
                IsInactiveSelectionHighlightEnabled = true,
                TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent,
                BorderThickness = new Thickness(), Padding = new Thickness(), FontSize = 16,
                Foreground = Ink("#172435"), FontFamily = new FontFamily("Microsoft YaHei UI"),
                Template = (ControlTemplate)FindResource("ReadingText")
            };
            TextBlock.SetLineHeight(box, 27);
            System.Windows.Automation.AutomationProperties.SetName(box, turn.Label);
            fields[box] = (turn, layer);
            box.GotKeyboardFocus += (_, _) => { selected = box; RefreshButtons(); };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectionLength > 0 || box == selected) selected = box;
                RefreshButtons();
            };
            box.SizeChanged += (_, _) => Paint();
            var grid = new Grid();
            grid.Children.Add(layer);
            grid.Children.Add(box);
            var body = new StackPanel();
            body.Children.Add(heading);
            body.Children.Add(grid);
            Thread.Children.Add(new Border
            {
                Child = body, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 6),
                Background = turn.Answer ? Brushes.White : Ink("#F0F5FC"), Padding = new Thickness(12, 9, 12, 11)
            });
        }
        Viewport.ScrollToTop();
        Refresh();
    }

    void AddSelection()
    {
        // UIA provider for this fixture's own text box. Never enumerate external windows.
        if (selected is not { } box || !fields.TryGetValue(box, out var field)) return;
        if (new TextBoxAutomationPeer(box).GetPattern(PatternInterface.Text) is not ITextProvider provider ||
            provider.GetSelection() is not [var range])
        {
            Refresh("无法读取唯一选区，未添加高亮。");
            return;
        }
        var prefix = provider.DocumentRange.Clone();
        prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
        string text = range.GetText(-1);
        int start = prefix.GetText(-1).Length;
        double[] bounds = range.GetBoundingRectangles() ?? [];
        nativeRectangles = 0;
        for (int i = 0; i + 3 < bounds.Length; i += 4)
            if (bounds[i + 2] > 0 && bounds[i + 3] > 0) nativeRectangles++;
        if (start != box.SelectionStart || text != box.SelectedText || field.Turn.Text != box.Text)
        {
            Refresh("选区已改变，请重新选择。");
            return;
        }
        if (session.Containing(field.Turn, start, text.Length) is { } mark)
        {
            session.Remove(mark);
            box.Select(start + text.Length, 0);
            Refresh("已取消这处高亮。");
            return;
        }
        if (!session.Add(field.Turn, start, text.Length))
        {
            Refresh("请在当前回答中选择一段未标记的完整文字。");
            return;
        }
        box.Select(start + text.Length, 0);
        Refresh("已高亮。PDF 会保留标记，Markdown 仅保存原文。");
    }

    void RefreshButtons()
    {
        AddMark.IsEnabled = session.Enabled && selected is { SelectionLength: > 0 } box &&
            fields.TryGetValue(box, out var field) && field.Turn.Answer && field.Turn.Complete;
        AddMark.Content = selected is { } target && fields.TryGetValue(target, out var current) &&
            session.Containing(current.Turn, target.SelectionStart, target.SelectionLength) != null
                ? "取消高亮" : "高亮选区";
        Undo.IsEnabled = session.Marks.Count > 0;
        Regenerate.IsEnabled = Chats.SelectedIndex == 0 && Scenario.SelectedIndex == 0 &&
            session.Current.Turns[1].Text != Regenerated;
    }

    static readonly string Regenerated = "这是重新生成的回答。先让眼睛适应黑暗。此前的标记需要重新核对。";

    void Refresh(string? status = null)
    {
        RefreshButtons();
        int missing = session.Unresolved;
        Count.Text = $"高亮 {session.Marks.Count - missing} 处";
        var scope = session.Scope;
        if (scope.Blocked) status ??= scope.Reason;
        if (scope.Partial) status ??= $"{scope.Reason}，仅可选择部分导出。";
        Hint.Text = status ?? (missing > 0 ? $"有 {missing} 处无法匹配，已隐藏。可撤销或重新选择。" :
            session.Enabled ? "选中一段回答，再点「高亮选区」。关闭后全部清除。" :
            "开启临时高亮后，可标记回答中的文字。");
        Paint();
    }

    void Paint()
    {
        foreach (var (box, (turn, layer)) in fields)
        {
            layer.Children.Clear();
            if (box.ActualWidth <= 0 || !box.IsArrangeValid || box.LineCount < 1) continue;
            double y = box.TranslatePoint(new Point(), Viewport).Y;
            if (y + box.ActualHeight <= 0 || y >= Viewport.ActualHeight) continue;
            foreach (var mark in session.Marks.Where(m => m.Matches(turn)))
            {
                int first = box.GetLineIndexFromCharacterIndex(mark.Start);
                int last = box.GetLineIndexFromCharacterIndex(mark.End - 1);
                for (int i = first; i >= 0 && i <= last; i++)
                {
                    int lineStart = box.GetCharacterIndexFromLineIndex(i);
                    int begin = Math.Max(mark.Start, lineStart);
                    int end = Math.Min(mark.End, lineStart + box.GetLineLength(i));
                    while (end > begin && turn.Text[end - 1] is '\r' or '\n') end--;
                    if (end <= begin) continue;
                    Rect a = box.GetRectFromCharacterIndex(begin);
                    Rect b = box.GetRectFromCharacterIndex(end - 1, true);
                    if (a.IsEmpty || b.IsEmpty || b.Right <= a.Left || y + a.Bottom <= 0 || y + a.Top >= Viewport.ActualHeight)
                        continue;
                    var stripe = new Rectangle
                    {
                        Fill = Ink("#FFE489"), Width = b.Right - a.Left, Height = a.Height,
                        RadiusX = 2, RadiusY = 2
                    };
                    Canvas.SetLeft(stripe, a.Left);
                    Canvas.SetTop(stripe, a.Top);
                    layer.Children.Add(stripe);
                }
            }
        }
    }

    bool Confirm(int missing) => ContinueWithoutMissing?.Invoke(missing) ??
        MessageBox.Show(this, $"有 {missing} 处高亮无法匹配。要仅保留其余高亮并导出吗？", "导出 PDF",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    bool ConfirmPartial(ExportScope scope) => AllowPartial?.Invoke(scope) ??
        MessageBox.Show(this, $"{scope.Reason}。要仅保存当前分支中 {scope.Included.Length} 条已完成的消息吗？",
            "部分导出", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    string? Destination(string extension)
    {
        if (ChooseFile != null) return ChooseFile(extension);
        var dialog = new SaveFileDialog
        {
            Title = "保存合成会话为新文件", FileName = session.Current.Name + extension,
            DefaultExt = extension, Filter = $"会话 (*{extension})|*{extension}", OverwritePrompt = false
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    async Task ExportAsync(bool pdf)
    {
        if (busy || lifetime.IsCancellationRequested) return;
        busy = true;
        try
        {
            var scope = session.Scope;
            if (scope.Blocked) { Refresh(scope.Reason); return; }
            if (scope.Partial && !ConfirmPartial(scope)) { Refresh("已取消部分导出，没有写入文件。"); return; }
            int missing = session.Unresolved;
            int kept = session.Marks.Count - missing;
            if (pdf && missing > 0 && !Confirm(missing)) { Refresh("已取消导出，没有写入文件。"); return; }
            string ext = pdf ? ".pdf" : ".md";
            if (Destination(ext) is not { } path) return;
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") ||
                new DriveInfo(path).DriveType is not (DriveType.Fixed or DriveType.Removable) ||
                !path.EndsWith(ext, StringComparison.OrdinalIgnoreCase) || File.Exists(path))
            {
                Refresh($"请选择本地扩展名为 {ext} 的新文件。");
                return;
            }
            Surface.IsEnabled = false;
            Hint.Text = "正在导出合成会话…";
            byte[] data = pdf
                ? await Printer.PrintAsync(new WindowInteropHelper(this).Handle, session.Plan(omitUnresolved: true, allowPartial: scope.Partial),
                    token: lifetime.Token)
                : Encoding.UTF8.GetBytes(session.Markdown(allowPartial: scope.Partial));
            // The dispatcher serializes this final check and the short file write with Closed.
            if (lifetime.IsCancellationRequested) return;
            using (var file = File.Open(path, FileMode.CreateNew)) file.Write(data);
            string outcome = pdf ? $"已保存 PDF，保留 {kept} 处高亮。" : "已保存 Markdown 原文。";
            Refresh(scope.Partial ? $"部分导出 · {scope.Reason}。{outcome}" : outcome);
        }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        catch (Exception e) when (ChooseFile != null) { verificationError = e; }
        catch (InvalidDataException) { Refresh("PDF 文字或批注位置核对失败，未保存。"); }
        catch (Exception) when (ChooseFile == null) { Refresh("无法导出，请检查可用目录及 WebView2 运行环境。"); }
        finally
        {
            busy = false;
            if (!lifetime.IsCancellationRequested)
            {
                Surface.IsEnabled = true;
                RefreshButtons();
            }
        }
    }
}
