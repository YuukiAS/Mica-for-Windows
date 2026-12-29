namespace Mica.Displays;

public sealed record Display(string Id, string Name, bool Internal, int? Percent, string? Error = null)
{
    public int Left { get; init; }
    public bool Primary { get; init; }
    public bool CanAdjust => Percent is >= 0 and <= 100 && Error is null;
}

public interface IDisplayBackend
{
    IReadOnlyList<Display> Read();

    // Resolve the physical device again on every write. Only return measured percentages.
    Display Write(string id, int percent);
}

public static class Brightness
{
    public static int ToPercent(uint current, uint maximum)
    {
        ArgumentOutOfRangeException.ThrowIfZero(maximum);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(current, maximum);
        return (int)Math.Round(100d * current / maximum, MidpointRounding.AwayFromZero);
    }

    public static uint ToRaw(int percent, uint maximum)
    {
        ArgumentOutOfRangeException.ThrowIfZero(maximum);
        return (uint)Math.Round(Math.Clamp(percent, 0, 100) * (double)maximum / 100, MidpointRounding.AwayFromZero);
    }

    public static byte NearestLevel(int percent, byte[] levels)
    {
        var target = Math.Clamp(percent, 0, 100);
        return levels.Where(level => level <= 100).DefaultIfEmpty((byte)target)
            .MinBy(level => Math.Abs(level - target));
    }
}
