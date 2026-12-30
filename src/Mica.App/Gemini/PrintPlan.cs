using System.Net;
using System.Text;

namespace Mica.Brightness.Gemini;

internal sealed partial class ExportReview
{
    internal PrintPlan Plan(bool skipUnmatched = false)
    {
        if (Missing.Length != 0 && !skipUnmatched) throw new InvalidOperationException();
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
        Block("h1", Chat.Name);
        foreach (var turn in Chat.Turns)
        {
            Block("h2", turn.Label);
            foreach (var mark in Matched.Where(m => m.TurnId == turn.Id))
            {
                var prefix = turn with { Text = turn.Text[..mark.Start] };
                int start = source.Length + prefix.ExportText.Length;
                ranges.Add(new(start, start + mark.Text.Length));
            }
            html.Append("<pre>");
            bool code = false;
            var lines = turn.ExportText.ReplaceLineEndings("\n").Split('\n');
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
            source.Append(turn.ExportText);
        }
        return new(html.Append("</body></html>").ToString(), source.ToString(), ranges);
    }
}

internal sealed record Span(int Start, int End);
internal sealed record PrintPlan(string Html, string Text, List<Span> Ranges);
