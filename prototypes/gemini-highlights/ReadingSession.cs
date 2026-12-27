using System.Globalization;
using System.Net;
using System.Text;

namespace Mica.Reader;

internal sealed record Turn(int Id, bool Answer, string Text, bool Complete = true)
{
    public string Label => (Answer ? "Gemini" : "你") + $" · {(Id + 1) / 2:00}";
}

internal sealed record Conversation(string Name, Turn[] Turns, int? Expected = null, string Branch = "原分支")
{
    public static Conversation Reading() => new("阅读笔记", [
        new(1, false, "如何记录一场流星雨？请给出简短的观察建议。"),
        new(2, true, "先让眼睛适应黑暗。面向开阔的天空，避开路灯和附近的手机屏幕。先让眼睛适应黑暗。然后记录观测时段、云量与流星数量。"),
        new(3, false, "怎样比较两次观察？请保留公式与代码。"),
        new(4, true, "先让眼睛适应黑暗。用相同的时间单位比较两次观测。\r\n\r\n" +
            "每小时流星数 $r = n / t$，其中 t 的单位是小时。\r\n\r\n" +
            "~~~python\r\ndef rate(n, t):\r\n    return n / t\r\n~~~\r\n\r\n" +
            "| 时段 | 流星数 |\r\n| --- | --- |\r\n| 22:00–23:00 | 12 |\r\n\r\n" +
            "- 选择无云的夜晚\r\n- 记下开始与结束时间\r\n\r\n> 保持同一计时口径。\r\n\r\n" +
            "[示例记录](https://example.invalid/notes)\r\n\r\n[附件缺失，图片不可读取]")
    ], Expected: 4);

    // Public synthetic bodies from Mica Web docs/product/samples/0.1-export/conversation.md.
    // Convert role names to the local Gemini labels and keep the original message text.
    private const string LastAnswer = "# 中文公式与高亮样例\r\n\r\n前文可以选择，重点内容仍可复制，后文也应正常选中。\r\n\r\n网页参考 [示例网页](https://example.com/reference)。\r\n\r\n行内公式 $x^2$ 之后仍是正文。\r\n\r\n$$\r\n\\frac{1}{n}\\sum_{i=1}^{n}x_i\r\n$$\r\n\r\n```python\r\ndef mean(values):\r\n    return sum(values) / len(values)\r\n# 保留代码中的反引号 ` 与缩进\r\n\r\n```\r\n\r\n| 项目 | 数值 |\r\n| --- | --- |\r\n| 中文可搜索 | 42 |\r\n| 末尾校验 | END-119 |\r\n\r\n- **加粗重点**\r\n- 另一个条目";
    public static Conversation Long() => new("长对话", Enumerable.Range(0, 120).Select(i =>
        new Turn(i + 1, i % 2 == 1, i switch
        {
            118 => "请解释公式、代码与表格。",
            119 => LastAnswer,
            _ => (i == 0 ? "FIRST" : "TURN") + $"-{i:000} · 中文长会话第 {i + 1} 条。"
        })).ToArray(), Expected: 120);
}

internal sealed record Mark(int TurnId, string Version, int Start, int End)
{
    public bool Matches(Turn turn) => turn.Id == TurnId && turn.Complete && turn.Answer && turn.Text == Version;
}

internal sealed class ReadingSession
{
    readonly Dictionary<(string Name, string Branch), List<Mark>> byChat = new();
    (string, string) Active => (Current.Name, Current.Branch);
    public ExportScope Scope => ExportScope.Inspect(Current);
    public bool Enabled { get; private set; }
    public Conversation Current { get; private set; } = Conversation.Reading();
    public IReadOnlyList<Mark> Marks => byChat.TryGetValue(Active, out var marks) ? marks : [];
    public int Unresolved => Marks.Count(m => !Current.Turns.Any(m.Matches));

    public void Switch(Conversation chat) => Current = chat;
    public void Enable(bool enabled)
    {
        Enabled = enabled;
        if (!enabled) byChat.Clear();
    }

    public bool Add(Turn turn, int start, int length)
    {
        if (!Enabled || !turn.Answer || !turn.Complete || !Current.Turns.Contains(turn) ||
            start < 0 || length <= 0 || start > turn.Text.Length - length) return false;
        int end = start + length;
        var boundaries = StringInfo.ParseCombiningCharacters(turn.Text);
        if (!boundaries.Contains(start) || (end < turn.Text.Length && !boundaries.Contains(end)) ||
            string.IsNullOrWhiteSpace(turn.Text[start..end])) return false;
        var mark = new Mark(turn.Id, turn.Text, start, end);
        if (Marks.Any(m => m.Matches(turn) && start < m.End && m.Start < end)) return false;
        if (!byChat.TryGetValue(Active, out var marks)) byChat.Add(Active, marks = []);
        marks.Add(mark);
        return true;
    }

    public Mark? Containing(Turn turn, int start, int length) =>
        length <= 0 ? null : Marks.FirstOrDefault(m =>
            m.Matches(turn) && m.Start <= start && length <= m.End - start);

    public void Remove(Mark mark)
    {
        if (byChat.TryGetValue(Active, out var list)) list.Remove(mark);
    }

    public void Undo()
    {
        if (byChat.TryGetValue(Active, out var list) && list.Count > 0) list.RemoveAt(list.Count - 1);
    }

    public string Markdown(bool allowPartial = false)
    {
        var scope = Scope;
        scope.RequirePermission(allowPartial);
        return $"# {scope.Label(Current)}\r\n\r\n" + string.Join("\r\n\r\n---\r\n\r\n",
            scope.Included.Select(t => $"## {t.Label}\r\n\r\n{t.Text}")) + "\r\n";
    }

    public PrintPlan Plan(bool omitUnresolved = false, bool allowPartial = false)
    {
        var scope = Scope;
        scope.RequirePermission(allowPartial);
        if (Unresolved != 0 && !omitUnresolved) throw new InvalidOperationException("Unresolved highlights.");
        var html = new StringBuilder("""
            <!doctype html><html lang="zh-CN"><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none';style-src 'unsafe-inline'">
            <style>
            body{font:16px/1.65 'Microsoft YaHei UI',sans-serif;color:#172435;margin:0}
            h1{font-size:25px;letter-spacing:1px;margin:0 0 18px}
            h2{font-size:15px;color:#075fc6;break-after:avoid;border-top:1px solid #d7e2ee;padding-top:12px;margin:16px 0 6px}
            pre{font:inherit;white-space:pre-wrap;overflow-wrap:anywhere;margin:0;orphans:2;widows:2}
            .mono{font:15px/1.65 Consolas,'Microsoft YaHei UI',monospace;background:#f1f5fa}
            .quote{color:#325783}
            </style><body>
            """);
        var source = new StringBuilder();
        var ranges = new List<Span>();
        void Block(string tag, string text)
        {
            html.Append($"<{tag}>{WebUtility.HtmlEncode(text)}</{tag}>");
            source.Append(text);
        }
        Block("h1", scope.Label(Current));
        foreach (var turn in scope.Included)
        {
            Block("h2", turn.Label);
            foreach (var mark in Marks.Where(m => m.Matches(turn)))
                ranges.Add(new(source.Length + mark.Start, source.Length + mark.End));
            html.Append("<pre>");
            bool code = false;
            var lines = turn.Text.ReplaceLineEndings("\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                bool fence = line.StartsWith("~~~") || line.StartsWith("```");
                string css = code || fence || line.StartsWith('|') ? "mono" : line.StartsWith('>') ? "quote" : "";
                if (fence) code = !code;
                if (i > 0) html.Append('\n');
                html.Append($"<span class=\"{css}\">{WebUtility.HtmlEncode(line)}</span>");
            }
            html.Append("</pre>");
            source.Append(turn.Text);
        }
        return new(html.Append("</body></html>").ToString(), source.ToString(), ranges);
    }
}

internal sealed record Span(int Start, int End);
internal sealed record PrintPlan(string Html, string Text, List<Span> Ranges);
