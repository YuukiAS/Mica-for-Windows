using Mica.Brightness;
using Xunit;

namespace Mica.Displays.Tests;

internal sealed class ColorRig : IGammaOutput, IDisplayBackend
{
    public static ushort[] Linear() => Enumerable.Range(0, 768).Select(i => (ushort)(i % 256 * 257)).ToArray();
    public Display[] Devices =
    [
        new("portable", "18 英寸便携屏", false, 46) { Left = -2560 },
        new("laptop", "ThinkPad E16", true, 68) { Primary = true }
    ];
    public readonly Dictionary<string, GammaReading> Readings = new()
    {
        ["portable"] = new("A", Linear(), 225, 2560, 1600),
        ["laptop"] = new("B", Linear(), 225, 2560, 1600)
    };
    public readonly List<string> Writes = [];
    public string? Refuse, Ignore, LoseAfterWrite;
    public GammaReading? ReadGamma(string id) => Devices.Count(d => d.Id == id) == 1 ? Readings.GetValueOrDefault(id) : null;
    public bool WriteGamma(string id, GammaReading before, ushort[] ramp)
    {
        if (before != ReadGamma(id) || Refuse == id) return false;
        Writes.Add(id);
        if (Ignore != id) Readings[id] = before with { Ramp = ramp };
        if (LoseAfterWrite == id) Devices = Devices.Where(d => d.Id != id).ToArray();
        return true;
    }
    public IReadOnlyList<Display> Read() => Devices;
    public Display Write(string id, int percent) => throw new InvalidOperationException("Unexpected backlight write");
}

public class ColorTests
{
    [Fact]
    public void NeutralRetainsOriginalCalibrationAndChannelsAreIndependent()
    {
        var ramp = ColorRig.Linear();
        ramp[99]++;
        Assert.Equal(ramp, new Tone().Compose(ramp));
        var changed = new Tone(Green: new(-7, -5)).Compose(ramp);
        Assert.Equal(ramp[..256], changed[..256]);
        Assert.NotEqual(ramp[380], changed[380]);
        Assert.Equal(ramp[512..], changed[512..]);
        Assert.NotEqual(changed[380], new Tone(Green: new(-7, 0)).Compose(ramp)[380]);
        Assert.False(new Tone(Gamma: double.NaN).Valid);
    }

    [Fact]
    public void UnavailableBacklightStillAllowsSoftwareDimming()
    {
        var rig = new ColorRig { Devices = [new("portable", "test", false, null, "DDC/CI 不可用")] };
        var session = new ColorSession(rig);
        Assert.True(session.Apply("portable", new(Dim: 85)));
        Assert.InRange(rig.Readings["portable"].Ramp[255], 55000, 56000);
        Assert.True(session.Off("portable"));
        Assert.Equal(ColorRig.Linear(), rig.Readings["portable"].Ramp);
    }

    [Fact]
    public void DeviceMappingSurvivesReorderAndRejectsMissingOrAmbiguousIdentity()
    {
        var rig = new ColorRig();
        var session = new ColorSession(rig);
        var original = rig.Devices;
        rig.Devices = [original[1], original[1]];
        Assert.False(session.Apply("laptop", new(5500)));
        Assert.False(session.Apply("portable", new(5500)));
        rig.Devices = [original[1], original[0]];
        Assert.True(session.Apply("portable", new(5500)));
        Assert.Equal("portable", Assert.Single(rig.Writes));
    }

    [Fact]
    public void ScaleChangeRepairsOnlyResetDeviceWithLockOn()
    {
        var rig = new ColorRig();
        var session = new ColorSession(rig);
        foreach (var d in rig.Devices) Assert.True(session.Apply(d.Id, ColorPreset.Library(d.Internal)));
        var target = rig.Readings["laptop"];
        rig.Readings["laptop"] = target with { Scale = 250, Ramp = ColorRig.Linear(), Connection = "C" };
        rig.Writes.Clear();
        Assert.True(session.Observe().Single(r => r.Id == "laptop").Changed);
        Assert.Empty(rig.Writes);
        session.Locked = true;
        var result = session.Observe().Single(r => r.Restored);
        Assert.Equal(225, result.PreviousScale);
        Assert.Equal(250, result.Current!.Scale);
        Assert.Equal(target.Ramp, rig.Readings["laptop"].Ramp);
        Assert.Equal("laptop", Assert.Single(rig.Writes));
        Assert.All(session.Observe(), check => Assert.False(check.Changed));
    }

    [Fact]
    public void PresetRollbackRestoresPreviousToneThenExitRestoresCalibration()
    {
        var rig = new ColorRig { Ignore = "portable" };
        var session = new ColorSession(rig);
        rig.Readings["laptop"].Ramp[152] += 2;
        var original = rig.Readings["laptop"].Ramp.ToArray();
        Assert.True(session.Apply("laptop", new(6200)));
        var prior = rig.Readings["laptop"].Ramp;
        Assert.False(session.Apply("portable", ColorPreset.Library(false)));
        Assert.True(session.Apply("laptop", ColorPreset.Library(true)));
        Assert.True(session.Revert("laptop"));
        Assert.Equal(prior, rig.Readings["laptop"].Ramp);
        Assert.True(session.RestoreAll());
        Assert.Equal(original, rig.Readings["laptop"].Ramp);
    }

    [Fact]
    public void FailedReadbackKeepsBackupUntilReconnect()
    {
        var rig = new ColorRig { LoseAfterWrite = "portable" };
        var devices = rig.Devices;
        var session = new ColorSession(rig);
        Assert.False(session.Apply("portable", new(6200)));
        Assert.True(session.Waiting("portable"));
        Assert.False(session.RestoreAll());
        rig.LoseAfterWrite = null;
        rig.Devices = devices;
        Assert.True(session.RestoreAll());
        Assert.Equal(ColorRig.Linear(), rig.Readings["portable"].Ramp);
    }

    [Fact]
    public void LibraryKeepsExactPairsAndNamedPresetsReopenByPhysicalId()
    {
        Assert.Equal(new Tone(6200, new(-10, -10), new(-11, -11), default), ColorPreset.Library(false));
        Assert.Equal(new Tone(5800, default, new(-7, -7), new(-18, -18)), ColorPreset.Library(true));
        string file = System.IO.Path.GetTempFileName();
        System.IO.File.Delete(file);
        try
        {
            var store = new PresetStore(file);
            store.Save(new("desk", new() { ["A"] = new(6100) }));
            store.Save(new("room", new() { ["B"] = new(5700) }));
            store.Save(new("desk", new() { ["A"] = new(5900) }));
            var saved = new PresetStore(file).Load();
            Assert.Equal(2, saved.Length);
            Assert.Equal(5900, saved[0].Devices["A"].Kelvin);
            Assert.False(saved[1].Devices.ContainsKey("A"));
            Assert.Throws<System.IO.InvalidDataException>(() => store.Save(new("", new())));
            Assert.Equal(2, store.Load().Length);
        }
        finally { System.IO.File.Delete(file); }
    }
}
