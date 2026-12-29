using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace Mica.Transfer;

public sealed partial class Node(Identity identity, string alias, bool loopback = false) : IAsyncDisposable
{
    const int Port = 53317;
    const string Root = "/api/localsend/v2/";
    readonly CancellationTokenSource stop = new();
    readonly ConcurrentDictionary<string,(Peer Peer, long Seen)> peers = new();
    readonly List<UdpClient> sockets = [];
    WebApplication? server;
    public Device Self { get; private set; } = new(alias, identity.Fingerprint, Port, Mica: 1);
    public Peer[] Nearby => peers.Values.Where(v => Environment.TickCount64 - v.Seen < 35000)
        .Select(v => v.Peer).OrderBy(p => p.Info.Alias).ToArray();
    internal IPEndPoint? LocalDiscovery { get; private set; }
    public Func<Device,string,CancellationToken,Task<bool>> Verify { get; set; } = (_,_,_) => Task.FromResult(false);
    public Func<Device,string,CancellationToken,Task<bool>>? ConfirmSend { get; set; }
    public Func<Offer,CancellationToken,Task<Destination?>> Accept { get; set; } = (_,_) => Task.FromResult<Destination?>(null);
    public event Action<Meter>? Receiving;
    public event Action<string[]?>? Finished;
    public bool ReceivingEnabled { get; set; } = true;

    static bool Private(IPAddress address)
    {
        var ip = address.GetAddressBytes();
        return ip is [10,_,_,_] or [192,168,_,_] or [172,>=16 and <=31,_,_] or [169,254,_,_];
    }

    static IEnumerable<UnicastIPAddressInformation> Interfaces() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
            && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(u => Private(u.Address));

    internal bool Allowed(IPAddress ip)
    {
        if (loopback) return ip.Equals(IPAddress.Loopback);
        if (!Private(ip)) return false;
        return Interfaces().Any(u =>
        {
            var network = u.Address.GetAddressBytes().Zip(u.IPv4Mask.GetAddressBytes(),
                (a,b) => (byte)(a & b)).ToArray();
            return new System.Net.IPNetwork(new IPAddress(network), u.PrefixLength).Contains(ip);
        });
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        var addresses = loopback ? [IPAddress.Loopback] : Interfaces().Select(u => u.Address).Distinct().ToArray();
        if (addresses.Length == 0) throw new IOException();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxConcurrentConnections = 24;
            k.Limits.MaxRequestBodySize = 262144;
            k.AddServerHeader = false;
            foreach (var ip in addresses)
                k.Listen(ip, loopback ? 0 : Port, listen => listen.UseHttps(options =>
                {
                    options.ServerCertificate = identity.Certificate;
                    options.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                    options.ClientCertificateValidation = (cert, _, _) => cert.NotAfter > DateTime.Now;
                }));
        });
        server = builder.Build();
        server.Run(HandleAsync);
        await server.StartAsync(stop.Token);
        if (loopback)
        {
            var features = server.Services.GetRequiredService<IServer>().Features;
            Self = Self with { Port = new Uri(features.Get<IServerAddressesFeature>()!.Addresses.Single()).Port };
            var local = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            LocalDiscovery = (IPEndPoint)local.Client.LocalEndPoint!;
            sockets.Add(local);
            _ = ListenAsync(local);
            return;
        }
        var group = IPAddress.Parse("224.0.0.167");
        var socket = new UdpClient(AddressFamily.InterNetwork);
        sockets.Add(socket);
        socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
        foreach (var ip in addresses) socket.JoinMulticastGroup(group, ip);
        foreach (var ip in addresses)
        {
            var sender = new UdpClient(new IPEndPoint(ip, 0));
            sockets.Add(sender);
            sender.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
            sender.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
            _ = AnnounceAsync(sender, group);
        }
        _ = ListenAsync(socket);
    }

    internal async Task AnnounceLocalAsync(IPEndPoint target)
    {
        if (!loopback || !Allowed(target.Address)) throw new InvalidOperationException();
        await sockets[0].SendAsync(JsonSerializer.SerializeToUtf8Bytes(Self with { Announce = true },
            JsonSerializerOptions.Web), target, stop.Token);
    }

    async Task AnnounceAsync(UdpClient socket, IPAddress group)
    {
        var target = new IPEndPoint(group, Port);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(12));
        try
        {
            do
            {
                try
                {
                    await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(Self with { Announce = true },
                        JsonSerializerOptions.Web), target, stop.Token);
                }
                catch (SocketException) { }
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
    }

    async Task ListenAsync(UdpClient socket)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var msg = await socket.ReceiveAsync(stop.Token).ConfigureAwait(false);
                if (msg.Buffer.Length > 4096 || !Allowed(msg.RemoteEndPoint.Address)) continue;
                var info = JsonSerializer.Deserialize<Device>(msg.Buffer, JsonSerializerOptions.Web);
                if (info is not { Valid: true } || info.Fingerprint == Self.Fingerprint) continue;
                var peer = new Peer(info, msg.RemoteEndPoint.Address);
                See(peer);
                if (!info.Announce) continue;
                var data = JsonSerializer.SerializeToUtf8Bytes(Self, JsonSerializerOptions.Web);
                if (loopback) await socket.SendAsync(data, msg.RemoteEndPoint, stop.Token);
                else
                    foreach (var outbound in sockets.Skip(1))
                        await outbound.SendAsync(data, new IPEndPoint(IPAddress.Parse("224.0.0.167"),Port), stop.Token);
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) when (e is JsonException or SocketException or NetworkInformationException) { }
        }
    }

    void See(Peer peer)
    {
        if (peer.Info.Fingerprint == Self.Fingerprint || !peer.Info.Valid) return;
        foreach (var pair in peers)
            if (Environment.TickCount64 - pair.Value.Seen >= 35000) peers.TryRemove(pair.Key, out _);
        if (peers.Count >= 256 && !peers.ContainsKey(peer.Info.Fingerprint)) return;
        peers[peer.Info.Fingerprint] = (peer, Environment.TickCount64);
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        foreach (var socket in sockets) socket.Dispose();
        Abort();
        peers.Clear();
        if (server != null)
        {
            await server.StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            await server.DisposeAsync().ConfigureAwait(false);
        }
        stop.Dispose();
    }
}
