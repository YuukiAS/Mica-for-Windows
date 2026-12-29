using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Mica.Transfer;
using Xunit;

namespace Mica.Displays.Tests;

public class TransferTests
{
    [Theory]
    [InlineData("../outside")]
    [InlineData(@"..\outside")]
    [InlineData("hidden:stream")]
    [InlineData("PRN.txt")]
    [InlineData("COM¹.dat")]
    [InlineData(@"D:\other")]
    [InlineData("file.")]
    [InlineData(" bad")]
    [InlineData("abc\u202Epdf")]
    public void RefuseUnsafeNames(string name) => Assert.False(Inbox.SafeLeaf(name));

    [Fact]
    public async Task IntegrityAndFreeSpaceBeforePublication()
    {
        using var fixture = new Samples();
        var item = new Item("a", "file.txt", 2, "text/plain", new string('0',64));
        var offer = new Offer(new("A",new string('A',64),1234), new() { ["a"] = item });
        using var inbox = new Inbox(offer, new(fixture.Folder,new HashSet<string>()));
        await Assert.ThrowsAsync<InvalidDataException>(() => inbox.StageAsync(item, new MemoryStream([1,2]), _=>{}, default));
        Assert.False(File.Exists(Path.Combine(fixture.Folder,item.FileName)));
        offer.Files["a"] = item with { Size = long.MaxValue };
        Assert.Throws<IOException>(() => new Inbox(offer, new(fixture.Folder,new HashSet<string>())));
    }

    [Fact]
    public async Task IdentityAndRevocationSurviveRestart()
    {
        using var fixture = new Samples();
        string id;
        var peer = new Device("Device",new string('A',64),1234);
        using (var user = await Identity.OpenAsync(fixture.Folder))
        {
            id = user.Fingerprint;
            user.Remember(peer);
        }
        using (var user = await Identity.OpenAsync(fixture.Folder))
        {
            Assert.Equal(id, user.Fingerprint);
            Assert.Equal(peer.Alias, user.Trusted[peer.Fingerprint]);
            user.Forget(peer.Fingerprint);
        }
        using var reopened = await Identity.OpenAsync(fixture.Folder);
        Assert.Empty(reopened.Trusted);
    }

    [Fact]
    public async Task ChangedSourceIsRejectedOverTlsAndReverseSendWorks()
    {
        using var fixture = new Samples();
        using var a = Identity.Temporary();
        using var b = Identity.Temporary();
        await using var left = new Node(a, "SameName", true);
        await using var right = new Node(b, "SameName", true);
        await left.StartAsync();
        await right.StartAsync();
        left.Verify = right.Verify = (_,_,_) => Task.FromResult(true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        string folder = Directory.CreateDirectory(Path.Combine(fixture.Folder,"inbox")).FullName;
        string path = Path.Combine(fixture.Folder, "original.bin");
        string target = Path.Combine(folder,"original.bin");
        File.WriteAllBytes(path,[1,2,3]);
        File.WriteAllText(target, "old");
        right.Accept = (_,_) =>
        {
            // Change after the manifest, preserving length. The old file must survive.
            File.WriteAllBytes(path,[3,2,1]);
            return Task.FromResult<Destination?>(new(folder,new HashSet<string> { "original.bin" }));
        };
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => left.SendAsync(
            new(right.Self,IPAddress.Loopback), [path], _=>{},timeout.Token));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,error.StatusCode);
        Assert.Equal("old",File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(folder,"*.part"));
        left.Accept = (_,_) => Task.FromResult<Destination?>(new(folder,new HashSet<string>()));
        await right.SendAsync(new(left.Self,IPAddress.Loopback), [path], _=>{},timeout.Token);
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(path)),
            SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,"original (2).bin"))));
    }

    [Fact]
    public async Task TwoTlsEndpoints()
    {
        using var fixture = new Samples();
        using var a = Identity.Temporary();
        using var b = Identity.Temporary();
        await using var sender = new Node(a, "Alpha", true);
        await using var receiver = new Node(b, "Beta", true);
        await sender.StartAsync();
        await receiver.StartAsync();
        Assert.NotEqual(sender.Self.Port, receiver.Self.Port);
        Assert.False(sender.Allowed(IPAddress.Parse("192.168.1.2")));
        var peer = new Peer(receiver.Self, IPAddress.Loopback);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await sender.CheckAsync(peer, deadline.Token);
        Assert.Equal(sender.Self, Assert.Single(receiver.Nearby).Info);
        await Assert.ThrowsAsync<HttpRequestException>(() => sender.CheckAsync(
            peer with { Info = receiver.Self with { Fingerprint = new string('0',64) } }, deadline.Token));

        var file = Path.Combine(fixture.Folder,"data.bin");
        var target = Directory.CreateDirectory(Path.Combine(fixture.Folder,"inbox")).FullName;
        var saved = Path.Combine(target,"data.bin");
        File.WriteAllBytes(file, RandomNumberGenerator.GetBytes(1024 * 1024));
        File.WriteAllText(saved, "original");
        var replace = new HashSet<string>();
        int offers = 0;
        receiver.Accept = (_,_) => { offers++; return Task.FromResult<Destination?>(new(target, replace)); };
        string? left = null, right = null;
        sender.Verify = (_,code,_) => { left = code; return Task.FromResult(true); };
        receiver.Verify = (_,code,_) => { right = code; return Task.FromResult(false); };
        await Assert.ThrowsAsync<HttpRequestException>(() => sender.SendAsync(peer,[file],_=>{},deadline.Token));
        Assert.Equal(0, offers);
        Assert.NotNull(left);
        Assert.Equal(left, right);
        receiver.Verify = (_,code,_) => { right = code; return Task.FromResult(true); };
        var previous = left;
        await sender.SendAsync(peer,[file],_=>{},deadline.Token);
        Assert.NotEqual(previous, left);
        Assert.Equal(left,right);
        Assert.Equal("original",File.ReadAllText(saved));
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(file)),SHA256.HashData(File.ReadAllBytes(Path.Combine(target,"data (2).bin"))));
        replace.Add("data.bin");
        await sender.SendAsync(peer,[file],_=>{},deadline.Token);
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(file)),SHA256.HashData(File.ReadAllBytes(saved)));
        Assert.Empty(a.Trusted);
        Assert.Empty(b.Trusted);

        var finished = new TaskCompletionSource<string[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.Finished += result => finished.TrySetResult(result);
        using var cancel = new CancellationTokenSource();
        using (var stream = File.Create(file)) stream.SetLength(16 * 1024 * 1024);
        receiver.Receiving += _ => cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.SendAsync(peer,[file],_=>{},cancel.Token));
        Assert.Null(await finished.Task.WaitAsync(deadline.Token));
        Assert.Empty(Directory.GetFiles(target,"*.part"));
        Assert.Equal(1024 * 1024, new FileInfo(saved).Length);
    }
}

internal sealed class Samples : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("mica-synthetic-").FullName;
    public void Dispose() => Directory.Delete(Folder,true);
}
