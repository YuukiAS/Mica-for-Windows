namespace Mica.Displays;

public enum Mode { Idle, Applied, Restoring }
public enum Result { Idle, NotApplied, Applied, Unlocked, Checked, Restored, RolledBack, RestorePending }
public record Report(Result Result, IReadOnlyList<string> Changed, IReadOnlyList<string> Waiting);

// A synchronous, single-owner session. Original curves survive renumbering, unplug,
// suspended recovery and failed readback until the matching output confirms restoration.
public sealed class ColorSession(IColorOutput output)
{
    private readonly Dictionary<string, Tone> originals = new();
    public Mode Mode { get; private set; }
    public bool Locked { get; private set; }
    public bool Pending(string key) => Mode == Mode.Restoring && originals.ContainsKey(key);

    private static Display? Find(IReadOnlyList<Display> screens, string key)
    {
        var matches = screens.Where(d => d.Key == key).Take(2).ToArray();
        return matches is [var screen] && screen.CanAdjust ? screen : null;
    }

    private Display? Find(string key) => Find(output.Snapshot(), key);

    private bool Confirm(Display before, Tone expected)
    {
        var after = Find(before.Key);
        return after is not null && after.Connection == before.Connection && after.Color == expected;
    }

    public Report Apply()
    {
        if (Mode != Mode.Idle)
            throw new InvalidOperationException("Restore the current session before starting another.");

        // Resolve both devices before touching either. A failed write can leave a changed
        // value even when readback fails, so record the original before attempting it.
        var snapshot = output.Snapshot();
        var ready = new List<Display>();
        var missing = new List<string>();
        foreach (string key in Library.Targets.Keys)
        {
            if (Find(snapshot, key) is { } screen)
                ready.Add(screen);
            else
                missing.Add(key);
        }
        if (missing.Count != 0)
            return new(Result.NotApplied, [], missing);

        var changed = new List<string>();
        foreach (Display screen in ready)
        {
            Tone target = Library.Targets[screen.Key];
            originals.Add(screen.Key, screen.Color);
            if (screen.Color != target)
            {
                if (!output.TrySetColor(screen, target))
                {
                    originals.Remove(screen.Key);
                    return RestoreCore(rollback: true);
                }
                changed.Add(screen.Key);
            }
            if (!Confirm(screen, target))
                return RestoreCore(rollback: true);
        }
        // The first device may disappear while the second write is in progress.
        // Confirm the whole profile before reporting that both displays are ready.
        if (ready.Any(screen => !Confirm(screen, Library.Targets[screen.Key])))
            return RestoreCore(rollback: true);
        Mode = Mode.Applied;
        return new(Result.Applied, changed, []);
    }

    public Report SetLock(bool enabled)
    {
        if (Mode != Mode.Applied)
            throw new InvalidOperationException("Apply a profile first.");
        Locked = enabled;
        return Observe();
    }

    // The owner calls this after a simulated topology, scale, wake or reset event.
    public Report Observe()
    {
        if (Mode == Mode.Idle)
            return new(Result.Idle, [], []);
        if (Mode == Mode.Restoring)
            return RestoreCore(rollback: false);
        if (!Locked)
            return new(Result.Unlocked, [], []);

        var repaired = new List<string>();
        var waiting = new List<string>();
        foreach (var (key, target) in Library.Targets)
        {
            var screen = Find(key);
            if (screen is null)
            {
                waiting.Add(key);
                continue;
            }
            if (screen.Color == target)
                continue;
            if (!output.TrySetColor(screen, target) || !Confirm(screen, target))
                return RestoreCore(rollback: true);
            repaired.Add(key);
        }
        return new(Result.Checked, repaired, waiting);
    }

    public Report Restore() => RestoreCore(rollback: false);

    private Report RestoreCore(bool rollback)
    {
        Locked = false;
        Mode = Mode.Restoring;
        var restored = new List<string>();
        foreach (var (key, original) in originals.ToArray())
        {
            var screen = Find(key);
            if (screen is null)
                continue;
            if (screen.Color != original && !output.TrySetColor(screen, original))
                continue;
            if (!Confirm(screen, original))
                continue;
            originals.Remove(key);
            restored.Add(key);
        }

        if (originals.Count > 0)
            return new(Result.RestorePending, restored, originals.Keys.ToArray());
        Mode = Mode.Idle;
        return new(rollback ? Result.RolledBack : Result.Restored, restored, []);
    }
}
