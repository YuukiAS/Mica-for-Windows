using Mica.Audio;
using Xunit;

namespace Mica.Displays.Tests;

public class ColdAttachTests
{
    private Headset target = new(Guid.NewGuid(), "test", Capacity.Available, false, Output.Other)
        { ClassicId = "paired-a" };
    private TimeSpan elapsed;
    private int probes, requests;
    private bool on = true, adapter = true;
    private Func<CancellationToken, Task<AttachResult>> discover = _ => Task.FromResult(AttachResult.Accepted);
    private Action? duringLookup;
    private Func<bool> ks = () => true;

    private WindowsHeadsets Backend() => new(
        _ => Task.FromResult(new Snapshot(on, [target]) { AdapterPresent = adapter }),
        (device, token) =>
        {
            probes++;
            Assert.Equal(target.Id, device.Id);
            return discover(token);
        },
        (id, command) =>
        {
            Assert.Equal(target.Id, id);
            duringLookup?.Invoke();
            return () =>
            {
                requests++;
                return ks();
            };
        });

    private Reconnect Policy() => new(Backend(), () => elapsed) { PollInterval = TimeSpan.Zero };

    [Theory]
    [InlineData(false, false, Capacity.Available, false, AttachResult.NoAdapter)]
    [InlineData(true, false, Capacity.Available, false, AttachResult.RadioOff)]
    [InlineData(true, true, Capacity.Unknown, false, AttachResult.PairedOffline)]
    [InlineData(true, true, Capacity.Full, false, AttachResult.SlotsFull)]
    [InlineData(true, true, Capacity.Full, true, AttachResult.PhoneBusy)]
    public async Task RefusesUnsafeRequestsEvenAtNativeBoundary(bool present, bool enabled,
        Capacity slots, bool phone, AttachResult expected)
    {
        adapter = present;
        on = enabled;
        target = target with { Capacity = slots, PhoneKnown = phone };
        using var policy = Policy();
        await policy.OnceAsync(target.Id);
        Assert.Equal(expected, policy.Result);
        Assert.Equal(expected, await Backend().RequestAsync(target.Id, Command.Connect, default));
        Assert.Equal((0, 0), (probes, requests));
    }

    [Fact]
    public async Task ColdDiscoveryThenKsNeedsAudioButDoesNotSwitchOutput()
    {
        using var policy = Policy();
        discover = _ =>
        {
            target = target with { Linked = true };
            return Task.FromResult(AttachResult.Accepted);
        };
        ks = () =>
        {
            Assert.True(target.Linked);
            target = target with { AudioReady = true };
            return true;
        };
        await policy.OnceAsync(target.Id);
        Assert.Equal(AttachResult.Connected, policy.Result);
        Assert.Equal(Output.Other, policy.Last.Find(target.Id)!.Output);
        Assert.Equal((1, 1), (probes, requests));
    }

    [Fact]
    public async Task ExistingLinkUsesKsFirst()
    {
        target = target with { Linked = true };
        using var policy = Policy();
        ks = () => { target = target with { AudioReady = true }; return true; };
        await policy.OnceAsync(target.Id);
        Assert.Equal((0, 1), (probes, requests));
        Assert.Equal(AttachResult.Connected, policy.Result);
    }

    [Fact]
    public async Task RejectedWarmKsRediscoversWithoutDuplicateKs()
    {
        target = target with { Linked = true };
        using var policy = Policy();
        ks = () => false;
        discover = _ =>
        {
            target = target with { AudioReady = true };
            return Task.FromResult(AttachResult.Accepted);
        };
        await policy.OnceAsync(target.Id);
        Assert.Equal((1, 1), (probes, requests));
        Assert.Equal(AttachResult.Connected, policy.Result);
    }

    [Theory]
    [InlineData(AttachResult.AccessDenied)]
    [InlineData(AttachResult.ProfileUnavailable)]
    [InlineData(AttachResult.PairedOffline)]
    [InlineData(AttachResult.TimedOut)]
    public async Task DiscoveryFailureBacksOffWithoutKs(AttachResult failure)
    {
        using var policy = Policy();
        discover = _ => Task.FromResult(failure);
        policy.SetAutomatic(target.Id);
        foreach (int delay in new[] { 10, 30, 90, 300, 300 })
        {
            await policy.TickAsync();
            Assert.Equal(failure, policy.Result);
            Assert.Equal(TimeSpan.FromSeconds(delay), policy.RetryAfter(target.Id));
            elapsed += TimeSpan.FromSeconds(delay - 1);
            await policy.OnceAsync(target.Id);
            Assert.Equal(AttachResult.Backoff, policy.Result);
            elapsed += TimeSpan.FromSeconds(1);
        }
        Assert.Equal((5, 0), (probes, requests));
    }

    [Theory]
    [InlineData(AttachResult.TargetMissing)]
    [InlineData(AttachResult.PhoneBusy)]
    [InlineData(AttachResult.PairedOffline)]
    [InlineData(AttachResult.Connected)]
    public async Task RechecksAfterDiscoveryBeforeKs(AttachResult expected)
    {
        using var policy = Policy();
        discover = _ =>
        {
            target = expected switch
            {
                AttachResult.TargetMissing => target with { ClassicId = "paired-b" },
                AttachResult.PhoneBusy => target with { Capacity = Capacity.Full, PhoneKnown = true },
                AttachResult.Connected => target with { Linked = true, AudioReady = true },
                _ => target with { Capacity = Capacity.Unknown }
            };
            return Task.FromResult(AttachResult.Accepted);
        };
        await policy.OnceAsync(target.Id);
        Assert.Equal(expected, policy.Result);
        Assert.Equal((1, 0), (probes, requests));
    }

    [Fact]
    public async Task AcceptedKsWithNoAudioTimesOut()
    {
        using var policy = Policy();
        await policy.OnceAsync(target.Id);
        Assert.Equal(AttachResult.TimedOut, policy.Result);
        Assert.False(policy.Last.Find(target.Id)!.AudioReady);
        Assert.Equal(TimeSpan.FromSeconds(10), policy.RetryAfter(target.Id));
        Assert.Equal((1, 1), (probes, requests));
    }

    [Fact]
    public async Task LockCancelsDiscoveryAndIgnoresLateAcceptance()
    {
        var pending = new TaskCompletionSource<AttachResult>();
        discover = _ => pending.Task;
        using var policy = Policy();
        var attempt = policy.OnceAsync(target.Id);
        Assert.Equal(1, probes);
        elapsed += TimeSpan.FromSeconds(29);
        await policy.ActivityAsync(Session.Locked);
        pending.SetResult(AttachResult.Accepted);
        await attempt;
        Assert.Equal(AttachResult.Cancelled, policy.Result);
        Assert.False(policy.Busy);
        Assert.Equal(TimeSpan.FromSeconds(30), policy.RetryAfter(target.Id));
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task DeadlineStopsStalledDiscoveryAndClearsStaleReadback()
    {
        using var policy = new Reconnect(Backend(), () => elapsed) { Timeout = TimeSpan.FromMilliseconds(100) };
        discover = async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return AttachResult.Accepted;
        };
        await policy.OnceAsync(target.Id);
        Assert.Equal(AttachResult.TimedOut, policy.Result);
        Assert.False(policy.Busy);
        Assert.Empty(policy.Last.Devices);
        Assert.Equal(TimeSpan.FromSeconds(10), policy.RetryAfter(target.Id));
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task DisabledRadioInvalidatesCachedReadyState()
    {
        target = target with { AudioReady = true, Linked = true };
        on = false;
        using var policy = Policy();
        await policy.OnceAsync(target.Id);
        Assert.Equal(AttachResult.RadioOff, policy.Result);
        Assert.False(policy.Last.Find(target.Id)!.AudioReady);
    }

    [Fact]
    public async Task BackendCancellationDoesNotEscapeToTheDispatcher()
    {
        discover = _ => throw new OperationCanceledException();
        using var policy = Policy();
        await policy.OnceAsync(target.Id);
        Assert.Equal(AttachResult.Cancelled, policy.Result);
        Assert.Equal(TimeSpan.FromSeconds(10), policy.RetryAfter(target.Id));
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task CancelOnceStopsOnlyThePendingManualAttempt()
    {
        var pending = new TaskCompletionSource<AttachResult>();
        discover = _ => pending.Task;
        using var policy = Policy();
        var attempt = policy.OnceAsync(target.Id);
        policy.CancelOnce();
        pending.SetResult(AttachResult.Accepted);
        await attempt;
        Assert.Equal(AttachResult.Cancelled, policy.Result);
        Assert.Equal(0, requests);
        Assert.False(policy.Busy);
    }

    [Theory]
    [InlineData(true, AttachResult.PairedOffline)]
    [InlineData(false, AttachResult.PhoneBusy)]
    public async Task LateSlotLossStopsPreparedCommand(bool linked, AttachResult expected)
    {
        target = target with { Linked = linked };
        duringLookup = () => target = target with
        {
            Linked = false,
            Capacity = linked ? Capacity.Unknown : Capacity.Full,
            PhoneKnown = !linked
        };
        using var policy = Policy();
        await policy.OnceAsync(target.Id);
        Assert.Equal(expected, policy.Result);
        Assert.Equal(0, requests);
        Assert.Equal(linked ? 0 : 1, probes);
    }
}
