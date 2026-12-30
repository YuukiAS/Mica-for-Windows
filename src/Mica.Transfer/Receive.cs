using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Mica.Transfer;

public sealed partial class Node
{
    sealed class Session(Hello hello, IPAddress ip)
    {
        public readonly Hello Hello = hello;
        public readonly IPAddress Address = ip;
        public readonly Challenge Challenge = new(Identity.Random(), Identity.Random());
        public readonly CancellationTokenSource Lifetime = new(TimeSpan.FromSeconds(90));
        public readonly Stopwatch Watch = new();
        public bool Busy;
        public bool Verified;
        public bool ChoosingFolder;
        public Offer? Offer;
        public Ticket? Ticket;
        public Inbox? Inbox;
        public long Received;
        public long Total;
        public string[]? Published;
    }

    readonly object gate = new();
    Session? active;

    public void ChoosingFolder()
    {
        lock (gate)
            if (active is { Offer: not null } s) s.ChoosingFolder = true;
    }

    public void Abort()
    {
        lock (gate) active?.Lifetime.Cancel();
    }

    void Release(Session s)
    {
        lock (gate)
        {
            if (s.Busy || active != s) return;
            active = null;
        }
        s.Inbox?.Dispose();
        s.Lifetime.Dispose();
        Finished?.Invoke(s.Published);
    }

    async Task HandleAsync(HttpContext context)
    {
        try { await RouteAsync(context); }
        catch (Exception e) when (!context.Response.HasStarted)
        {
            context.Response.StatusCode = e switch
            {
                InvalidDataException => 422,
                BadHttpRequestException bad => bad.StatusCode,
                JsonException or InvalidOperationException => 400,
                OperationCanceledException => 409,
                _ => 500
            };
        }
    }

    async Task RouteAsync(HttpContext c)
    {
        var req = c.Request;
        var res = c.Response;
        var ip = c.Connection.RemoteIpAddress;
        res.StatusCode = 403;
        if (ip == null || !Allowed(ip) || stop.IsCancellationRequested) return;
        string? path = req.Path.Value;
        if (path == Root + "info" && req.Method == "GET")
        {
            res.StatusCode = 200;
            await res.WriteAsJsonAsync(Self);
            return;
        }
        if (req.Method != "POST") return;
        var cert = c.Connection.ClientCertificate;
        var fingerprint = cert?.GetCertHashString(HashAlgorithmName.SHA256);
        if (path == Root + "register")
        {
            var peer = await req.ReadFromJsonAsync<Device>();
            if (peer is not { Valid: true }) return;
            if (fingerprint == peer.Fingerprint) See(new(peer, ip));
            res.StatusCode = 200;
            await res.WriteAsJsonAsync(Self);
            return;
        }
        if (fingerprint == null || !ReceivingEnabled || fingerprint == Self.Fingerprint) return;
        if (path == Root + "mica/challenge")
        {
            var hello = await req.ReadFromJsonAsync<Hello>();
            if (hello?.Info is not { Valid: true } || hello.Info.Fingerprint != fingerprint ||
                hello.Commitment is not { Length: 64 }) return;
            Session next;
            lock (gate)
            {
                if (active != null) { res.StatusCode = 409; return; }
                active = next = new(hello, ip);
                next.Lifetime.Token.Register(() => Release(next));
            }
            res.StatusCode = 200;
            await res.WriteAsJsonAsync(next.Challenge);
            return;
        }

        Session s;
        lock (gate)
        {
            if (active is not { } current || current.Hello.Info.Fingerprint != fingerprint ||
                !current.Address.Equals(ip)) return;
            s = current;
            if (path == Root + "mica/status")
            {
                if (req.Headers["X-Mica-Session"] == s.Challenge.Id)
                    res.StatusCode = s.ChoosingFolder ? 200 : 204;
                return;
            }
            if (path == Root + "cancel")
            {
                if (req.Query["sessionId"] != s.Challenge.Id) return;
                s.Lifetime.Cancel();
                res.StatusCode = 200;
                return;
            }
            if (s.Busy || s.Lifetime.IsCancellationRequested) { res.StatusCode = 409; return; }
            s.Busy = true;
        }

        bool keep = false;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                c.RequestAborted, stop.Token, s.Lifetime.Token);
            var token = linked.Token;
            if (path == Root + "mica/verify" && !s.Verified)
            {
                var proof = await req.ReadFromJsonAsync<Proof>(token);
                if (proof?.Id != s.Challenge.Id || proof.Secret is not { Length: 64 } ||
                    Identity.Digest(proof.Secret) != s.Hello.Commitment) return;
                var number = Identity.Number(fingerprint, Self.Fingerprint, proof.Secret, s.Challenge.Nonce);
                if (!await Verify(s.Hello.Info, number, token).WaitAsync(token)) return;
                s.Verified = true;
                res.StatusCode = 200;
                keep = true;
                return;
            }

            if (!s.Verified) return;
            if (path == Root + "prepare-upload" && s.Ticket == null)
            {
                if (req.Headers["X-Mica-Session"] != s.Challenge.Id) return;
                var offer = await req.ReadFromJsonAsync<Offer>(token);
                if (offer?.Info != s.Hello.Info) return;
                s.Total = Inbox.Validate(offer);
                s.Offer = offer;
                var destination = await Accept(offer, token).WaitAsync(token);
                if (destination == null) return;
                token.ThrowIfCancellationRequested();
                s.Inbox = new Inbox(offer, destination);
                s.Ticket = new Ticket(s.Challenge.Id, offer.Files.Keys.ToDictionary(k => k, _ => Identity.Random()));
                res.StatusCode = 200;
                await res.WriteAsJsonAsync(s.Ticket, token);
                keep = true;
                return;
            }

            if (path != Root + "upload" || s.Ticket == null || req.Query["sessionId"] != s.Ticket.SessionId ||
                req.Query["fileId"].ToString() is not { Length: > 0 } id ||
                !s.Ticket.Files.TryGetValue(id, out var key) || key != req.Query["token"]) return;
            var file = s.Offer!.Files[id];
            if (req.ContentLength != file.Size) { res.StatusCode = 422; return; }
            c.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = file.Size;
            s.Watch.Start();
            await s.Inbox!.StageAsync(file, req.Body, n =>
            {
                s.Lifetime.CancelAfter(TimeSpan.FromSeconds(90));
                s.Received += n;
                Receiving?.Invoke(new(s.Received, s.Total, s.Watch.Elapsed));
            }, token);
            s.Ticket.Files.Remove(id);
            token.ThrowIfCancellationRequested();
            if (s.Ticket.Files.Count == 0)
            {
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    s.Inbox.Publish();
                    s.Published = s.Inbox.Names.ToArray();
                }
            }
            else keep = true;
            res.StatusCode = 200;
        }
        finally
        {
            lock (gate)
            {
                if (keep && !s.Lifetime.IsCancellationRequested) s.Lifetime.CancelAfter(TimeSpan.FromSeconds(90));
                s.Busy = false;
                if (!keep || s.Lifetime.IsCancellationRequested) Release(s);
            }
        }
    }
}
