using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;
using System.Windows.Threading;

namespace Mica.Transfer;

// One dispatcher owns this receiver. The fixture peer comes from the in-process
// transport, never the user-supplied alias. Production TLS is outside this sample.
internal sealed class Receiver(Inbox inbox, int delayMs = 0, int idleMs = 60_000)
{
    sealed class Request(object link, Peer peer, Offer offer)
    {
        public object Link { get; } = link;
        public DispatcherTimer? IdleTimer;
        public CancellationTokenSource Lifetime { get; } = new();
        public bool Expired;
        public Peer Peer { get; } = peer;
        public Offer Offer { get; } = offer;
        public TaskCompletionSource<string[]?> Decision { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Ticket? Ticket;
        public List<Parcel> Staged { get; } = [];
        public bool Uploading;
    }

    Request? active;
    public Dispatcher Owner { get; } = Dispatcher.CurrentDispatcher;
    public bool Busy => active != null;
    public bool Waiting => active != null && !active.Decision.Task.IsCompleted;
    public Offer? Pending => Waiting ? active!.Offer : null;
    public long Received { get; private set; }
    public long Expected { get; private set; }
    public bool Issued => active?.Ticket != null;
    public Receipt? Last { get; private set; }
    public int CancelCount { get; private set; }
    internal int CancelAttempts { get; private set; }
    public event Action? Changed;

    public bool Decide(params string[] ids)
    {
        Owner.VerifyAccess();
        if (!Waiting || ids.Length != ids.Distinct().Count() ||
            ids.Any(id => !active!.Offer.Files.ContainsKey(id))) return false;
        bool decided = active!.Decision.TrySetResult(ids.Length == 0 ? null : ids);
        Changed?.Invoke();
        return decided;
    }

    public void Shutdown()
    {
        Owner.VerifyAccess();
        if (active is { } request) Release(request);
    }

    public void Disconnect(object link)
    {
        Owner.VerifyAccess();
        if (active is { } request && ReferenceEquals(request.Link, link)) Release(request);
    }

    void Release(Request request)
    {
        if (request != active) return;
        active = null;
        request.IdleTimer?.Stop();
        request.Staged.Clear();
        request.Decision.TrySetCanceled();
        request.Lifetime.Cancel();
        request.Lifetime.Dispose();
        Changed?.Invoke();
    }

    void Renew(Request request)
    {
        if (request.IdleTimer == null)
        {
            request.IdleTimer = new DispatcherTimer(DispatcherPriority.Normal, Owner)
            {
                Interval = TimeSpan.FromMilliseconds(idleMs)
            };
            request.IdleTimer.Tick += (_, _) =>
            {
                request.Expired = true;
                Release(request);
            };
        }
        request.IdleTimer.Stop();
        request.IdleTimer.Start();
    }

    static HttpResponseMessage Reply(int code) => new((HttpStatusCode)code);
    static bool Valid(Offer? offer)
    {
        if (offer?.Info is not { Protocol: "https", Version: "2.0" or "2.1" or "2.2" } ||
            offer.Files is not { Count: >= 1 and <= 16 }) return false;
        long total = 0;
        foreach (var (id, file) in offer.Files)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || file == null || id != file.Id ||
                !Inbox.SafeLeaf(file.FileName) || file.Size is < 0 or > 4 * 1024 * 1024 ||
                string.IsNullOrWhiteSpace(file.FileType) || file.Sha256 != null) return false;
            total += file.Size;
        }
        return total <= 8 * 1024 * 1024;
    }

    public async Task<HttpResponseMessage> HandleAsync(object link, Peer peer, HttpRequestMessage http, CancellationToken token)
    {
        Owner.VerifyAccess();
        token.ThrowIfCancellationRequested();
        if (!peer.Paired) return Reply(403);
        if (http.Method != HttpMethod.Post || http.RequestUri is not { } uri) return Reply(400);
        if (uri.AbsolutePath == Route.Prepare)
        {
            if (active != null) return Reply(409);
            if (http.Content == null) return Reply(400);
            Offer? offer;
            try { offer = await http.Content.ReadFromJsonAsync<Offer>(token); }
            catch (JsonException) { return Reply(400); }
            if (!Valid(offer)) return Reply(400);
            // Reading JSON can yield to another request.
            if (active != null) return Reply(409);
            var request = new Request(link, peer, offer!);
            active = request;
            Last = null;
            Expected = Received = 0;
            try
            {
                Changed?.Invoke();
                var selected = await request.Decision.Task.WaitAsync(token);
                token.ThrowIfCancellationRequested();
                if (selected == null) return Reply(403);
                if (active != request) return Reply(409);
                Expected = selected.Sum(id => request.Offer.Files[id].Size);
                request.Ticket = new(Guid.NewGuid().ToString("N"),
                    selected.ToDictionary(id => id, _ => Guid.NewGuid().ToString("N")));
                Renew(request);
                Changed?.Invoke();
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(request.Ticket) };
            }
            finally
            {
                if (request.Ticket == null) Release(request);
            }
        }

        var query = HttpUtility.ParseQueryString(uri.Query);
        string? sessionId = query["sessionId"];
        if (string.IsNullOrEmpty(sessionId)) return Reply(400);
        if (uri.AbsolutePath == Route.Cancel) CancelAttempts++;
        var current = active;
        if (current?.Ticket is not { } ticket) return Reply(409);
        if (current.Peer.Id != peer.Id) return Reply(403);
        if (ticket.SessionId != sessionId) return Reply(409);
        if (uri.AbsolutePath == Route.Cancel)
        {
            CancelCount++;
            Release(current);
            return Reply(200);
        }
        if (uri.AbsolutePath != Route.Upload) return Reply(404);
        string? fileId = query["fileId"], key = query["token"];
        if (string.IsNullOrEmpty(fileId) || string.IsNullOrEmpty(key) || http.Content == null) return Reply(400);
        if (!ticket.Files.TryGetValue(fileId, out var expected) || expected != key) return Reply(403);
        if (current.Uploading || current.Staged.Any(p => p.Metadata.Id == fileId)) return Reply(409);

        using var upload = CancellationTokenSource.CreateLinkedTokenSource(token, current.Lifetime.Token);
        token = upload.Token;
        current.Uploading = true;
        Renew(current);
        bool keep = false;
        try
        {
            Item item = current.Offer.Files[fileId];
            using var stream = await http.Content.ReadAsStreamAsync(token);
            // Valid() has already enforced the in-memory fixture cap.
            byte[] data = new byte[checked((int)item.Size)];
            if (data.Length == 0 && delayMs > 0) await Task.Delay(delayMs, token);
            int offset = 0;
            while (offset < data.Length)
            {
                if (delayMs > 0) await Task.Delay(delayMs, token);
                int amount = Math.Min(4096, data.Length - offset);
                int read = await stream.ReadAsync(data.AsMemory(offset, amount), token);
                if (current != active) return Reply(409);
                if (read == 0) return Reply(400);
                offset += read;
                Received += read;
                Renew(current);
                Changed?.Invoke();
            }
            if (await stream.ReadAsync(new byte[1], token) != 0) return Reply(400);
            token.ThrowIfCancellationRequested();
            if (current != active) return Reply(409);
            current.Staged.Add(new(item, data));
            if (current.Staged.Count == ticket.Files.Count)
                Last = inbox.Publish(current.Staged);
            else keep = true;
            return Reply(200);
        }
        catch (OperationCanceledException) when (current.Expired) { return Reply(408); }
        catch (IOException) { return Reply(500); }
        catch (UnauthorizedAccessException) { return Reply(500); }
        finally
        {
            current.Uploading = false;
            if (!keep) Release(current);
        }
    }
}
