namespace Mica.Displays;

public record GammaReading(string Connection, ushort[] Ramp, int Scale = 0, int Width = 0, int Height = 0);
public interface IGammaOutput
{
    GammaReading? ReadGamma(string id);
    bool WriteGamma(string id, GammaReading expected, ushort[] ramp);
}

public record Recheck(string Id, int PreviousScale, GammaReading? Current, bool Changed, bool Restored);

// One owner serializes preview, apply, background checks and shutdown. Failed
// verification is a possible write, even if the display driver returned false.
public sealed class ColorSession(IGammaOutput output)
{
    private record Entry(ushort[] Original, Tone Tone, ushort[] Target, int Scale);
    private record Undo(GammaReading Before, Entry? Previous);
    private readonly Dictionary<string, Entry> active = [];
    private readonly Dictionary<string, Undo> undo = [];
    private readonly Dictionary<string, Undo> pending = [];

    public bool Locked { get; set; }
    public bool HasWork => active.Count + pending.Count != 0;
    public bool Waiting(string id) => pending.ContainsKey(id);
    public Tone? Current(string id) => active.GetValueOrDefault(id)?.Tone;

    private bool Set(string id, GammaReading expected, ushort[] target)
    {
        if (!expected.Ramp.SequenceEqual(target) && !output.WriteGamma(id, expected, target))
            return false;
        var after = output.ReadGamma(id);
        return after?.Connection == expected.Connection && after.Ramp.SequenceEqual(target);
    }

    public bool Apply(string id, Tone tone)
    {
        if (!tone.Valid || pending.ContainsKey(id) || output.ReadGamma(id) is not { Ramp.Length: 768 } before)
            return false;
        var previous = active.GetValueOrDefault(id);
        var original = previous?.Original ?? before.Ramp;
        var target = tone.Compose(original);
        var backup = new Undo(before, previous);
        if (!Set(id, before, target))
        {
            Rollback(id, backup);
            return false;
        }
        undo[id] = backup;
        active[id] = new(original, tone, target, before.Scale);
        return true;
    }

    public bool Revert(string id) => undo.TryGetValue(id, out var backup) && Rollback(id, backup);

    private bool Rollback(string id, Undo backup)
    {
        if (output.ReadGamma(id) is not { } now || !Set(id, now, backup.Before.Ramp))
        {
            pending[id] = backup;
            return false;
        }
        if (backup.Previous is { } previous) active[id] = previous;
        else active.Remove(id);
        pending.Remove(id);
        undo.Remove(id);
        return true;
    }

    public bool Off(string id)
    {
        if (!active.TryGetValue(id, out var entry))
            return !pending.TryGetValue(id, out var backup) || Rollback(id, backup);
        return Rollback(id, new(new("", entry.Original), null));
    }

    public bool RestoreAll()
    {
        Locked = false;
        foreach (var id in active.Keys.Union(pending.Keys).ToArray()) Off(id);
        return !HasWork;
    }

    public IReadOnlyList<Recheck> Observe(bool manual = false)
    {
        foreach (var (id, backup) in pending.ToArray()) Rollback(id, backup);
        var checks = new List<Recheck>();
        foreach (var (id, entry) in active.ToArray())
        {
            var now = output.ReadGamma(id);
            bool changed = now != null && !now.Ramp.SequenceEqual(entry.Target);
            bool restored = false;
            if (!pending.ContainsKey(id) && changed && (Locked || manual))
            {
                restored = Set(id, now!, entry.Target);
                if (!restored)
                {
                    Locked = false;
                    Rollback(id, new(now!, entry));
                }
            }
            checks.Add(new(id, entry.Scale, now, changed, restored));
            if (now != null && (!changed || restored)) active[id] = entry with { Scale = now.Scale };
        }
        return checks;
    }
}
