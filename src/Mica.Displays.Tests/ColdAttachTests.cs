using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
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
        (device, command, token) =>
        {
            probes++;
            Assert.Equal(target.Id, device.Id);
            return discover(token);
        },
        (id, command) =>
        {
            Assert.Equal(target.Id, id);
            Assert.Equal(Command.Connect, command);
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
    [Fact]
    public void MultipointInstructionsWarnAboutDisconnectionWithoutPredictingOrder()
    {
        using var stream = typeof(ColdAttachTests).Assembly.GetManifestResourceStream("Mica.Readme")!;
        using var reader = new System.IO.StreamReader(stream);
        var instructions = reader.ReadToEnd().Split("## 耳机回连")[1];
        const string warning = "双设备满载时可能断开其他已连接设备。";
        Assert.Contains(warning, instructions.Split("**只尝试一次**")[0]);
        Assert.Contains(warning, Assert.Single(instructions.Split('\n'),
            line => line.Contains("AllowColdAttachWhenOccupancyUnknown")));
        Assert.DoesNotMatch("最早|最先|先连入|不会主动断开手机", instructions);
    }

    [Theory]
    [InlineData(Capacity.Full, false, AttachResult.SlotsFull)]
    [InlineData(Capacity.Full, true, AttachResult.PhoneBusy)]
    [InlineData(Capacity.Unknown, true, AttachResult.PairedOffline)]
    public async Task ExplicitConsentStillRejectsOccupiedTargets(Capacity slots, bool phone, AttachResult expected)
    {
        target = target with { Capacity = slots, PhoneKnown = phone };
        using var policy = Policy();
        await policy.ColdOnceAsync(target.Id);
        Assert.Equal(expected, policy.Result);
        policy.SetAutomatic(target.Id, true);
        await policy.TickAsync();
        Assert.Equal(expected, policy.Result);
        Assert.Equal(expected, await Backend().RequestAsync(target.Id, Command.ColdConnect, default));
        Assert.Equal((0, 0), (probes, requests));
    }

    [Fact]
    public async Task AutomaticColdAttachStopsIfSlotsFillDuringDiscovery()
    {
        target = target with { Capacity = Capacity.Unknown };
        using var policy = Policy();
        policy.SetAutomatic(target.Id, true);
        discover = _ =>
        {
            target = target with { Capacity = Capacity.Full };
            return Task.FromResult(AttachResult.Accepted);
        };
        await policy.TickAsync();
        Assert.Equal(AttachResult.SlotsFull, policy.Result);
        Assert.Equal((1, 0), (probes, requests));
        Assert.Equal(TimeSpan.FromSeconds(10), policy.RetryAfter(target.Id));
    }

    [Fact]
    public async Task UnknownDefaultsToNoAutomaticDiscovery()
    {
        target = target with { Capacity = Capacity.Unknown };
        using var policy = Policy();
        policy.SetAutomatic(target.Id);
        await policy.TickAsync();
        Assert.False(policy.Settings.AllowColdAttachWhenOccupancyUnknown);
        Assert.Equal(AttachResult.PairedOffline, policy.Result);
        Assert.Equal((0, 0), (probes, requests));
    }

    [Fact]
    public async Task AutomaticPermissionRoundTripsOnlyForSelectedDevice()
    {
        using var directory = new TemporaryPreference();
        var preference = new Preference(directory.Path);
        Assert.Equal(default, preference.LoadSettings());
        System.IO.File.WriteAllText(directory.Path, target.Id.ToString("D"));
        Assert.Equal(new HeadsetSettings(target.Id), preference.LoadSettings());
        Assert.True(preference.Save(target.Id, true));
        var saved = new Preference(directory.Path).LoadSettings();
        Assert.Equal(new HeadsetSettings(target.Id, true), saved);
        target = target with { Capacity = Capacity.Unknown };
        using var policy = Policy();
        policy.SetAutomatic(saved.Id, saved.AllowColdAttachWhenOccupancyUnknown);
        ks = () => { target = target with { Linked = true, AudioReady = true }; return true; };
        await policy.TickAsync();
        Assert.Equal(AttachResult.Connected, policy.Result);
        Assert.Equal((1, 1), (probes, requests));
        policy.SetAutomatic(Guid.NewGuid());
        Assert.False(policy.Settings.AllowColdAttachWhenOccupancyUnknown);
        Assert.True(preference.Save(null));
        Assert.Equal(default, preference.LoadSettings());
        System.IO.File.WriteAllText(directory.Path, "{bad");
        Assert.Equal(default, preference.LoadSettings());
    }

    private sealed class TemporaryPreference : IDisposable
    {
        public string Path { get; } = System.IO.Path.GetTempFileName();
        public void Dispose() => System.IO.File.Delete(Path);
    }

    [Fact]
    public async Task ColdOnceDoesNotAuthorizeTheNextRequest()
    {
        target = target with { Capacity = Capacity.Unknown };
        using var policy = Policy();
        ks = () => { target = target with { Linked = true, AudioReady = true }; return true; };
        await policy.ColdOnceAsync(target.Id);
        Assert.Equal(AttachResult.Connected, policy.Result);
        Assert.Equal(default, policy.Settings);
        target = target with { Linked = false, AudioReady = false };
        await policy.OnceAsync(target.Id);
        Assert.Equal(AttachResult.PairedOffline, policy.Result);
        Assert.Equal((1, 1), (probes, requests));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownFailureKeepsBackoffWithoutElevationOrServiceFallback(bool automatic)
    {
        target = target with { Capacity = Capacity.Unknown };
        using var policy = Policy();
        if (automatic) policy.SetAutomatic(target.Id, true);
        discover = _ => throw new UnauthorizedAccessException();
        foreach (int seconds in new[] { 10, 30, 90, 300, 300 })
        {
            if (automatic) await policy.TickAsync();
            else await policy.ColdOnceAsync(target.Id);
            Assert.Equal(AttachResult.AccessDenied, policy.Result);
            Assert.Equal(TimeSpan.FromSeconds(seconds), policy.RetryAfter(target.Id));
            await policy.ColdOnceAsync(target.Id);
            Assert.Equal(AttachResult.Backoff, policy.Result);
            elapsed += TimeSpan.FromSeconds(seconds);
        }
        Assert.Equal((5, 0), (probes, requests));
    }

    [Theory]
    [InlineData(false, AttachResult.SlotsFull)]
    [InlineData(true, AttachResult.PhoneBusy)]
    public async Task PermissionCannotBypassFreshOccupancy(bool phone, AttachResult expected)
    {
        target = target with { Capacity = Capacity.Unknown };
        using var policy = Policy();
        duringLookup = () => target = target with { Capacity = Capacity.Full, PhoneKnown = phone };
        await policy.ColdOnceAsync(target.Id);
        Assert.Equal(expected, policy.Result);
        Assert.Equal((1, 0), (probes, requests));
        Assert.Equal(expected, await Backend().RequestAsync(target.Id, Command.ColdConnect, default));
        Assert.Equal((1, 0), (probes, requests));
    }

    [Fact]
    public void AudioHasNoServiceManagerPnpOrElevationImports()
    {
        // Check the compiled backend, including private P/Invokes. No device
        // or service needs to be opened to run this test.
        using var stream = System.IO.File.OpenRead(typeof(WindowsHeadsets).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var imports = metadata.MethodDefinitions.Select(h => metadata.GetMethodDefinition(h))
            .Where(m => m.Attributes.HasFlag(MethodAttributes.PinvokeImpl)).Select(m => m.GetImport());
        var import = Assert.Single(imports);
        Assert.Equal("ole32.dll", metadata.GetString(metadata.GetModuleReference(import.Module).Name));
        Assert.Equal("PropVariantClear", metadata.GetString(import.Name));
        var types = metadata.TypeReferences.Select(h => metadata.GetTypeReference(h))
            .Select(t => metadata.GetString(t.Namespace) + "." + metadata.GetString(t.Name));
        Assert.DoesNotContain(types, type => type.StartsWith("System.ServiceProcess.", StringComparison.Ordinal)
            || type is "System.Diagnostics.Process" or "System.Diagnostics.ProcessStartInfo"
                or "Microsoft.Win32.Registry" or "System.Management.ManagementObject");
        var calls = metadata.MemberReferences.Select(h => metadata.GetString(metadata.GetMemberReference(h).Name));
        Assert.DoesNotContain(calls, name => name is "PairAsync" or "UnpairAsync" or "SetStateAsync");
    }

    [Fact]
    public async Task ColdPermissionCannotAuthorizeAnUnpairedOrAmbiguousDevice()
    {
        target = target with { Capacity = Capacity.Unknown, Paired = false };
        using var policy = Policy();
        await policy.ColdOnceAsync(target.Id);
        Assert.Equal(AttachResult.TargetMissing, policy.Result);
        target = target with { Paired = true, ClassicId = null };
        await policy.ColdOnceAsync(target.Id);
        Assert.Equal(AttachResult.OccupancyUnknown, policy.Result);
        target = target with { ClassicId = "paired-a", Linked = true };
        await policy.ColdOnceAsync(target.Id);
        Assert.Equal(AttachResult.OccupancyUnknown, policy.Result);
        Assert.Equal((0, 0), (probes, requests));
    }

    [Fact]
    public async Task UnknownStillNeedsVerifiedAudio()
    {
        target = target with { Capacity = Capacity.Unknown };
        using var policy = Policy();
        await policy.ColdOnceAsync(target.Id);
        Assert.Equal(AttachResult.TimedOut, policy.Result);
        Assert.Equal((1, 1), (probes, requests));
    }
}
