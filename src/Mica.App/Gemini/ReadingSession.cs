using System.Globalization;
using System.IO;

namespace Mica.Brightness.Gemini;

internal sealed record Turn(int Id, bool Answer, string Text)
{
    internal int Number => (Id + 1) / 2;
    internal string ExportText => Text.Replace("\uFFFC", "[附件缺失，内容不可读取]", StringComparison.Ordinal);
    internal string Label => $"第 {Number} 轮  " + (Answer ? "Gemini 回答" : "提问");
}

internal sealed record Conversation(string Identity, string Name, Turn[] Turns)
{
    internal int Rounds => Turns.Length / 2;
    internal bool Verified => Identity.Length > 0 && !string.IsNullOrWhiteSpace(Name) &&
        Turns.Length > 0 && Turns.Length % 2 == 0 && Turns.Select((t, i) =>
            t.Id == i + 1 && t.Answer == (i % 2 == 1) &&
            !string.IsNullOrWhiteSpace(t.Text) && !t.Text.Contains('\0')).All(ok => ok);

    internal bool SameSnapshot(Conversation other) =>
        Identity == other.Identity && Name == other.Name && Turns.SequenceEqual(other.Turns);

    internal string Markdown() => $"# {Name}\r\n\r\n" + string.Join("\r\n\r\n",
        Turns.Select(t => $"## {t.Label}\r\n\r\n{t.ExportText}")) + "\r\n";
}

internal sealed record Selection(int TurnId, string Text, string? Prefix, bool HasBounds);
internal sealed record Capture(Conversation Chat, Selection? Selected);
internal sealed record Mark(Turn Original, string Text, int Start, bool OnScreen)
{
    internal int TurnId => Original.Id;
    internal int End => Start + Text.Length;
    internal bool Matches(Conversation chat) =>
        Start >= 0 && !Text.Contains('\uFFFC') && TurnId <= chat.Turns.Length && chat.Turns[TurnId - 1] == Original;
}

internal sealed class ReadingSession
{
    readonly List<Mark> marks = [];
    internal IReadOnlyList<Mark> Marks => marks;
    internal Conversation Chat { get; private set; }

    internal ReadingSession(Conversation chat)
    {
        if (!chat.Verified) throw new InvalidDataException();
        Chat = chat;
    }

    internal void Update(Conversation chat)
    {
        if (!chat.Verified) throw new InvalidDataException();
        if (Chat.Identity != chat.Identity || Chat.Name != chat.Name ||
            Chat.Turns[0] != chat.Turns[0]) marks.Clear();
        Chat = chat;
    }

    internal Mark? Add(Selection selection)
    {
        if (selection.TurnId < 1 || selection.TurnId > Chat.Turns.Length ||
            string.IsNullOrWhiteSpace(selection.Text)) return null;
        var turn = Chat.Turns[selection.TurnId - 1];
        if (!turn.Answer) return null;
        string text = selection.Text;
        int start = turn.Text.IndexOf(text, StringComparison.Ordinal);
        if (start < 0) return null;
        if (selection.Prefix is { } prefix)
        {
            start = prefix.Length;
            if (!turn.Text.StartsWith(prefix, StringComparison.Ordinal) ||
                !turn.Text.AsSpan(start).StartsWith(text, StringComparison.Ordinal)) return null;
        }
        else if (start != turn.Text.LastIndexOf(text, StringComparison.Ordinal))
            start = -1; // Keep readable text. Never infer which duplicate was selected.

        if (start >= 0)
        {
            int end = start + text.Length;
            var boundaries = StringInfo.ParseCombiningCharacters(turn.Text);
            if (!boundaries.Contains(start) || (end < turn.Text.Length && !boundaries.Contains(end))) return null;
            if (marks.Any(m => m.Matches(Chat) && m.TurnId == turn.Id && start < m.End && m.Start < end))
                return null;
        }
        var mark = new Mark(turn, text, start, start >= 0 && selection.Prefix != null && selection.HasBounds);
        if (marks.Contains(mark)) return null;
        marks.Insert(0, mark);
        return mark;
    }

    internal void Remove(Mark mark) => marks.Remove(mark);
    internal ExportReview Review(bool include) => new(Chat, include ? marks : []);
}

internal sealed partial class ExportReview
{
    internal Conversation Chat { get; }
    internal Mark[] Matched { get; }
    internal Mark[] Missing { get; }

    internal ExportReview(Conversation chat, IEnumerable<Mark> marks)
    {
        Chat = chat;
        Matched = marks.Where(m => m.Matches(chat)).ToArray();
        Missing = marks.Where(m => !m.Matches(chat)).ToArray();
    }

    internal string Reason(Mark mark)
    {
        if (mark.TurnId > Chat.Turns.Length) return "无法核对原文";
        string body = Chat.Turns[mark.TurnId - 1].Text;
        var first = body.IndexOf(mark.Text, StringComparison.Ordinal);
        if (first < 0 || first == body.LastIndexOf(mark.Text, StringComparison.Ordinal)) return "无法核对原文";
        return body.IndexOf(mark.Text, first + 1, StringComparison.Ordinal) == body.LastIndexOf(mark.Text, StringComparison.Ordinal)
            ? "相同文字出现两次" : "相同文字出现多次";
    }
}
