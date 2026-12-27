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
internal sealed class Receiver(Inbox inbox, int delayMs = 0)
{
    sealed class Request(Peer peer, Offer offer)
    {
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
    public int Received { get; private set; }
    public int Expected { get; private set; }
    public Receipt? Last { get; private set; }
    public int CancelCount { get; private set; }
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
        active?.Decision.TrySetCanceled();
        active = null;
    }

    static HttpResponseMessage Reply(int code) => new((HttpStatusCode)code);
    static bool Valid(Offer? offer)
    {
        if (offer?.Info is not { Protocol: "https", Version: "2.2" } ||
            offer.Files is not { Count: >= 1 and <= 16 }) return false;
        int total = 0;
        foreach (var (id, file) in offer.Files)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || file == null || id != file.Id ||
                !Inbox.SafeLeaf(file.FileName) || file.Size is < 0 or > 4 * 1024 * 1024 ||
                string.IsNullOrWhiteSpace(file.FileType) || file.Sha256 != null) return false;
            total += file.Size;
        }
        return total <= 8 * 1024 * 1024;
    }

    public async Task<HttpResponseMessage> HandleAsync(Peer peer, HttpRequestMessage http, CancellationToken token)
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
            var request = new Request(peer, offer!);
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
                Changed?.Invoke();
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(request.Ticket) };
            }
            finally
            {
                if (active == request && request.Ticket == null) active = null;
            }
        }

        var query = HttpUtility.ParseQueryString(uri.Query);
        string? sessionId = query["sessionId"];
        if (string.IsNullOrEmpty(sessionId)) return Reply(400);
        var current = active;
        if (current?.Ticket is not { } ticket || ticket.SessionId != sessionId) return Reply(409);
        if (current.Peer.Id != peer.Id) return Reply(403);
        if (uri.AbsolutePath == Route.Cancel)
        {
            active = null;
            current.Staged.Clear();
            CancelCount++;
            return Reply(200);
        }
        if (uri.AbsolutePath != Route.Upload) return Reply(404);
        string? fileId = query["fileId"], key = query["token"];
        if (string.IsNullOrEmpty(fileId) || string.IsNullOrEmpty(key) || http.Content == null) return Reply(400);
        if (!ticket.Files.TryGetValue(fileId, out var expected) || expected != key) return Reply(403);
        if (current.Uploading || current.Staged.Any(p => p.Metadata.Id == fileId)) return Reply(409);

        current.Uploading = true;
        bool keep = false;
        try
        {
            Item item = current.Offer.Files[fileId];
            using var stream = await http.Content.ReadAsStreamAsync(token);
            byte[] data = new byte[item.Size];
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
        catch (IOException) { return Reply(500); }
        catch (UnauthorizedAccessException) { return Reply(500); }
        finally
        {
            current.Uploading = false;
            if (!keep && active == current) active = null;
        }
    }
}
