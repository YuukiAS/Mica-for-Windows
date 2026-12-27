using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;

namespace Mica.Transfer;

internal sealed record Device(string Alias, string DeviceType, string Version = "2.2", string Protocol = "https")
{
    public string DeviceModel => "Fixture";
    public string Fingerprint => "fixture-only";
    public int Port => 53317;
}

internal sealed record Item(string Id, string FileName, long Size, string FileType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sha256 = null);
internal sealed record Offer(Device Info, Dictionary<string, Item> Files);
internal sealed record Ticket(string SessionId, Dictionary<string, string> Files);
internal sealed record Parcel(Item Metadata, byte[] Data);
internal sealed record Peer(string Id, string Alias, string Kind, bool Paired);
internal sealed record Receipt(string Folder, string[] Names);
internal sealed record Outcome(int Code, Receipt? Receipt = null);

internal static class Samples
{
    public static readonly Peer Desktop = new("desktop", "演练电脑", "desktop", true);
    public static readonly Peer Phone = new("phone", "我的手机", "mobile", true);
    public static readonly Peer Unknown = new("other", "我的手机", "mobile", false);

    public static Parcel[] Batch()
    {
        static Parcel Text(string id, string name, string body, string type = "text/markdown")
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            return new(new(id, name, bytes.Length, type), bytes);
        }
        var chart = new StringBuilder("sample,light\n");
        for (int i = 0; i < 20000; i++) chart.Append($"{i},{(i * 17) % 101}\n");
        return [
            Text("east", "观测记录.md", "# 东侧观测点\n晴，记录 12 颗流星。\n"),
            Text("west", "观测记录.md", "# 西侧观测点\n少云，记录 9 颗流星。\n"),
            Text("series", "光度曲线.csv", chart.ToString(), "text/csv")
        ];
    }
}

internal static class Route
{
    public const string Root = "/api/localsend/v2/";
    public const string Prepare = Root + "prepare-upload";
    public const string Upload = Root + "upload";
    public const string Cancel = Root + "cancel";
    public static string UploadTo(Ticket ticket, string id) =>
        $"{Upload}?sessionId={Uri.EscapeDataString(ticket.SessionId)}&fileId={Uri.EscapeDataString(id)}" +
        $"&token={Uri.EscapeDataString(ticket.Files[id])}";
}

// HttpClient only talks to this handler. No sockets, DNS, discovery or real peer identity.
internal sealed class FixtureLink(Receiver receiver, Peer peer) : HttpMessageHandler
{
    public static HttpClient Connect(Receiver receiver, Peer peer) => new(new FixtureLink(receiver, peer))
    {
        BaseAddress = new Uri("https://transfer.invalid"), Timeout = System.Threading.Timeout.InfiniteTimeSpan
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        receiver.Owner.InvokeAsync(() => receiver.HandleAsync(this, peer, request, token)).Task.Unwrap();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (receiver.Owner.CheckAccess()) receiver.Disconnect(this);
            else receiver.Owner.InvokeAsync(() => receiver.Disconnect(this));
        }
        base.Dispose(disposing);
    }
}

internal sealed class Sender(Receiver receiver, Peer peer) : IDisposable
{
    readonly HttpClient client = FixtureLink.Connect(receiver, peer);
    readonly CancellationTokenSource stop = new();
    Ticket? current;
    bool disposed;
    bool cancelling;
    internal bool LocalStopRequested => stop.IsCancellationRequested;

    public async Task<Outcome> SendAsync(Parcel[] items, bool truncate)
    {
        var offer = new Offer(new(peer.Alias, peer.Kind), items.ToDictionary(p => p.Metadata.Id, p => p.Metadata));
        try
        {
            using var prepared = await client.PostAsJsonAsync(Route.Prepare, offer, stop.Token);
            if (!prepared.IsSuccessStatusCode) return new((int)prepared.StatusCode);
            current = await prepared.Content.ReadFromJsonAsync<Ticket>(stop.Token)
                ?? throw new InvalidDataException();
            foreach (var part in items.Where(p => current.Files.ContainsKey(p.Metadata.Id)))
            {
                int size = part.Data.Length - (truncate && part.Metadata.Id == "series" ? 100 : 0);
                using var data = new ByteArrayContent(part.Data, 0, size);
                using var response = await client.PostAsync(Route.UploadTo(current, part.Metadata.Id), data, stop.Token);
                if (!response.IsSuccessStatusCode) return new((int)response.StatusCode);
            }
            return receiver.Last is { } receipt ? new(200, receipt) : new(500);
        }
        catch (OperationCanceledException) when (cancelling || stop.IsCancellationRequested) { return new(0); }
        finally
        {
            current = null;
            // A cancelled preparation may already have issued its ticket. Closing
            // this fixture link releases only the matching request at the receiver.
            if (stop.IsCancellationRequested) client.Dispose();
        }
    }

    public async Task CancelAsync()
    {
        cancelling = true;
        try
        {
            if (current is { } ticket)
            {
                using var response = await client.PostAsync($"{Route.Cancel}?sessionId={ticket.SessionId}", null);
            }
        }
        finally
        {
            // A late or rejected cancellation must still stop the local send.
            if (!disposed) stop.Cancel();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stop.Cancel();
        client.Dispose();
        stop.Dispose();
    }
}
