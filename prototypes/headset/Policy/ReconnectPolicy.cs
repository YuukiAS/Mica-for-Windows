namespace Mica.Headset;

public enum Session { Active, SignedOut, Locked, Idle, Asleep }
public enum Slots { Unknown, Full, Available }
public enum Link { Disconnected, Connected, AudioReady }

public sealed record Device(string Id, bool Paired, Slots Slots, Link Link);
public sealed record Observation(bool Enabled, string? SelectedId, Session Session, Device? Device);
public sealed record Attempt(long Sequence, string DeviceId);
public sealed record Reply(Attempt Attempt, bool Accepted);

public enum Status
{
    Disabled, NoSelection, AwaitingDevice, Unpaired, SessionPaused, ManuallyPaused,
    SlotsUnknown, SlotsFull, BackingOff, RequestPending, Accepted, Connected, AudioReady
}

// Only the decision that starts a new request carries Send. Re-reading the current status
// or receiving a duplicate event must not reissue that request.
public sealed record Decision(Status Status, TimeSpan Remaining = default, Attempt? Send = null);

public sealed record Timing(TimeSpan DriverTimeout, TimeSpan AudioTimeout, TimeSpan ManualPause,
    IReadOnlyList<TimeSpan> Backoff)
{
    // Test inputs for the simulator, not a production timing recommendation.
    public static Timing Sample => new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(15), [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(90), TimeSpan.FromMinutes(5)]);
}

// Called serially by the owner. All times are monotonic elapsed times, never wall-clock dates.
// There are no timers, device APIs or background services in this policy.
public sealed class ReconnectPolicy
{
    private sealed class History
    {
        public TimeSpan PauseUntil;
        public TimeSpan RetryAt;
        public int Failures;
    }

    private readonly Dictionary<string, History> history = new(StringComparer.Ordinal);
    private readonly Timing timing;
    private TimeSpan lastTime;
    private long sequence;
    private Attempt? pending;
    private TimeSpan deadline;
    private bool accepted;

    public ReconnectPolicy(Timing timing)
    {
        if (timing.DriverTimeout <= TimeSpan.Zero || timing.AudioTimeout <= TimeSpan.Zero ||
            timing.ManualPause <= TimeSpan.Zero || timing.Backoff.Count == 0 ||
            timing.Backoff.Any(delay => delay <= TimeSpan.Zero))
            throw new ArgumentOutOfRangeException(nameof(timing));
        this.timing = timing with { Backoff = timing.Backoff.ToArray() };
    }

    public Decision Step(TimeSpan now, Observation input, Reply? reply = null, string? manualDisconnectId = null)
    {
        if (now < lastTime)
            throw new ArgumentOutOfRangeException(nameof(now));
        lastTime = now;

        if (pending is not null && (!input.Enabled || pending.DeviceId != input.SelectedId))
            CancelPending();

        // Remember deliberate disconnects even across a feature toggle or a change of target.
        // An unrelated disconnect never pauses the selected headset.
        if (manualDisconnectId is not null &&
            (manualDisconnectId == input.SelectedId || history.ContainsKey(manualDisconnectId)))
        {
            History manual = For(manualDisconnectId);
            manual.PauseUntil = now + timing.ManualPause;
            manual.Failures = 0;
            manual.RetryAt = default;
            if (pending?.DeviceId == manualDisconnectId)
                pending = null;
        }

        // A confirmed reconnection ends this device's pause even if automation was disabled.
        // A simultaneous manual disconnect wins over a stale connected snapshot.
        if (input.Device is { Paired: true, Link: Link.Connected or Link.AudioReady } linked &&
            !string.IsNullOrWhiteSpace(input.SelectedId) && input.SelectedId == linked.Id &&
            manualDisconnectId != linked.Id)
        {
            pending = null;
            History connected = For(linked.Id);
            connected.PauseUntil = connected.RetryAt = default;
            connected.Failures = 0;
            if (!input.Enabled)
                return new(Status.Disabled);
            return new(linked.Link == Link.AudioReady ? Status.AudioReady : Status.Connected);
        }

        if (!input.Enabled)
            return new(Status.Disabled);
        if (string.IsNullOrWhiteSpace(input.SelectedId))
            return new(Status.NoSelection);
        if (input.Device is { Paired: false } unpaired && input.SelectedId == unpaired.Id)
        {
            CancelPending();
            return new(Status.Unpaired);
        }

        // Replies carry their own attempt and device identity. Device observations can arrive
        // independently. Consume a matching reply or deadline even without a fresh snapshot.
        History h = For(input.SelectedId);
        if (pending is not null)
        {
            if (now >= deadline)
                Fail(deadline, h);
            else if (!accepted && reply?.Attempt == pending)
            {
                if (reply.Accepted)
                {
                    accepted = true;
                    deadline = now + timing.AudioTimeout;
                }
                else
                    Fail(now, h);
            }
        }

        if (input.Device is not { } device || input.SelectedId != device.Id)
            return new(Status.AwaitingDevice);
        if (now < h.PauseUntil)
            return new(Status.ManuallyPaused, h.PauseUntil - now);
        if (input.Session != Session.Active)
            return new(Status.SessionPaused);
        if (pending is not null)
            return new(accepted ? Status.Accepted : Status.RequestPending, deadline - now);
        if (device.Slots != Slots.Available)
            return new(device.Slots == Slots.Full ? Status.SlotsFull : Status.SlotsUnknown);
        if (now < h.RetryAt)
            return new(Status.BackingOff, h.RetryAt - now);

        pending = new Attempt(++sequence, device.Id);
        accepted = false;
        deadline = now + timing.DriverTimeout;
        return new(Status.RequestPending, timing.DriverTimeout, pending);
    }

    private History For(string id)
    {
        if (!history.TryGetValue(id, out var value))
            history[id] = value = new History();
        return value;
    }

    private void CancelPending()
    {
        if (pending is null)
            return;
        // A one-shot command already sent cannot be recalled. Avoid a second one before its deadline.
        For(pending.DeviceId).RetryAt = deadline;
        pending = null;
    }

    private void Fail(TimeSpan failedAt, History h)
    {
        pending = null;
        h.RetryAt = failedAt + timing.Backoff[h.Failures];
        h.Failures = Math.Min(h.Failures + 1, timing.Backoff.Count - 1);
    }
}
