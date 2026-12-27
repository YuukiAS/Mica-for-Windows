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
        await Expect(Attempt(sample with { Size = long.MaxValue }), 400);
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
        await Expect(Post(other, east.Replace(first.SessionId, "different"), batch[0].Data), 403);
        await Expect(other.PostAsync(cancel.Replace(first.SessionId, "different"), null), 403);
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
            bool notified = false;
            void ObserveFailure() => notified |= !receiver.Busy;
            receiver.Changed += ObserveFailure;
            await Expect(Post(client, Route.UploadTo(fresh, "east"), new byte[sample.Size + delta]), 400);
            receiver.Changed -= ObserveFailure;
            Check(notified, "failed upload notified");
            Check(!receiver.Busy && !inbox.Created, "length mismatch");
        }
        var empty = sample with { Size = 0, FileName = "空文件.custom" };
        var last = await Prepare(offer with { Files = new() { ["east"] = empty } }, "east");
        await Expect(Post(client, Route.UploadTo(last, "east"), []), 200);
        Check(receiver.Last is { } receipt && new FileInfo(Path.Combine(receipt.Folder, empty.FileName)).Length == 0,
            "empty file");
        // Numbering and failed publication happen only in the generated fixture root.
        var dot = batch[0] with { Metadata = sample with { FileName = ".note" } };
        var dotReceipt = inbox.Publish([dot, dot]);
        Check(dotReceipt.Names is [".note", ".note (2)"] && dotReceipt.Names.All(Inbox.SafeLeaf),
            "dot-file collision stays a valid leaf");
        bool failed = false;
        try
        {
            inbox.Publish([dot, dot with { Metadata = sample with { FileName = ".." } }]);
        }
        catch (InvalidDataException) { failed = true; }
        Check(failed && !Directory.EnumerateDirectories(inbox.Root, "stage-*").Any() &&
            File.ReadAllText(Path.Combine(dotReceipt.Folder, ".note")).Contains("东侧"), "failed stage cleaned alone");

        foreach (string version in new[] { "2.0", "2.1", "2.2" })
        {
            var compatible = await Prepare(offer with { Info = offer.Info with { Version = version } }, "west");
            bool cleared = false;
            void Observe() => cleared |= !receiver.Busy;
            receiver.Changed += Observe;
            await Expect(client.PostAsync($"{Route.Cancel}?sessionId={compatible.SessionId}", null), 200);
            receiver.Changed -= Observe;
            Check(cleared, "cancellation reported");
        }

        var idle = new Receiver(new Inbox(), idleMs: 120);
        using var idleLink = FixtureLink.Connect(idle, Samples.Phone);
        var abandoned = idleLink.PostAsJsonAsync(Route.Prepare, offer);
        await Until(() => idle.Waiting, "idle offer");
        idle.Decide("east");
        using var idleResult = await abandoned;
        Check(idleResult.IsSuccessStatusCode && idle.Issued, "unclaimed grant exists");
        await Until(() => !idle.Busy, "idle expiry");
        Check(idle.Last == null && idle.Received == 0, "abandoned ticket expires without publishing");

        var handoff = new Receiver(new Inbox());
        using var withdrawing = new Sender(handoff, Samples.Phone);
        Task? earlyCancel = null;
        handoff.Changed += () =>
        {
            if (handoff.Issued && earlyCancel == null) earlyCancel = withdrawing.CancelAsync();
        };
        var preparing = withdrawing.SendAsync(batch, false);
        await Until(() => handoff.Waiting, "ticket handoff");
        handoff.Decide("east");
        var early = await preparing;
        if (earlyCancel != null) await earlyCancel;
        Check(earlyCancel != null && early.Code == 0 && !handoff.Busy && handoff.Received == 0,
            "cancel before sender learns session id");

        // The receiver has closed the session but the last upload response is
        // still in flight. A late /cancel returns 409 and must still stop locally.
        var late = new Receiver(new Inbox());
        using var racing = new Sender(late, Samples.Desktop);
        Task? lateCancel = null;
        late.Changed += () =>
        {
            if (!late.Busy && late.Last != null && lateCancel == null) lateCancel = racing.CancelAsync();
        };
        var finishing = racing.SendAsync(batch, false);
        await Until(() => late.Waiting, "late cancel");
        late.Decide("east");
        await finishing;
        if (lateCancel != null) await lateCancel;
        Check(lateCancel != null && late.CancelAttempts == 1 && late.CancelCount == 0 &&
            racing.LocalStopRequested && !late.Busy, "409 still requests local stop");

        using var longLine = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(new string('测', 50000)));
        string preview = TransferWindow.Preview(longLine);
        Check(preview.Length == 256 && preview.EndsWith('…') && longLine.Position <= 1024,
            "bounded preview");
        using var binary = new MemoryStream([0, 1, 2, 3, 4]);
        Check(TransferWindow.Preview(binary) == "二进制内容", "binary preview");
        return checks;
    }
}
