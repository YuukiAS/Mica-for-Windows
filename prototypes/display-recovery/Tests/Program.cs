using Mica.Displays;
using static Mica.Displays.Library;

int passed = 0;
void Test(string name, Action<SampleDesktop, ColorSession> run)
{
    var desk = new SampleDesktop();
    run(desk, new ColorSession(desk));
    Console.WriteLine($"PASS {name}");
    passed++;
}

static void Require(bool condition, string note = "unexpected state")
{
    if (!condition)
        throw new InvalidOperationException(note);
}

static void MustRejectApply(ColorSession session)
{
    try { session.Apply(); }
    catch (InvalidOperationException) { return; }
    throw new InvalidOperationException("Replaced a recovery snapshot.");
}

Test("exact profile, non-neutral baselines and full restore", (d, s) =>
{
    var before = d.Snapshot();
    Require(s.Apply().Result == Result.Applied && !s.Locked);
    Require(d.Screens[0] == before[0] with { Color = new(new(-10, -10), new(-11, -11), new(0, 0), 1m) });
    Require(d.Screens[1] == before[1] with { Color = new(new(0, 0), new(-7, -7), new(-18, -18), 1m) });
    MustRejectApply(s);
    Require(s.Restore().Result == Result.Restored && d.Screens.SequenceEqual(before));
    Require(s.Mode == Mode.Idle && !s.Locked && d.Writes == 4);
});

Test("preflight refuses missing, ambiguous, HDR and inaccessible outputs", (_, _) =>
{
    foreach (string fault in new[] { "absent", "duplicate", "hdr", "unreadable", "readonly" })
    {
        var d = new SampleDesktop();
        var right = d.Screens[1];
        switch (fault)
        {
            case "absent": d.Screens.RemoveAt(1); break;
            case "duplicate": d.Screens.Add(right with { Connection = 205 }); break;
            case "hdr": d.Screens[1] = right with { Hdr = true }; break;
            case "unreadable": d.Screens[1] = right with { Readable = false }; break;
            case "readonly": d.Screens[1] = right with { Writable = false }; break;
        }
        var s = new ColorSession(d);
        Require(s.Apply().Result == Result.NotApplied && d.Writes == 0 && s.Mode == Mode.Idle, fault);
    }
});

Test("offline and HDR preflight reports both, retry waits for the last device", (d, s) =>
{
    var left = d.Screens[0];
    d.Screens.RemoveAt(0);
    d.Screens[0] = d.Screens[0] with { Hdr = true };
    var blocked = s.Apply();
    Require(blocked.Result == Result.NotApplied && blocked.Waiting is [Portable, Laptop]);
    Require(blocked.Changed.Count == 0 && d.Writes == 0 && s.Mode == Mode.Idle);
    d.Screens.Add(left with { Connection = 301 });
    Require(s.Apply().Waiting is [Laptop] && d.Writes == 0);
    d.Screens[0] = d.Screens[0] with { Hdr = false };
    Require(s.Apply().Result == Result.Applied && d.Writes == 2);
});

Test("idle observations never imply an applied but unlocked profile", (d, s) =>
{
    Require(s.Observe().Result == Result.Idle && d.Writes == 0);
    s.Apply();
    Require(s.Observe().Result == Result.Unlocked);
    s.Restore();
    Require(s.Observe().Result == Result.Idle && !s.Locked);
});

Test("lock is explicit, only drift is written, unlock stops repairs", (d, s) =>
{
    s.Apply();
    d.Screens[0] = d.Screens[0] with { Color = Tone.Neutral };
    Require(s.Observe().Result == Result.Unlocked && d.Writes == 2);
    Require(s.SetLock(true).Changed is [Portable] && d.Writes == 3);
    Require(s.Observe().Changed.Count == 0 && d.Writes == 3);
    s.SetLock(false);
    d.Screens[0] = d.Screens[0] with { Color = Tone.Neutral };
    s.Observe();
    Require(d.Screens[0].Color == Tone.Neutral && d.Writes == 3);
});

Test("225 to 250 scaling preserves latest backlight and untouched left output", (d, s) =>
{
    d.Screens[1] = d.Screens[1] with { Scale = 225 };
    var before = d.Screens[1];
    s.Apply();
    s.SetLock(true);
    var left = d.Screens[0];
    d.Screens[1] = d.Screens[1] with { Color = Tone.Neutral, Scale = 250, Backlight = 63 };
    Require(s.Observe().Changed is [Laptop] && d.Writes == 3);
    Require(d.Screens[0] == left && d.Screens[1] == before with { Color = Targets[Laptop], Scale = 250, Backlight = 63 });
    s.Restore();
    Require(d.Screens[1] == before with { Scale = 250, Backlight = 63 });
});

Test("number and enumeration order change, no foreign writes", (d, s) =>
{
    var before = d.Snapshot();
    s.Apply();
    s.SetLock(true);
    d.Screens.Reverse();
    d.Screens[0] = d.Screens[0] with { Number = 2 };
    d.Screens[1] = d.Screens[1] with { Number = 1 };
    Require(s.Observe().Changed.Count == 0 && d.Writes == 2);
    var external = d.Screens[1];
    d.Screens[1] = external with { Key = "unknown", Color = Tone.Neutral };
    Require(s.Observe().Waiting is [Portable] && d.Writes == 2);
    d.Screens[1] = external with { Connection = 500, Color = Tone.Neutral };
    Require(s.Observe().Changed is [Portable] && d.Writes == 3);
    s.Restore();
    Require(d.Screens[0].Color == before[1].Color && d.Screens[1].Color == before[0].Color);
});

Test("locked HDR and duplicate identity suspend only affected output", (d, s) =>
{
    s.Apply();
    s.SetLock(true);
    d.Screens[0] = d.Screens[0] with { Hdr = true, Color = Tone.Neutral };
    d.Screens[1] = d.Screens[1] with { Color = Tone.Neutral };
    var result = s.Observe();
    Require(result.Changed is [Laptop] && result.Waiting is [Portable] && d.Writes == 3);
    d.Screens[0] = d.Screens[0] with { Hdr = false };
    d.Screens.Add(d.Screens[0] with { Connection = 600 });
    Require(s.Observe().Waiting is [Portable] && d.Writes == 3);
    d.Screens.RemoveAt(2);
    Require(s.Observe().Changed is [Portable] && d.Writes == 4);
});

Test("readback mismatch on second apply rolls back both attempted writes", (d, s) =>
{
    var original = d.Snapshot();
    d.MismatchNextWriteTo = Laptop;
    var result = s.Apply();
    Require(result.Result == Result.RolledBack && s.Mode == Mode.Idle && !s.Locked);
    Require(d.Screens.SequenceEqual(original) && d.Writes == 4);
});

Test("failed locked repair disengages the lock and restores both originals", (d, s) =>
{
    var original = d.Snapshot();
    s.Apply();
    s.SetLock(true);
    d.Screens[1] = d.Screens[1] with { Color = Tone.Neutral };
    d.MismatchNextWriteTo = Laptop;
    Require(s.Observe().Result == Result.RolledBack && !s.Locked);
    Require(d.Screens.SequenceEqual(original) && d.Writes == 5);
});

Test("restore defers offline device, never touches a replacement or rewrites restored screen", (d, s) =>
{
    var original = d.Snapshot();
    s.Apply();
    s.SetLock(true);
    var unplugged = d.Screens[0];
    d.Screens.RemoveAt(0);
    Require(s.Restore().Waiting is [Portable] && !s.Locked && s.Mode == Mode.Restoring);
    MustRejectApply(s);
    Require(d.Screens[0] == original[1] && s.Pending(Portable) && !s.Pending(Laptop));
    d.Screens[0] = original[1] with { Color = Tone.Neutral };
    d.Screens.Add(unplugged with { Key = "different", Connection = 705 });
    Require(s.Observe().Result == Result.RestorePending && d.Writes == 3);
    d.Screens[1] = unplugged with { Connection = 706, Number = 3 };
    Require(s.Observe().Result == Result.Restored && d.Writes == 4);
    Require(d.Screens[0].Color == Tone.Neutral && d.Screens[1].Color == original[0].Color);
});

Test("failed restoration retains the original until verified", (d, s) =>
{
    var original = d.Snapshot();
    s.Apply();
    d.MismatchNextWriteTo = Portable;
    Require(s.Restore().Waiting is [Portable] && s.Mode == Mode.Restoring);
    Require(s.Restore().Result == Result.Restored && d.Screens.SequenceEqual(original));
});

Test("stale observations cannot write after reattachment", (d, _) =>
{
    var stale = d.Screens[0];
    d.Screens[0] = stale with { Connection = 900 };
    Require(!d.TrySetColor(stale, Tone.Neutral) && d.Writes == 0);
});

Test("second output disappears between preflight and write", (d, _) =>
{
    var left = d.Screens[0];
    var s = new ColorSession(new InterruptedOutput(d));
    Require(s.Apply().Result == Result.RolledBack && d.Writes == 2);
    Require(d.Screens.Single() == left && s.Mode == Mode.Idle);
});

Test("first output disappears during the second write, deferred rollback completes on reconnect", (d, _) =>
{
    var before = d.Snapshot();
    var output = new InterruptedOutput(d, detachFirst: true);
    var s = new ColorSession(output);
    var result = s.Apply();
    Require(result.Result == Result.RestorePending && result.Waiting is [Portable]);
    Require(!s.Locked && d.Screens.Single() == before[1]);
    d.Screens.Add(output.Detached! with { Connection = 780 });
    Require(s.Observe().Result == Result.Restored && d.Screens[1].Color == before[0].Color);
});

Console.WriteLine($"{passed} recovery scenarios passed.");

sealed class InterruptedOutput(SampleDesktop desktop, bool detachFirst = false) : IColorOutput
{
    public Display? Detached { get; private set; }
    public IReadOnlyList<Display> Snapshot() => desktop.Snapshot();
    public bool TrySetColor(Display expected, Tone color)
    {
        if (expected.Key == Laptop && Detached is null)
        {
            Detached = detachFirst ? desktop.Screens.Single(d => d.Key == Portable) : expected;
            desktop.Screens.Remove(Detached);
        }
        return desktop.TrySetColor(expected, color);
    }
}
