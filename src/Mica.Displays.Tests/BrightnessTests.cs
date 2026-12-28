using Xunit;

namespace Mica.Displays.Tests;

public class BrightnessTests
{
    private const string A = @"DISPLAY\DEL1234\5&ABC&0&UID1";
    private const string B = @"DISPLAY\DEL1234\5&ABC&0&UID2";

    [Fact]
    public void InterfaceToPnpKeepsInstance()
    {
        Assert.Equal(A, WindowsDisplays.InstancePath(@"\\?\DISPLAY#DEL1234#5&abc&0&UID1#{guid}"));
        Assert.Null(WindowsDisplays.InstancePath(@"\\.\DISPLAY1"));
    }

    [Fact]
    public void SameModelSurvivesPrimarySwapAndReconnectOnAnotherPort()
    {
        string[] ids = WindowsDisplays.MatchIds([(A, "12345"), (B, "54321")]);
        Assert.NotEqual(ids[0], ids[1]);
        Assert.Equal(ids.Reverse(), WindowsDisplays.MatchIds([(B, "54321"), (A, "12345")]));
        Assert.Equal(ids[0], WindowsDisplays.MatchIds([(B, "12345")]).Single());
        Assert.NotEqual(ids[0], WindowsDisplays.MatchIds([(A, "98765")]).Single());
    }

    [Theory]
    [InlineData("00000000")]
    [InlineData("repeated")]
    [InlineData(null)]
    public void NoUniqueSerialUsesFullInstancePath(string? serial)
    {
        Assert.Equal(new[] { A, B }, WindowsDisplays.MatchIds([(A, serial), (B, serial)]));
        Assert.Equal(new[] { B, A }, WindowsDisplays.MatchIds([(B, serial), (A, serial)]));
    }

    [Theory]
    [InlineData(0, 255, 0)]
    [InlineData(50, 255, 128)]
    [InlineData(37, 1000, 370)]
    [InlineData(100, 255, 255)]
    [InlineData(70, 10, 7)]
    public void ScalesNativeUnits(int percent, int max, int raw)
    {
        Assert.Equal((uint)raw, Brightness.ToRaw(percent, (uint)max));
        Assert.Equal(percent, Brightness.ToPercent((uint)raw, (uint)max));
    }

    [Fact]
    public void HandlesMalformedDdcAndDiscreteWmiLevels()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Brightness.ToPercent(10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Brightness.ToPercent(120, 100));
        Assert.Equal(0u, Brightness.ToRaw(-1, 255));
        Assert.Equal(255u, Brightness.ToRaw(102, 255));
        Assert.Equal(60, Brightness.NearestLevel(54, [0, 40, 60, 100]));
        Assert.Equal(54, Brightness.NearestLevel(54, []));
    }

    private static readonly Display Laptop = new(A, "Test", true, 60);
    private static readonly Display External = new(B, "Test", false, 30);
    private static readonly Display Unavailable = new("C", "Other", false, null, "DDC/CI");

    [Fact]
    public void LinkingScalesFromInitialRatioWithoutDriftAndSkipsDisabledRows()
    {
        Display[] devices = [Laptop, External, Unavailable];
        var group = new BrightnessGroup();
        Assert.Equal(new Adjustment(A, 20), Assert.Single(group.Plan(devices, A, 20)));
        group.Link(devices);
        Assert.Empty(group.Plan(devices, "C", 31));
        Assert.Equal(new Adjustment[] { new(A, 100), new(B, 80) }, group.Plan(devices, B, 80));
        Assert.Equal(new Adjustment[] { new(A, 40), new(B, 20) },
            group.Plan([Laptop with { Percent = 100 }, External with { Percent = 80 }], B, 20));
        group.Unlink();
        Assert.Equal(new Adjustment(B, 40), Assert.Single(group.Plan(devices, B, 40)));
    }

    [Fact]
    public void SwitchingSourceMidBatchDoesNotUsePartiallyUpdatedValues()
    {
        var group = new BrightnessGroup();
        group.Link([Laptop, External]);
        group.Plan([Laptop, External], A, 40);
        var result = group.Plan([Laptop with { Percent = 40 }, External], B, 15);
        Assert.Equal(new Adjustment[] { new(A, 30), new(B, 15) }, result);
    }

    [Fact]
    public void StaleTargetsAreNeverSubstitutedByIndexOrName()
    {
        var group = new BrightnessGroup();
        group.Link([Laptop, External]);
        Display[] after = [External, Laptop with { Id = "replacement" }];
        Assert.Empty(group.Plan(after, A, 72));
        Assert.Equal(new Adjustment(B, 40), Assert.Single(group.Plan(after, B, 40)));
        Assert.False(group.Linked);
    }

    [Fact]
    public void ZeroSourceUsesPointDeltaAndPresetRequiresBothRoles()
    {
        Display[] pair = [External with { Percent = 0 }, Laptop];
        var group = new BrightnessGroup();
        group.Link(pair);
        Assert.Equal(new Adjustment[] { new(B, 10), new(A, 70) }, group.Plan(pair, B, 10));
        Assert.Equal(new Adjustment[] { new(B, 32), new(A, 58) }, BrightnessGroup.LibraryPreset(pair));
        Assert.Empty(BrightnessGroup.LibraryPreset([Laptop, Unavailable]));
        Assert.Empty(BrightnessGroup.LibraryPreset([External, External with { Id = "D" }]));
    }
}
