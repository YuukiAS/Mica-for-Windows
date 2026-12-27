using Mica.Headset;
using static Mica.Headset.Status;

var sony = new Device("pair-a", true, Slots.Available, Link.Disconnected);
var watch = new Observation(true, sony.Id, Session.Active, sony);
var other = sony with { Id = "pair-b" };
var watchOther = watch with { SelectedId = other.Id, Device = other };
int passed = 0;

void Check(string name, Action<ReconnectPolicy> test)
{
    test(new ReconnectPolicy(Timing.Sample));
    Console.WriteLine($"PASS {name}");
    passed++;
}

static TimeSpan T(int seconds) => TimeSpan.FromSeconds(seconds);

static void Expect(Decision decision, Status status, int remaining = 0, string? send = null)
{
    if (decision.Status != status || decision.Remaining != T(remaining) || decision.Send?.DeviceId != send)
        throw new InvalidOperationException($"Expected {status}, remaining {remaining}, send {send}. Got {decision}.");
}

Check("540 initial combinations, exactly one permitted", _ =>
{
    int allowed = 0;
    foreach (var session in Enum.GetValues<Session>())
    foreach (var slots in Enum.GetValues<Slots>())
    foreach (var link in Enum.GetValues<Link>())
    foreach (var paired in new[] { true, false })
    foreach (var enabled in new[] { true, false })
    foreach (var target in new[] { sony.Id, other.Id, null })
    {
        var d = sony with { Slots = slots, Paired = paired, Link = link };
        var p = new ReconnectPolicy(Timing.Sample);
        var request = p.Step(T(0), new(enabled, target, session, d)).Send;
        var eligible = enabled && paired && target == sony.Id && session == Session.Active &&
            link == Link.Disconnected && slots == Slots.Available;
        if ((request is not null) != eligible)
            throw new InvalidOperationException("Incorrect initial eligibility.");
        if (request is not null)
            allowed++;
    }
    if (allowed != 1)
        throw new InvalidOperationException("Unexpected eligibility coverage.");
});

Check("selection and pairing required, other device ignored", p =>
{
    Expect(p.Step(T(0), watch with { SelectedId = null }), NoSelection);
    Expect(p.Step(T(0), watch with { Device = null }), AwaitingDevice);
    Expect(p.Step(T(0), watch with { Device = other }), AwaitingDevice);
    Expect(p.Step(T(0), watch with { Device = sony with { Paired = false } }), Unpaired);
    Expect(p.Step(T(0), watch), RequestPending, 10, sony.Id);
});

Check("phone retained, unknown and full capacity both block", p =>
{
    Expect(p.Step(T(0), watch with { Device = sony with { Slots = Slots.Unknown } }), SlotsUnknown);
    Expect(p.Step(T(3), watch with { Device = sony with { Slots = Slots.Full } }), SlotsFull);
    Expect(p.Step(T(8), watch), RequestPending, 10, sony.Id);
    Expect(p.Step(T(8), watch), RequestPending, 10);
});

Check("sign-in, unlock, activity and wake each re-evaluate once", _ =>
{
    foreach (var state in Enum.GetValues<Session>().Where(s => s != Session.Active))
    {
        var p = new ReconnectPolicy(Timing.Sample);
        Expect(p.Step(T(0), watch with { Session = state }), SessionPaused);
        Expect(p.Step(T(80), watch), RequestPending, 10, sony.Id);
        Expect(p.Step(T(80), watch), RequestPending, 10);
    }
});

Check("lock during request suppresses new attempts, late wake does not burst", p =>
{
    Expect(p.Step(T(0), watch), RequestPending, 10, sony.Id);
    Expect(p.Step(T(15), watch with { Session = Session.Locked }), SessionPaused);
    Expect(p.Step(T(19), watch), BackingOff, 1);
    Expect(p.Step(T(20), watch), RequestPending, 10, sony.Id);
    Expect(p.Step(T(600), watch), RequestPending, 10, sony.Id);
    Expect(p.Step(T(600), watch), RequestPending, 10);
});

Check("driver acceptance is not playback, duplicates cannot extend deadline", p =>
{
    var attempt = p.Step(T(0), watch).Send!;
    Expect(p.Step(T(1), watch, new(attempt, true)), Accepted, 30);
    Expect(p.Step(T(2), watch, new(attempt, false)), Accepted, 29);
    Expect(p.Step(T(7), watch with { Device = sony with { Link = Link.Connected } }), Connected);
    Expect(p.Step(T(600), watch with { Device = sony with { Link = Link.Connected } }), Connected);
    Expect(p.Step(T(650), watch with { Device = sony with { Link = Link.AudioReady } }), AudioReady);
});

Check("unanswered driver and missing playback both time out", p =>
{
    var stale = p.Step(T(0), watch).Send!;
    Expect(p.Step(T(10), watch, new(stale, true)), BackingOff, 10);
    var retry = p.Step(T(20), watch).Send!;
    Expect(p.Step(T(21), watch, new(stale, false)), RequestPending, 9);
    Expect(p.Step(T(22), watch, new(retry, true)), Accepted, 30);
    Expect(p.Step(T(52), watch), BackingOff, 30);
});

Check("bounded backoff and successful connection reset", p =>
{
    int t = 0;
    foreach (int delay in new[] { 10, 30, 90, 300, 300 })
    {
        var attempt = p.Step(T(t), watch).Send!;
        Expect(p.Step(T(t), watch, new(attempt, false)), BackingOff, delay);
        t += delay;
        Expect(p.Step(T(t - 1), watch), BackingOff, 1);
    }
    Expect(p.Step(T(t), watch with { Device = sony with { Link = Link.AudioReady } }), AudioReady);
    var fresh = p.Step(T(t + 1), watch).Send!;
    Expect(p.Step(T(t + 1), watch, new(fresh, false)), BackingOff, 10);
});

Check("manual pause survives sleep, disable, reselect and stale reply", p =>
{
    var stale = p.Step(T(0), watch).Send!;
    Expect(p.Step(T(1), watch, manualDisconnectId: sony.Id), ManuallyPaused, 900);
    Expect(p.Step(T(2), watch with { Enabled = false }, new(stale, true)), Disabled);
    Expect(p.Step(T(5), watchOther), RequestPending, 10, other.Id);
    Expect(p.Step(T(30), watch with { Session = Session.Asleep }), ManuallyPaused, 871);
    Expect(p.Step(T(900), watch), ManuallyPaused, 1);
    Expect(p.Step(T(901), watch), RequestPending, 10, sony.Id);
});

Check("unrelated manual disconnect and stale device response cannot affect new target", p =>
{
    var old = p.Step(T(0), watch).Send!;
    Expect(p.Step(T(1), watchOther, manualDisconnectId: sony.Id), RequestPending, 10, other.Id);
    Expect(p.Step(T(2), watchOther, new(old, true)), RequestPending, 9);
    Expect(p.Step(T(5), watchOther, manualDisconnectId: sony.Id), RequestPending, 6);
});

Check("disable retires request without unpairing, re-enable respects outstanding deadline", p =>
{
    var old = p.Step(T(0), watch).Send!;
    Expect(p.Step(T(1), watch with { Enabled = false }), Disabled);
    Expect(p.Step(T(2), watch, new(old, true)), BackingOff, 8);
    Expect(p.Step(T(10), watch), RequestPending, 10, sony.Id);
    Expect(p.Step(T(11), watch with { Enabled = false }), Disabled);
    Expect(p.Step(T(900), watch with { Enabled = false }), Disabled);
});

Check("manual reconnect clears pause before an accidental drop", _ =>
{
    foreach (var link in new[] { Link.Connected, Link.AudioReady })
    foreach (var enabled in new[] { true, false })
    {
        var p = new ReconnectPolicy(Timing.Sample);
        var connected = watch with { Device = sony with { Link = link } };
        // A stale snapshot from the disconnect event must not cancel that new pause.
        Expect(p.Step(T(0), connected, manualDisconnectId: sony.Id), ManuallyPaused, 900);
        Expect(p.Step(T(1), watch), ManuallyPaused, 899);
        Expect(p.Step(T(2), connected with { Enabled = enabled }),
            !enabled ? Disabled : link == Link.Connected ? Connected : AudioReady);
        Expect(p.Step(T(3), watch), RequestPending, 10, sony.Id);
    }
});

Check("long sleep or lock while in flight counts elapsed backoff exactly once", _ =>
{
    foreach (var session in new[] { Session.Locked, Session.Asleep })
    foreach (var accepted in new[] { true, false })
    {
        var p = new ReconnectPolicy(Timing.Sample);
        var ticket = p.Step(T(0), watch).Send!;
        if (accepted)
            Expect(p.Step(T(1), watch, new(ticket, true)), Accepted, 30);
        Expect(p.Step(T(2), watch with { Session = session }), SessionPaused);
        Expect(p.Step(T(7200), watch), RequestPending, 10, sony.Id);
        Expect(p.Step(T(7200), watch), RequestPending, 10);
    }
});

Check("matching replies survive missing or unrelated device observations", _ =>
{
    foreach (var snapshot in new Device?[] { null, other })
    foreach (var accepted in new[] { true, false })
    {
        var p = new ReconnectPolicy(Timing.Sample);
        var ticket = p.Step(T(0), watch).Send!;
        Expect(p.Step(T(1), watch with { Device = snapshot }, new(ticket, accepted)), AwaitingDevice);
        Expect(p.Step(T(2), watch), accepted ? Accepted : BackingOff, accepted ? 29 : 9);
    }
});

Check("expired requests with no device snapshot never authorize sending", p =>
{
    var old = p.Step(T(0), watch).Send!;
    Expect(p.Step(T(16), watch with { Device = null }, new(old, true)), AwaitingDevice);
    Expect(p.Step(T(17), watch), BackingOff, 3);
    Expect(p.Step(T(120), watch with { Device = other }), AwaitingDevice);
    Expect(p.Step(T(121), watch), RequestPending, 10, sony.Id);
});

Check("monotonic clock required", p =>
{
    p.Step(T(2), watch);
    try { p.Step(T(1), watch); }
    catch (ArgumentOutOfRangeException) { return; }
    throw new InvalidOperationException("Accepted backwards time.");
});

Console.WriteLine($"{passed} policy scenarios passed.");
