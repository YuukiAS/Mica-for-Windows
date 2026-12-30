using Mica.Audio;
using Xunit;

namespace Mica.Displays.Tests;

internal sealed class HeadsetRig : IHeadsetBackend
{
    public readonly Guid Id = Guid.NewGuid();
    public Headset Device;
    public Headset[] Others = [];
    public TimeSpan Time;
    public bool On = true, Accept = true;
    public int Reads;
    public readonly List<(Guid, Command)> Sent = [];
    public Func<CancellationToken, Task>? BeforeRead;
    public readonly Reconnect Controller;

    public HeadsetRig()
    {
        Device = new(Id, "WH-1000XM4", Capacity.Available, false, Output.Speakers);
        Controller = new(this, () => Time);
    }

    public async Task<Snapshot> ReadAsync(CancellationToken token)
    {
        Reads++;
        if (BeforeRead != null) await BeforeRead(token);
        return new(On, [Device, ..Others]);
    }

    public Task<AttachResult> RequestAsync(Guid id, Command command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Sent.Add((id, command));
        if (Accept)
        {
            bool connected = command == Command.Connect;
            Device = Device with { AudioReady = connected, Capacity = connected ? Capacity.Available : Capacity.Unknown,
                Output = connected ? Output.Headset : Output.Speakers };
        }
        return Task.FromResult(Accept ? AttachResult.Accepted : AttachResult.Rejected);
    }
}

public class HeadsetTests
{
    private readonly HeadsetRig rig = new();
    private Reconnect Policy => rig.Controller;

    [Theory]
    [InlineData(Capacity.Full)]
    [InlineData(Capacity.Unknown)]
    public async Task RefuseUnsafeSlotsEvenWhenClicked(Capacity slots)
    {
        rig.Device = rig.Device with { Capacity = slots };
        await Policy.OnceAsync(rig.Id);
        Policy.SetAutomatic(rig.Id);
        await Policy.TickAsync();
        Assert.Empty(rig.Sent);
    }

    [Fact]
    public async Task NoFallbackToNamesOrUnpairedDevices()
    {
        var wrong = rig.Device with { Id = Guid.NewGuid() };
        rig.Others = [wrong];
        Policy.SetAutomatic(rig.Id);
        rig.Device = rig.Device with { Paired = false };
        await Policy.TickAsync();
        rig.Time += TimeSpan.FromMinutes(1);
        rig.Device = wrong;
        await Policy.TickAsync();
        await Policy.OnceAsync(wrong.Id); // duplicate identities
        Assert.Empty(rig.Sent);
    }

    [Theory]
    [InlineData(Session.Locked)]
    [InlineData(Session.Idle)]
    [InlineData(Session.Asleep)]
    public async Task ActiveSessionTriggersExactlyOnce(Session paused)
    {
        Policy.SetAutomatic(rig.Id);
        await Policy.ActivityAsync(paused);
        await Policy.TickAsync();
        Assert.Equal(0, rig.Reads);
        await Policy.ActivityAsync(Session.Active);
        await Policy.ActivityAsync(Session.Active);
        Assert.Equal((rig.Id, Command.Connect), Assert.Single(rig.Sent));
    }

    [Fact]
    public async Task PauseSurvivesToggleAndWakeAndExpires()
    {
        Policy.SetAutomatic(rig.Id);
        await Policy.TickAsync();
        await Policy.DisconnectAsync(rig.Id);
        Assert.True(Policy.Manual(rig.Id));
        Policy.SetAutomatic(null);
        Policy.SetAutomatic(rig.Id);
        rig.Device = rig.Device with { Capacity = Capacity.Available };
        rig.Time += TimeSpan.FromSeconds(899);
        await Policy.ActivityAsync(Session.Active);
        await Policy.OnceAsync(rig.Id);
        Assert.Equal(2, rig.Sent.Count);
        rig.Time += TimeSpan.FromSeconds(1);
        await Policy.TickAsync();
        Assert.Equal(3, rig.Sent.Count);
        Assert.True(Policy.Last.Find(rig.Id)!.AudioReady);
    }

    [Fact]
    public async Task WindowsLinkLossAlsoPauses()
    {
        Policy.SetAutomatic(rig.Id);
        await Policy.TickAsync();
        rig.Device = rig.Device with { AudioReady = false };
        await Policy.TickAsync();
        Assert.True(Policy.Paused(rig.Id));
        Assert.False(Policy.Manual(rig.Id));
        Assert.Single(rig.Sent);
        await Policy.ResumeAsync(rig.Id);
        Assert.Equal(2, rig.Sent.Count);
    }

    [Fact]
    public async Task OutOfRangeBackoffCapsAndStops()
    {
        rig.Accept = false;
        Policy.SetAutomatic(rig.Id);
        await Policy.TickAsync();
        foreach (int delay in new[] { 10, 30, 90, 300, 300 })
        {
            int before = rig.Reads;
            rig.Time += TimeSpan.FromSeconds(delay - 1);
            await Policy.TickAsync();
            Assert.Equal(before, rig.Reads);
            rig.Time += TimeSpan.FromSeconds(1);
            await Policy.TickAsync();
            Assert.Equal(before + 1, rig.Reads);
        }
        Policy.SetAutomatic(null);
        rig.Time += TimeSpan.FromHours(1);
        await Policy.ActivityAsync(Session.Active);
        Assert.Equal(6, rig.Reads);
    }

    [Fact]
    public async Task DisableCancelsInflightDiscovery()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.BeforeRead = _ => waiting.Task;
        Policy.SetAutomatic(rig.Id);
        var active = Policy.TickAsync();
        await Policy.TickAsync();
        Policy.SetAutomatic(null);
        waiting.SetResult();
        await active;
        Assert.Empty(rig.Sent);
        Assert.False(Policy.Busy);
        Assert.Equal(1, rig.Reads);
    }

    [Fact]
    public async Task OnceDoesNotArmTimerOrAutoRetry()
    {
        rig.Accept = false;
        await Policy.OnceAsync(rig.Id);
        rig.Time += TimeSpan.FromHours(1);
        await Policy.ActivityAsync(Session.Active);
        Assert.Null(Policy.Automatic);
        Assert.Single(rig.Sent);
        Assert.Equal(1, rig.Reads);
    }

    [Fact]
    public async Task NoCommandWhenBluetoothIsOffOrIdentityIsRemoved()
    {
        rig.On = false;
        await Policy.OnceAsync(rig.Id);
        rig.On = true;
        rig.Device = rig.Device with { Id = Guid.NewGuid() };
        await Policy.OnceAsync(rig.Id);
        Assert.Empty(rig.Sent);
    }

    [Fact]
    public async Task NoStaleCommandAcrossLockAndTargetChange()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.BeforeRead = _ => waiting.Task;
        Policy.SetAutomatic(rig.Id);
        var scan = Policy.TickAsync();
        await Policy.ActivityAsync(Session.Locked);
        Policy.SetAutomatic(Guid.NewGuid());
        waiting.SetResult();
        await scan;
        await Policy.ActivityAsync(Session.Active);
        Assert.Empty(rig.Sent);
    }

    [Fact]
    public async Task FailedReadCannotReusePreviouslyReadyDevice()
    {
        await Policy.OnceAsync(rig.Id);
        rig.BeforeRead = _ => throw new UnauthorizedAccessException();
        await Policy.DisconnectAsync(rig.Id);
        Assert.True(Policy.ReadFailed);
        Assert.Empty(Policy.Last.Devices);
        Assert.Single(rig.Sent);
    }

    [Fact]
    public async Task FailedDisconnectNeverClaimsManualPause()
    {
        await Policy.OnceAsync(rig.Id);
        rig.Accept = false;
        await Policy.DisconnectAsync(rig.Id);
        Assert.False(Policy.Paused(rig.Id));
        Assert.True(Policy.Last.Find(rig.Id)!.AudioReady);
    }

    [Fact]
    public async Task AcceptedRequestNeedsReadback()
    {
        Policy.SetAutomatic(rig.Id);
        rig.BeforeRead = token =>
        {
            if (rig.Reads == 2)
            {
                rig.Device = rig.Device with { AudioReady = false };
                Policy.SetAutomatic(null);
            }
            return Task.CompletedTask;
        };
        await Policy.TickAsync();
        Assert.Single(rig.Sent);
        Assert.False(Policy.Last.Find(rig.Id)!.AudioReady);
    }
}
