namespace Mica.Displays;

public sealed record Adjustment(string Id, int Percent);

// Capture ratios at link time, not after every rounded readback. Dragging back
// from a limit should recover the original ratio, including the dimmer screen.
public sealed class BrightnessGroup
{
    private Dictionary<string, int>? baseline;

    public bool Linked => baseline != null;

    public void Link(IEnumerable<Display> displays)
    {
        var levels = Levels(displays);
        baseline = levels.Count > 1 ? levels : null;
    }

    public void Unlink()
    {
        baseline = null;
    }

    private static Dictionary<string, int> Levels(IEnumerable<Display> displays) =>
        displays.Where(d => d.CanAdjust).ToDictionary(d => d.Id, d => d.Percent!.Value);

    public Adjustment[] Plan(IEnumerable<Display> displays, string id, int percent)
    {
        var levels = Levels(displays);
        if (!levels.ContainsKey(id))
            return [];

        int target = Math.Clamp(percent, 0, 100);
        if (baseline != null && !baseline.Keys.ToHashSet().SetEquals(levels.Keys))
            Unlink();
        if (baseline == null)
            return [new(id, target)];

        int source = baseline[id];

        return baseline.Select(pair =>
        {
            // A ratio to zero is undefined. In that case use the same point delta.
            double scaled = source == 0 ? pair.Value + target : pair.Value * (double)target / source;
            int value = (int)Math.Round(Math.Clamp(scaled, 0, 100), MidpointRounding.AwayFromZero);
            return new Adjustment(pair.Key, value);
        }).ToArray();
    }

    public static Adjustment[] LibraryPreset(IReadOnlyList<Display> displays)
    {
        // No guessing by index on desktops, ambiguous topologies or unsupported outputs.
        if (displays.Count != 2 || displays.Any(d => !d.CanAdjust) || displays.Count(d => d.Internal) != 1)
            return [];
        return displays.Select(d => new Adjustment(d.Id, d.Internal ? 58 : 32)).ToArray();
    }
}
