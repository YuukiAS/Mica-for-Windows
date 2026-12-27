using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;

namespace Mica.Transfer;

internal sealed class CheckFailed(string detail) : Exception(detail);

internal static class Checks
{
    internal static async Task Until(Func<bool> condition, string step)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(12)) throw new CheckFailed("Timeout: " + step);
            await Task.Delay(15);
        }
    }

    internal static async Task<int> ProtocolAsync()
    {
        int checks = 0;
        void Check(bool ok, string detail)
        {
            if (!ok) throw new CheckFailed($"Protocol step {checks + 1}: {detail}");
            checks++;
        }
        var inbox = new Inbox();
        var receiver = new Receiver(inbox);
        using var client = FixtureLink.Connect(receiver, Samples.Phone);
        using var stranger = FixtureLink.Connect(receiver, Samples.Unknown);
        using var other = FixtureLink.Connect(receiver, Samples.Desktop);
        var batch = Samples.Batch();
        var files = batch.ToDictionary(p => p.Metadata.Id, p => p.Metadata);
        var offer = new Offer(new("我的手机", "mobile"), files);

        async Task Expect(Task<HttpResponseMessage> request, int code)
        {
            using var response = await request;
            Check((int)response.StatusCode == code, $"expected {code}, got {(int)response.StatusCode}");
        }
        Task<HttpResponseMessage> Attempt(Item part) =>
            client.PostAsJsonAsync(Route.Prepare, offer with { Files = new() { ["east"] = part } });
        var sample = batch[0].Metadata;
        foreach (string name in new[] { "../other", @"..\other", @"D:\fixture", "folder/file", ".", "..",
            "AUX.txt", "con .log", "COM1", "lpt².pdf", "input:stream", "test.", "file ", "a\0b", "" })
            await Expect(Attempt(sample with { FileName = name }), 400);
        await Expect(Attempt(sample with { Size = -1 }), 400);
        await Expect(Attempt(sample with { Size = 4 * 1024 * 1024 + 1 }), 400);
        await Expect(Attempt(sample with { Id = "mismatch" }), 400);
        await Expect(Attempt(sample with { Sha256 = "unsupported" }), 400);
        await Expect(client.PostAsJsonAsync(Route.Prepare, offer with { Files = [] }), 400);
        var tooMany = Enumerable.Range(1, 17).ToDictionary(i => $"sample-{i}",
            i => sample with { Id = $"sample-{i}" });
        await Expect(client.PostAsJsonAsync(Route.Prepare, offer with { Files = tooMany }), 400);
        var tooLarge = files.ToDictionary(pair => pair.Key, pair => pair.Value with { Size = 3 * 1024 * 1024 });
        await Expect(client.PostAsJsonAsync(Route.Prepare, offer with { Files = tooLarge }), 400);
        await Expect(client.PostAsJsonAsync(Route.Prepare, offer with { Info = offer.Info with { Version = "1.0" } }), 400);
        await Expect(client.PostAsJsonAsync(Route.Prepare, offer with { Info = offer.Info with { Protocol = "http" } }), 400);
        await Expect(client.PostAsync(Route.Prepare, new StringContent("{")), 400);
        await Expect(stranger.PostAsJsonAsync(Route.Prepare, offer), 403);
        Check(!receiver.Busy && !inbox.Created, "unsafe metadata never creates a session or inbox");

        async Task<Ticket> Prepare(Offer request, params string[] selected)
        {
            var response = client.PostAsJsonAsync(Route.Prepare, request);
            await Until(() => receiver.Waiting, "metadata review");
            Check(!response.IsCompleted && receiver.Received == 0, "no file data before consent");
            Check(receiver.Decide(selected), "selection accepted");
            using var result = await response;
            Check(result.IsSuccessStatusCode, "ticket issued");
            return await result.Content.ReadFromJsonAsync<Ticket>() ?? throw new CheckFailed("No ticket");
        }
        var pending = client.PostAsJsonAsync(Route.Prepare, offer);
        await Until(() => receiver.Waiting, "pending decision");
        Check(!receiver.Decide("unknown") && !receiver.Decide("east", "east"), "invalid selection");
        await Expect(other.PostAsJsonAsync(Route.Prepare, offer), 409);
        Check(receiver.Decide(), "reject");
        await Expect(pending, 403);

        var first = await Prepare(offer, "east", "west");
        Check(first.Files.Count == 2 && !first.Files.ContainsKey("series") &&
            first.Files["east"] != first.Files["west"], "only approved ids receive a distinct token");
        string east = Route.UploadTo(first, "east");
        string cancel = $"{Route.Cancel}?sessionId={first.SessionId}";
        Task<HttpResponseMessage> Post(HttpClient transport, string target, byte[] content) =>
            transport.PostAsync(target, new ByteArrayContent(content));
        await Expect(Post(client, Route.Upload, []), 400);
        await Expect(Post(other, east, batch[0].Data), 403);
        await Expect(Post(client, east.Replace(first.Files["east"], first.Files["west"]), batch[0].Data), 403);
        await Expect(Post(client, east.Replace("fileId=east", "fileId=series"), []), 403);
        await Expect(Post(client, east.Replace(first.SessionId, "other"), []), 409);
        await Expect(other.PostAsync(cancel, null), 403);
        await Expect(Post(client, east, batch[0].Data), 200);
        await Expect(Post(client, east, batch[0].Data), 409);
        Check(!inbox.Created && receiver.Received == batch[0].Data.Length, "not yet published");
        await Expect(client.PostAsync(cancel, null), 200);
        await Expect(Post(client, Route.UploadTo(first, "west"), batch[1].Data), 409);
        Check(!receiver.Busy && !inbox.Created, "cancel discards the pending batch");

        foreach (int delta in new[] { -1, 1 })
        {
            var fresh = await Prepare(offer, "east");
            await Expect(Post(client, east, batch[0].Data), 409);
            await Expect(client.PostAsync(cancel, null), 409);
            Check(receiver.Busy, "expired cancellation has no effect on fresh session");
            await Expect(Post(client, Route.UploadTo(fresh, "east"), new byte[sample.Size + delta]), 400);
            Check(!receiver.Busy && !inbox.Created, "length mismatch");
        }
        var empty = sample with { Size = 0, FileName = "空文件.custom" };
        var last = await Prepare(offer with { Files = new() { ["east"] = empty } }, "east");
        await Expect(Post(client, Route.UploadTo(last, "east"), []), 200);
        Check(receiver.Last is { } receipt && new FileInfo(Path.Combine(receipt.Folder, empty.FileName)).Length == 0,
            "empty file");
        return checks;
    }
}
