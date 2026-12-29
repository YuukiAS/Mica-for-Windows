using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace Mica.Transfer;

public sealed partial class Node
{
    internal HttpClient Connect(Peer peer)
    {
        if (!Allowed(peer.Address) || !peer.Info.Valid || peer.Info.Fingerprint == Self.Fingerprint)
            throw new InvalidOperationException();
        var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false };
        handler.ClientCertificates.Add(identity.Certificate);
        handler.ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
            cert != null && cert.NotAfter > DateTime.Now &&
            cert.GetCertHashString(HashAlgorithmName.SHA256).Equals(peer.Info.Fingerprint, StringComparison.OrdinalIgnoreCase);
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://{peer.Address}:{peer.Info.Port}{Root}"),
            Timeout = TimeSpan.FromMinutes(30), MaxResponseContentBufferSize = 262144
        };
    }

    public async Task<Device> CheckAsync(Peer peer, CancellationToken token)
    {
        using var client = Connect(peer);
        using var response = await client.PostAsJsonAsync("register", Self, token);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<Device>(token);
        if (result is not { Valid: true } || result.Fingerprint != peer.Info.Fingerprint)
            throw new InvalidDataException();
        See(new(result, peer.Address));
        return result;
    }

    public event Action? CheckingDestination;

    async Task<HttpResponseMessage> PrepareAsync(HttpClient client, Offer offer, CancellationToken token)
    {
        var response = client.PostAsJsonAsync("prepare-upload", offer, token);
        if (CheckingDestination != null)
        {
            while (await Task.WhenAny(response, Task.Delay(750, token)) != response && !token.IsCancellationRequested)
            {
                try
                {
                    using var status = await client.PostAsync("mica/status",null,token);
                    if (status.StatusCode == HttpStatusCode.OK)
                    {
                        CheckingDestination?.Invoke();
                        break;
                    }
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { break; }
            }
        }
        return await response;
    }

    public async Task SendAsync(Peer peer, string[] paths, Action<Meter> progress, CancellationToken cancel)
    {
        using var client = Connect(peer);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancel);
        var token = lifetime.Token;
        lifetime.CancelAfter(TimeSpan.FromSeconds(85));
        var secret = Identity.Random();
        var hello = new Hello(Self, Identity.Digest(secret));
        using var response = await client.PostAsJsonAsync("mica/challenge", hello, token);
        response.EnsureSuccessStatusCode();
        var challenge = await response.Content.ReadFromJsonAsync<Challenge>(token);
        if (challenge is not { Id.Length: 64, Nonce.Length: 64 }) throw new InvalidDataException();
        try
        {
            var number = Identity.Number(Self.Fingerprint, peer.Info.Fingerprint, secret, challenge.Nonce);
            var remote = client.PostAsJsonAsync("mica/verify", new Proof(challenge.Id, secret), token);
            var local = (ConfirmSend ?? Verify)(peer.Info, number, token).WaitAsync(token);
            await Task.WhenAny(remote, local);
            if (local.IsCompleted && !await local)
            {
                lifetime.Cancel();
                try { (await remote).Dispose(); } catch (Exception) when (token.IsCancellationRequested) { }
                throw new OperationCanceledException();
            }
            using var verified = await remote;
            verified.EnsureSuccessStatusCode();
            if (!await local) throw new OperationCanceledException();

            // Neither file names nor hashes leave this endpoint before both confirmations.
            var files = new Dictionary<string,Item>();
            if (paths.Length is 0 or > 256) throw new InvalidDataException();
            foreach (string path in paths)
            {
                await using var file = File.OpenRead(path);
                var digest = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
                string id = Guid.NewGuid().ToString("N");
                files[id] = new(id, Path.GetFileName(path), file.Length, "application/octet-stream", digest);
            }
            var offer = new Offer(Self, files);
            long total = Inbox.Validate(offer);
            client.DefaultRequestHeaders.Add("X-Mica-Session", challenge.Id);
            using var prepared = await PrepareAsync(client, offer, token);
            prepared.EnsureSuccessStatusCode();
            var ticket = await prepared.Content.ReadFromJsonAsync<Ticket>(token);
            if (ticket?.SessionId != challenge.Id || ticket.Files == null ||
                files.Keys.Any(k => !ticket.Files.ContainsKey(k))) throw new InvalidDataException();
            lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
            var watch = Stopwatch.StartNew();
            long sent = 0;
            foreach (var (item,path) in files.Values.Zip(paths))
            {
                using var content = new Payload(path, item.Size, n =>
                {
                    sent += n;
                    progress(new(sent, total, watch.Elapsed));
                });
                string uri = $"upload?sessionId={Uri.EscapeDataString(ticket.SessionId)}&fileId={item.Id}" +
                    $"&token={Uri.EscapeDataString(ticket.Files[item.Id])}";
                using var uploaded = await client.PostAsync(uri, content, token);
                uploaded.EnsureSuccessStatusCode();
            }
        }
        catch
        {
            lifetime.Cancel();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                using var cancelled = await client.PostAsync(
                    $"cancel?sessionId={Uri.EscapeDataString(challenge.Id)}", null, timeout.Token);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
            throw;
        }
    }

    sealed class Payload(string path, long length, Action<int> report) : HttpContent
    {
        protected override bool TryComputeLength(out long size) { size = length; return true; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, default);
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
        {
            await using var file = File.OpenRead(path);
            if (file.Length != length) throw new IOException();
            var buffer = new byte[65536];
            while (await file.ReadAsync(buffer, token) is int n && n > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0,n), token);
                report(n);
            }
        }
    }
}
