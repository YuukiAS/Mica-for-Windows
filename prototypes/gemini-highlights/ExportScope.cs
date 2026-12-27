namespace Mica.Reader;

// Each fixture supplies its expected bounds independently of the visible turns.
// An unverified boundary or an ambiguous order must never be called complete.
internal record ExportScope(bool Blocked, string Reason, Turn[] Included)
{
    public bool Partial => !Blocked && Reason.Length != 0;

    public static ExportScope Inspect(Conversation chat)
    {
        if (chat.Expected is not > 0 || chat.Turns.Length == 0)
            return new(true, "无法核实会话起止范围，已停止导出。", []);
        int previous = 0;
        var complete = new List<Turn>();
        foreach (var item in chat.Turns)
        {
            if (item.Id <= previous || item.Id > chat.Expected || item.Answer != (item.Id % 2 == 0) ||
                (!item.Complete && (!item.Answer || item.Id != chat.Expected)))
                return new(true, "消息顺序、角色或分支有冲突，已停止导出。", []);
            previous = item.Id;
            if (item.Complete) complete.Add(item);
        }
        if (complete.Count == 0) return new(true, "当前没有已完成的消息。", []);
        int missing = chat.Expected.Value - chat.Turns.Length;
        var reasons = new List<string>();
        if (missing > 0) reasons.Add($"缺少 {missing} 条消息");
        if (complete.Count != chat.Turns.Length) reasons.Add("最后一条回答尚未完成");
        return new(false, string.Join("，", reasons), complete.ToArray());
    }

    public string Label(Conversation chat)
    {
        string title = $"{chat.Name} · {chat.Branch}";
        return Partial ? $"{title} · 部分导出（{Reason}，仅保留 {Included.Length} 条已完成消息）" : title;
    }

    public void RequirePermission(bool allowPartial)
    {
        if (Blocked || (Partial && !allowPartial)) throw new InvalidOperationException("Unverified export scope.");
    }
}
