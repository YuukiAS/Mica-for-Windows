namespace Mica.Audio;

public enum Capacity { Unknown, Full, Available }
public enum Session { Active, Locked, Idle, Asleep }
public enum Output { Unknown, Headset, Speakers, Other }
public enum Command { Connect, Disconnect }

public sealed record Headset(Guid Id, string Name, Capacity Capacity, bool AudioReady,
    Output Output, bool Paired = true, bool PhoneKnown = false)
{
    public override string ToString() => Name;
}

public sealed record Snapshot(bool BluetoothOn, IReadOnlyList<Headset> Devices)
{
    public Headset? Find(Guid id) => id != Guid.Empty && Devices.Count(x => x.Id == id) == 1
        ? Devices.FirstOrDefault(x => x.Id == id && x.Paired) : null;
}

public interface IHeadsetBackend
{
    Task<Snapshot> ReadAsync(CancellationToken token);
    Task<bool> RequestAsync(Guid id, Command command, CancellationToken token);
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
    private bool disposed;
    public Guid? Automatic { get; private set; }
    public bool Busy => pending != null;
    public bool ReadFailed { get; private set; }
    public Snapshot Last { get; private set; } = new(false, []);
    public bool Paused(Guid id) => elapsed() < For(id).PauseUntil;
    public bool Manual(Guid id) => For(id).Explicit && Paused(id);
    public event Action? Changed;

    public void SetAutomatic(Guid? id)
    {
        if (id == Guid.Empty) throw new ArgumentException(nameof(id));
        Automatic = id;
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
        return RunAsync(id, Command.Connect, automatic: true);
    }

    public Task RefreshAsync() => RunAsync(null, null);
    public Task OnceAsync(Guid id) => RunAsync(id, Command.Connect);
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
        var snapshot = await backend.ReadAsync(token);
        token.ThrowIfCancellationRequested();
        Last = snapshot;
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
        using var source = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        pending = source;
        var token = source.Token;
        Changed?.Invoke();
        try
        {
            await ReadAsync(token);
            if (target is not Guid id || command == null || session is Session.Locked or Session.Asleep ||
                automatic && session == Session.Idle) return;
            var h = For(id);
            if (!Last.BluetoothOn || Last.Find(id) is not { } device)
            {
                if (automatic) Delay(h);
                return;
            }
            bool connect = command == Command.Connect;
            if (connect == device.AudioReady) return;
            if (connect && (Paused(id) || elapsed() < h.RetryAt)) return;
            if (connect && device.Capacity != Capacity.Available)
            {
                if (automatic) Delay(h);
                return;
            }

            // Retain a quiet window across cancellation and target changes.
            if (connect) h.RetryAt = elapsed() + TimeSpan.FromSeconds(30);
            bool accepted = await backend.RequestAsync(id, command.Value, token);
            token.ThrowIfCancellationRequested();
            if (accepted)
            {
                for (int i = 0; i < 30; i++)
                {
                    await ReadAsync(token);
                    if (Last.Find(id) is not { } measured) break;
                    if (measured.AudioReady == connect)
                    {
                        if (!connect) Pause(h, deliberate: true);
                        else
                        {
                            h.RetryAt = h.PauseUntil = default;
                            h.Failures = 0;
                        }
                        return;
                    }
                    await Task.Delay(1000, token);
                }
            }
            if (connect) Delay(h);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A timed-out scan is not evidence of the previously seen device.
            if (automatic && Automatic == target && session == Session.Active && target is Guid id)
                Delay(For(id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or
            System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or
            InvalidCastException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            ReadFailed = true;
            Last = new(false, []);
            if (target is Guid id) Delay(For(id));
        }
        finally
        {
            pending = null;
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        disposed = true;
        Automatic = null;
        pending?.Cancel();
    }
}
