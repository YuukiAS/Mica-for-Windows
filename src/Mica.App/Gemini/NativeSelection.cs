using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Mica.Brightness.Gemini;

// Read on demand, off the WPF thread. Never fall back to the desktop, a browser or the clipboard.
internal static class NativeSelection
{
    internal static Capture? Current()
    {
        var processes = Process.GetProcessesByName("Gemini");
        try
        {
            using var current = Process.GetCurrentProcess();
            var windows = processes.Where(p => p.SessionId == current.SessionId &&
                p.MainWindowHandle != 0).Take(2).ToArray();
            if (windows is not [var client]) return null;
            return Read(client.MainWindowHandle, client.Id);
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    internal static Capture? Read(nint handle, int processId)
    {
        var window = AutomationElement.FromHandle(handle);
        if (window.Current.ProcessId != processId) return null;
        string title = window.Current.Name;
        var fields = window.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true));
        var turns = new List<Turn>();
        Selection? selection = null;
        foreach (AutomationElement field in fields)
        {
            if (field.Current.IsPassword || field.Current.ProcessId != processId) continue;
            var label = field.Current.Name.Trim();
            bool answer = turns.Count % 2 == 1;
            var turn = new Turn(turns.Count + 1, answer, "");
            if (label != turn.Label && label is not ("提问" or "你" or "You" or "Gemini 回答" or "Gemini"))
            {
                if (label.StartsWith("第 ", StringComparison.Ordinal)) return null;
                continue;
            }
            if (label != turn.Label && answer != (label is "Gemini 回答" or "Gemini")) return null;
            var pattern = (TextPattern)field.GetCurrentPattern(TextPattern.Pattern);
            var body = pattern.DocumentRange.GetText(-1);
            if (string.IsNullOrWhiteSpace(body)) return null;
            turns.Add(turn with { Text = body });
            if (!answer || pattern.SupportedTextSelection == SupportedTextSelection.None) continue;
            var ranges = pattern.GetSelection();
            if (ranges.Length > 1) return null;
            if (ranges is not [var range]) continue;
            string selected = range.GetText(-1);
            if (string.IsNullOrWhiteSpace(selected)) continue;
            if (selection != null) return null;
            string? prefix = null;
            bool visible = false;
            try
            {
                var before = pattern.DocumentRange.Clone();
                before.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
                prefix = before.GetText(-1);
                visible = range.GetBoundingRectangles().Any(r => r.Width > 0 && r.Height > 0 &&
                    double.IsFinite(r.X + r.Y + r.Width + r.Height));
            }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException or COMException)
            {
                // Some providers expose selected text without geometry or endpoint support.
            }
            if (pattern.DocumentRange.GetText(-1) != body) return null;
            selection = new(turn.Id, selected, prefix, visible);
        }
        var chat = new Conversation($"{processId}/{handle}/{title}", title, turns.ToArray());
        return chat.Verified && title == window.Current.Name ? new(chat, selection) : null;
    }
}
