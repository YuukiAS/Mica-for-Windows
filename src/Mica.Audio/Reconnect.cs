namespace Mica.Audio;

public enum Capacity { Unknown, Full, Available }
public enum Session { Active, Locked, Idle, Asleep }
public enum Output { Unknown, Headset, Speakers, Other }
public enum Command { Connect, Disconnect, ColdConnect }

public enum AttachResult
{
    None, Checking, Accepted, Connected, Disconnected, NoAdapter, RadioOff, TargetMissing,
    PairedOffline, OccupancyUnknown, SlotsFull, PhoneBusy, AccessDenied, ProfileUnavailable,
    Rejected, TimedOut, Cancelled, Paused, Backoff, Failed
}

public sealed record Headset(Guid Id, string Name, Capacity Capacity, bool AudioReady,
    Output Output, bool Paired = true, bool PhoneKnown = false)
{
    internal string? ClassicId { get; init; }
    internal bool Linked { get; init; }
    public override string ToString() => Name;
}

public sealed record Snapshot(bool BluetoothOn, IReadOnlyList<Headset> Devices)
{
    public bool AdapterPresent { get; init; } = true;
    internal AttachResult Check(Guid id, Command command)
    {
        if (!AdapterPresent) return AttachResult.NoAdapter;
        if (!BluetoothOn) return AttachResult.RadioOff;
        if (Find(id) is not { } device) return AttachResult.TargetMissing;
        if (command == Command.Disconnect)
            return device.AudioReady ? AttachResult.None : AttachResult.Disconnected;
        if (command is not (Command.Connect or Command.ColdConnect)) return AttachResult.Rejected;
        if (device.AudioReady) return AttachResult.Connected;
        return Blocked(device.Capacity, device.PhoneKnown,
            !device.Linked && !string.IsNullOrWhiteSpace(device.ClassicId), command);
    }

    internal static AttachResult Blocked(Capacity capacity, bool phone, bool offline, Command command) =>
        capacity switch
        {
            Capacity.Available => AttachResult.None,
            Capacity.Full when phone => AttachResult.PhoneBusy,
            Capacity.Full => AttachResult.SlotsFull,
            Capacity.Unknown when offline && !phone && command == Command.ColdConnect => AttachResult.None,
            _ when offline => AttachResult.PairedOffline,
            _ => AttachResult.OccupancyUnknown
        };

    public Headset? Find(Guid id) => id != Guid.Empty && Devices.Count(x => x.Id == id) == 1
        ? Devices.FirstOrDefault(x => x.Id == id && x.Paired) : null;
}

public interface IHeadsetBackend
{
    Task<Snapshot> ReadAsync(CancellationToken token);
    Task<AttachResult> RequestAsync(Guid id, Command command, CancellationToken token);
}

// All transitions are serialized on the owning dispatcher. The backend also
// checks pairing, capacity and identity immediately before a native request.
public sealed class Reconnect(IHeadsetBackend backend, Func<TimeSpan> elapsed) : IDisposable
{
    private sealed class History
    {
        public TimeSpan PauseUntil, RetryAt;
        public int Failures;
        public bool WasReady, Explicit;
    }

    private static readonly int[] Delays = [10, 30, 90, 300];
    private readonly Dictionary<Guid, History> history = [];
    private History For(Guid id) => history.TryGetValue(id, out var h) ? h : history[id] = new();
    private CancellationTokenSource? pending;
    private Session session;
    private bool singleAttempt, disposed;
    public HeadsetSettings Settings { get; private set; }
    public Guid? Automatic => Settings.Id;
    public AttachResult Result { get; private set; }
    public TimeSpan RetryAfter(Guid id) => TimeSpan.FromTicks(Math.Max(0, (For(id).RetryAt - elapsed()).Ticks));
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(40);
    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);
    public bool Busy => pending != null;
    public bool ReadFailed { get; private set; }
    public Snapshot Last { get; private set; } = new(false, []);
    public bool Paused(Guid id) => elapsed() < For(id).PauseUntil;
    public bool Manual(Guid id) => For(id).Explicit && Paused(id);
    public event Action? Changed;

    public void CancelOnce()
    {
        if (singleAttempt) pending?.Cancel();
    }

    public void SetAutomatic(Guid? id, bool allowColdAttachWhenOccupancyUnknown = false)
    {
        if (id == Guid.Empty) throw new ArgumentException(nameof(id));
        Settings = new(id, id.HasValue && allowColdAttachWhenOccupancyUnknown);
        pending?.Cancel();
        Changed?.Invoke();
    }

    public Task ActivityAsync(Session next)
    {
        session = next;
        if (next != Session.Active) pending?.Cancel();
        return TickAsync();
    }

    public Task TickAsync()
    {
        if (Automatic is not Guid id || session != Session.Active || Busy) return Task.CompletedTask;
        var h = For(id);
        if (Paused(id) || elapsed() < h.RetryAt) return Task.CompletedTask;
        return RunAsync(id, Settings.AllowColdAttachWhenOccupancyUnknown
            ? Command.ColdConnect : Command.Connect, automatic: true);
    }

    public Task RefreshAsync() => RunAsync(null, null);
    public Task OnceAsync(Guid id) => RunAsync(id, Command.Connect);
    public Task ColdOnceAsync(Guid id) => RunAsync(id, Command.ColdConnect);
    public Task DisconnectAsync(Guid id) => RunAsync(id, Command.Disconnect);
    public Task ResumeAsync(Guid id)
    {
        if (Busy || Last.Find(id) == null) return Task.CompletedTask;
        For(id).PauseUntil = TimeSpan.Zero;
        return OnceAsync(id);
    }

    private void Pause(History h, bool deliberate = false)
    {
        h.Explicit = deliberate;
        h.PauseUntil = elapsed() + TimeSpan.FromMinutes(15);
        h.Failures = 0;
        h.RetryAt = default;
        h.WasReady = false;
    }

    private void Delay(History h)
    {
        h.RetryAt = elapsed() + TimeSpan.FromSeconds(Delays[h.Failures]);
        h.Failures = Math.Min(h.Failures + 1, Delays.Length - 1);
    }

    private async Task ReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var snapshot = await backend.ReadAsync(token).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        Last = snapshot.BluetoothOn && snapshot.AdapterPresent ? snapshot :
            snapshot with { Devices = snapshot.Devices.Select(device => device with { AudioReady = false }).ToArray() };
        ReadFailed = false;
        if (Automatic is not Guid id || Last.Find(id) is not { } current) return;
        var h = For(id);
        // Windows does not identify the user's Disconnect gesture. Allow the
        // same quiet period after an observed loss as after the in-app action.
        if (h.WasReady && !current.AudioReady) Pause(h);
        h.WasReady = current.AudioReady;
        if (current.AudioReady)
        {
            h.RetryAt = h.PauseUntil = default;
            h.Failures = 0;
        }
    }

    private async Task RunAsync(Guid? target, Command? command, bool automatic = false)
    {
        if (disposed || Busy) return;
        using var timeout = new CancellationTokenSource(Timeout);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        Result = AttachResult.Checking;
        pending = source;
        var token = source.Token;
        bool submitted = false;
        singleAttempt = !automatic && command is Command.Connect or Command.ColdConnect;
        try
        {
            Changed?.Invoke();
            await ReadAsync(token);
            if (target is not Guid id || command == null) { Result = AttachResult.None; return; }
            var h = For(id);
            bool connect = command is Command.Connect or Command.ColdConnect;
            if (session is Session.Locked or Session.Asleep || automatic && session == Session.Idle ||
                connect && Paused(id))
            {
                Result = AttachResult.Paused;
                return;
            }
            if (connect && elapsed() < h.RetryAt) { Result = AttachResult.Backoff; return; }
            Result = Last.Check(id, command.Value);
            if (Result != AttachResult.None)
            {
                if (automatic && Result != AttachResult.Connected) Delay(h);
                return;
            }

            // Keep a quiet window even if cancellation races a native request.
            submitted = connect;
            var response = await backend.RequestAsync(id, command.Value, token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (response == AttachResult.Accepted)
            {
                for (int i = 0; i < 30; i++)
                {
                    await ReadAsync(token);
                    Result = Last.Check(id, command.Value);
                    if (Result == (connect ? AttachResult.Connected : AttachResult.Disconnected))
                    {
                        if (!connect) Pause(h, deliberate: true);
                        else
                        {
                            h.RetryAt = h.PauseUntil = default;
                            h.Failures = 0;
                        }
                        return;
                    }
                    if (Result is AttachResult.NoAdapter or AttachResult.RadioOff or AttachResult.TargetMissing)
                        break;
                    if (Result is AttachResult.PhoneBusy or AttachResult.SlotsFull) break;
                    Result = AttachResult.TimedOut;
                    await Task.Delay(PollInterval, token);
                }
            }
            else Result = response is AttachResult.Connected or AttachResult.Disconnected or AttachResult.None
                ? AttachResult.Rejected : response;
            if (connect) Delay(h);
        }
        catch (OperationCanceledException)
        {
            Result = timeout.IsCancellationRequested ? AttachResult.TimedOut : AttachResult.Cancelled;
            if (submitted && token.IsCancellationRequested && !timeout.IsCancellationRequested && target is Guid cancelled)
                For(cancelled).RetryAt = elapsed() + TimeSpan.FromSeconds(30);
            if (Result == AttachResult.TimedOut || !token.IsCancellationRequested)
            {
                Last = new(false, []);
                ReadFailed = true;
                if (target is Guid id) Delay(For(id));
            }
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or
            System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or
            InvalidCastException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            Result = e switch
            {
                UnauthorizedAccessException => AttachResult.AccessDenied,
                TimeoutException => AttachResult.TimedOut,
                _ => AttachResult.Failed
            };
            ReadFailed = true;
            Last = new(false, []);
            if (target is Guid id) Delay(For(id));
        }
        finally
        {
            singleAttempt = false;
            pending = null;
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        disposed = true;
        Settings = default;
        pending?.Cancel();
    }
}
