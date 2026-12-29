using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Mica.Brightness.Gemini;

namespace Mica.Brightness;

internal partial class GeminiWindow : Window
{
    enum Page { Export, Located, Text, Confirm, Done }
    readonly ReadingSession session;
    readonly Func<Task<Capture?>> read;
    readonly Func<string, string?> pick;
    readonly CancellationTokenSource lifetime = new();
    Page page;
    Mark? current;
    ExportReview? pending;
    bool pdf = true, include = true, stale;
    internal bool Busy { get; private set; }

    internal GeminiWindow(ReadingSession session, Func<Task<Capture?>> read, Func<string, string?>? choose = null)
    {
        InitializeComponent();
        this.session = session;
        this.read = read;
        pick = choose ?? PickFile;
        Closed += (_, _) => lifetime.Cancel();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; GoBack(this, e); }
        };
        Home();
    }

    string? PickFile(string extension)
    {
        var dialog = new SaveFileDialog
        {
            Title = Heading.Text, DefaultExt = extension, Filter = $"{extension}|*.{extension}",
            AddExtension = true, CreatePrompt = false, OverwritePrompt = false, AddToRecent = false
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    static Visibility ShowIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    void Display(Page step, string title, string summary, string description, string path,
        string hint, string primary, string secondary = "返回")
    {
        page = step;
        Title = Heading.Text = title;
        Summary.Text = summary;
        Description.Text = description;
        Glyph.Data = Geometry.Parse(path);
        bool warning = step is Page.Text or Page.Confirm;
        Glyph.Stroke = (Brush)FindResource(warning ? "Caution" : "Blue");
        Summary.Foreground = warning ? Glyph.Stroke : Foreground;
        Cards.Children.Clear();
        Overview.Visibility = ShowIf(step is Page.Export or Page.Done);
        ViewSelection.Visibility = Options.Visibility = ShowIf(step == Page.Export);
        Result.Visibility = ShowIf(step == Page.Done);
        Rounds.Text = $"{session.Chat.Rounds} 轮";
        Hint.Text = hint;
        Primary.Content = primary;
        Primary.MinWidth = primary.Length * 14.1 + 28;
        Secondary.Content = secondary;
        Secondary.MinWidth = secondary.Length * 14.1 + 28;
        Secondary.Visibility = ShowIf(step != Page.Done);
        Viewport.ScrollToTop();
    }

    internal void Home()
    {
        stale = false;
        Primary.IsEnabled = Viewport.IsEnabled = true;
        pending = null;
        current = null;
        Display(Page.Export, "导出当前会话", session.Chat.Name, "Gemini Windows 客户端",
            "M8 3H19L27 11V27Q27 29 25 29H8Q5 29 5 26V6Q5 3 8 3 M19 3V11H27 M10 12H13 M10 17H22 M10 22H22",
            "仅保存到本地。附件内容不可读时会标明缺失。", "核对并导出", "取消");
        Subject.Text = "当前分支";
        Subtitle.Text = "首尾与角色已核对";
        ViewSelection.IsEnabled = session.Marks.Count > 0;
        FormatLabel.Text = "文件格式　" + (pdf ? "PDF" : "Markdown");
        AutomationProperties.SetName(Format, FormatLabel.Text);
    }

    void ChangeFormat(object sender, RoutedEventArgs e)
    {
        if (pdf) include = Include.IsChecked == true;
        pdf = !pdf;
        Include.IsEnabled = pdf;
        Include.IsChecked = pdf && include;
        Home();
    }

    TextBlock Label(string text, bool detail = false) => new()
    {
        Text = text, FontSize = detail ? 13.2 : 15, TextWrapping = TextWrapping.Wrap,
        Foreground = detail ? (Brush)FindResource("Muted") : Foreground,
        LineHeight = detail ? 18 : 26, LineStackingStrategy = LineStackingStrategy.BlockLineHeight
    };

    StackPanel Card(string label, string text, Mark? highlight = null)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 16, 0, 14) };
        stack.Children.Add(Label(label, true));
        AddBody(stack, text, highlight);
        Cards.Children.Add(new Border
        {
            Style = (Style)FindResource("Card"), Child = stack,
            Margin = new Thickness(0, Cards.Children.Count == 0 ? 0 : 8, 0, 0)
        });
        return stack;
    }

    void AddBody(StackPanel stack, string text, Mark? highlight = null)
    {
        var body = Label(text);
        body.Margin = new Thickness(0, 8, 0, 0);
        if (highlight != null)
        {
            body.Inlines.Clear();
            body.Inlines.Add(new Run(text[..highlight.Start]));
            body.Inlines.Add(new Run(highlight.Text)
            {
                Background = (Brush)FindResource("HighlightFill"),
                Foreground = (Brush)FindResource("HighlightText")
            });
            body.Inlines.Add(new Run(text[highlight.End..]));
        }
        stack.Children.Add(body);
    }

    void ShowSelection(object sender, RoutedEventArgs e) => SelectMark(session.Marks[0]);

    void SelectMark(Mark mark)
    {
        current = mark;
        if (mark.OnScreen && mark.Matches(session.Chat))
        {
            Display(Page.Located, "临时高亮", $"已定位到第 {mark.Original.Number} 轮", "本次会话内有效",
                "M4 18L12 10 21 19 15 24H4Z M12 10V7L20 0 M21 19H24L30 12",
                "退出会话后清除。只有导出 PDF 才会保留本次高亮。", "取消高亮");
            var stack = Card("提问", session.Chat.Turns[mark.TurnId - 2].Text);
            stack.Children.Add(new Border { Height = 1, Background = Shell.BorderBrush, Margin = new Thickness(0, 13, 0, 16) });
            stack.Children.Add(Label("Gemini 回答", true));
            AddBody(stack, mark.Original.Text, mark);
        }
        else
        {
            Display(Page.Text, "临时高亮", "只能读取文字", "无法确定屏幕位置",
                "M4 10V7Q4 4 7 4H10 M22 4H25Q28 4 28 7V10 M28 22V25Q28 28 25 28H22 M10 28H7Q4 28 4 25V22 M9 11H23 M9 16H23 M9 21H19",
                "不在原文上猜测位置。仍可导出可读取的文字，PDF 需单独核对。", "仅导出文字");
            Card("选中文字", mark.Text);
        }

        // Additional selections reuse the same text card. The footer acts on the expanded item.
        foreach (var other in session.Marks.Where(m => m != mark))
        {
            var button = new Button
            {
                Content = Label($"第 {other.Original.Number} 轮　{other.Text}"),
                Style = (Style)FindResource("Link"), Height = double.NaN, MinHeight = 36,
                Padding = new Thickness(15, 8, 15, 8), Background = Overview.Background,
                Margin = new Thickness(0, 8, 0, 0)
            };
            AutomationProperties.SetName(button, ((TextBlock)button.Content).Text);
            button.Click += (_, _) => SelectMark(other);
            Cards.Children.Add(button);
        }
    }

    void Confirm(ExportReview review)
    {
        pending = review;
        int count = review.Matched.Length, missing = review.Missing.Length;
        string omitted = missing == 1 ? "这一" : $"这 {missing} ";
        Display(Page.Confirm, "核对 PDF 高亮", $"{missing} 处高亮未匹配", $"已匹配 {count} 处，共 {count + missing} 处",
            "M8 3H20L27 10V27Q27 29 25 29H8Q5 29 5 26V6Q5 3 8 3 M16 12V18 M16 21V23",
            $"继续会保留全部原文和已匹配的 {count} 处高亮，跳过{omitted}处标记。", "跳过并导出", "返回检查");
        foreach (var mark in review.Missing)
        {
            var stack = Card($"第 {mark.Original.Number} 轮　Gemini 回答", mark.Text);
            var row = new DockPanel { Margin = new Thickness(0, 22, 0, 2) };
            var status = Label("位置不明");
            status.FontSize = 14;
            status.FontWeight = FontWeights.Medium;
            status.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(status, Dock.Right);
            row.Children.Add(status);
            row.Children.Add(new StackPanel { Children = { Label("未匹配原因"), Label(review.Reason(mark), true) } });
            stack.Children.Add(row);
        }
    }

    void GoBack(object sender, RoutedEventArgs e)
    {
        if (Busy || page == Page.Export || (page == Page.Done && sender != Back)) Close();
        else Home();
    }

    async void Proceed(object sender, RoutedEventArgs e)
    {
        if (Busy) return;
        if (page == Page.Done) { Close(); return; }
        if (page == Page.Located) { session.Remove(current!); Home(); return; }
        Busy = true;
        Primary.IsEnabled = Viewport.IsEnabled = false;
        try
        {
            bool textOnly = page == Page.Text;
            bool skip = page == Page.Confirm;
            var token = lifetime.Token;
            var snapshot = await read();
            token.ThrowIfCancellationRequested();
            if (snapshot == null || !session.Chat.SameSnapshot(snapshot.Chat))
            {
                Home();
                Subtitle.Text = "无法核对原文";
                stale = true;
                Hint.Text = "请重新打开当前会话。";
                return;
            }
            var review = pending ?? session.Review(!textOnly && pdf && Include.IsChecked == true);
            if (review.Missing.Length > 0 && !skip) { Confirm(review); return; }
            string extension = textOnly ? "txt" : pdf ? "pdf" : "md";
            string? path = pick(extension);
            if (path == null) return;
            if (!string.Equals(Path.GetExtension(path), "." + extension, StringComparison.OrdinalIgnoreCase))
                throw new IOException();
            string? plain = textOnly ? current!.Text : pdf ? null : review.Chat.Markdown();
            await LocalExport.SaveAsync(path, review, skip, plain, new WindowInteropHelper(this).Handle, token);
            Display(Page.Done, "导出完成", Path.GetFileName(path), "已保存到本地",
                "M5 16L12 23 27 8", "", "完成");
            Subject.Text = textOnly ? "选中文字" : review.Chat.Name;
            Subtitle.Text = textOnly ? "文字" : pdf ? "PDF" : "Markdown";
            if (textOnly) Rounds.Text = "";
            Kept.Text = $"{review.Matched.Length} 处";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("Gemini export: {0} ({1})", error.GetType().Name, error.HResult);
            Hint.Text = error is IOException ? "未保存文件，请选择新的本地文件名。" : "导出未完成，请重试。";
        }
        finally { Busy = false; Primary.IsEnabled = Viewport.IsEnabled = !stale; }
    }
}
