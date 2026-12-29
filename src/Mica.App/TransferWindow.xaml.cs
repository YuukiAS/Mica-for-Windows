using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mica.Transfer;
using Button = System.Windows.Controls.Button;

namespace Mica.Brightness;

internal partial class TransferWindow : Window
{
    public Action? Dismiss;
    public bool Exiting;

    public TransferWindow(string alias)
    {
        InitializeComponent();
        Alias.Text = alias;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        Closing += (_, e) =>
        {
            if (Exiting) return;
            e.Cancel = true;
            Dismiss?.Invoke();
            Hide();
        };
        PreviewKeyDown += (_,e) => { if (e.Key == Key.Escape) Close(); };
    }

    void MoveWindow(object sender, MouseButtonEventArgs args)
    {
        if (args.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    Brush Color(string key) => (Brush)FindResource(key);
    static Brush Paint(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    public void Page(bool receiving, string context, string heading, string text)
    {
        Shell.Background = receiving ? Paint("#F6FAFF") : Brushes.White;
        Header.Background = receiving ? Brushes.Transparent : Paint("#F7F7FA");
        Footer.Background = receiving ? Paint("#EAF1F9") : Brushes.White;
        ContextLine.Text = context;
        Heading.Text = heading;
        Detail.Text = text;
        Detail.ToolTip = text;
        Rows.Children.Clear();
        Actions.Children.Clear();
        MeterPanel.Visibility = Visibility.Collapsed;
        List.ScrollToTop();
    }

    public Button ActionButton(string label, Action run, bool primary = false)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("TransferAction") };
        if (primary)
        {
            b.Background = b.BorderBrush = Color("Blue");
            b.Foreground = Brushes.White;
        }
        b.Click += (_,_) => run();
        Actions.Children.Add(b);
        return b;
    }

    public void Number(string code)
    {
        Rows.Children.Add(new TextBlock { Text = code, FontSize = 38, FontWeight = FontWeights.Medium, Margin = new Thickness(0,4,0,24) });
        Rows.Children.Add(new TextBlock { Text = "双方确认前隐藏文件名和内容。", FontSize = 13, Foreground = Color("Muted") });
    }

    static TextBlock Symbol(string icon, int size = 16) => new()
    {
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Text = icon, FontSize = size,
        VerticalAlignment = VerticalAlignment.Center
    };

    Border Card(UIElement child) => new()
    {
        Background = Brushes.White, BorderBrush = Color("Line"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Child = child, Margin = new Thickness(0,0,0,11)
    };

    public void Row(string title, string hint, string glyph = "", Action? click = null, bool device = false, string? action = null)
    {
        var body = new DockPanel { Height = device ? 71 : 59, Margin = new Thickness(12,0,12,0) };
        if (device)
        {
            var computer = Symbol("\uE770",20);
            computer.Margin = new Thickness(4,0,15,0);
            body.Children.Add(computer);
        }
        var icon = device ? Symbol("\uE76C",13) : glyph.Length == 1 ? Symbol(glyph) : new TextBlock
            { Text = glyph, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(icon, Dock.Right);
        body.Children.Add(icon);
        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new TextBlock { Text = glyph == "\uE8B7" ? DirectoryLabel(title) : title, FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = title });
        content.Children.Add(new TextBlock { Text = hint, FontSize = 13, Foreground = Color("Muted"),
            Margin = new Thickness(0,4,0,0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = hint });
        body.Children.Add(content);
        if (click == null) Rows.Children.Add(Card(body));
        else
        {
            var button = new Button { Content = body, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Height = double.NaN };
            if (action != null)
            {
                button.ToolTip = action;
                button.Foreground = Foreground;
                ToolTipService.SetIsEnabled(content.Children[0],false);
                ToolTipService.SetIsEnabled(content.Children[1],false);
            }
            AutomationProperties.SetName(button, action ?? title + " " + hint);
            button.Click += (_,_) => click();
            Rows.Children.Add(Card(button));
        }
    }

    static string DirectoryLabel(string path)
    {
        var dir = new System.IO.DirectoryInfo(path);
        return dir.Parent == null ? dir.Name : $"{dir.Parent.Name} / {dir.Name}";
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1073741824 => $"{bytes / 1073741824d:0.#} GB",
        >= 1048576 => $"{bytes / 1048576d:0.#} MB",
        >= 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes} B"
    };

    public void Files(Item[] files)
    {
        var table = new StackPanel();
        foreach (var item in files)
        {
            var line = new DockPanel { Height = 43, Margin = new Thickness(13,0,13,0) };
            var size = new TextBlock { Text = Size(item.Size), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(size, Dock.Right);
            line.Children.Add(size);
            line.Children.Add(Symbol("\uE8A5",14));
            line.Children.Add(new TextBlock { Text = item.FileName, ToolTip = item.FileName,
                Margin = new Thickness(10,0,8,0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            table.Children.Add(new Border { BorderBrush = Color("Line"), BorderThickness =
                new Thickness(0,table.Children.Count == 0 ? 0 : 1,0,0), Child = line });
        }
        Rows.Children.Add(Card(table));
    }

    public void UpdateMeter(Meter m, bool done, string? folder)
    {
        MeterPanel.Visibility = Visibility.Visible;
        var ratio = done ? 1 : m.Total == 0 ? 0 : (double)m.Bytes / m.Total;
        Bar.Width = Math.Max(0,ActualWidth - 46) * ratio;
        Percent.Text = done ? "已完成" : $"{Math.Min(99, (int)(ratio*100))}%";
        Time.Text = done ? $"用时 {Math.Ceiling(m.Elapsed.TotalSeconds)} 秒" : ratio > 0
            ? $"约剩 {Math.Ceiling(m.Elapsed.TotalSeconds * (1 - ratio) / ratio)} 秒" : "正在估算时间";
        Location.Text = done && folder != null ? $"位置　{DirectoryLabel(folder)}" : "";
        Location.ToolTip = folder;
        if (!done) Detail.Text = $"已传 {Size(m.Bytes)}，共 {Size(m.Total)}";
    }
}
