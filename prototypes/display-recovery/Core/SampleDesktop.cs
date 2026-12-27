namespace Mica.Displays;

// All "devices" are in memory. The initial curves deliberately differ from both
// the library targets and neutral values to make loss of the prior state observable.
public sealed class SampleDesktop : IColorOutput
{
    public List<Display> Screens { get; } =
    [
        new(Library.Portable, 101, 2, 32, 225, new(new(-3, 1), new(2, 0), new(-5, -2), 1.04m)),
        new(Library.Laptop, 102, 1, 58, 250, new(new(1, 0), new(-2, -1), new(-8, -4), 0.98m))
    ];

    public string? MismatchNextWriteTo { get; set; }
    public int Writes { get; private set; }

    public IReadOnlyList<Display> Snapshot() => Screens.ToArray();

    public bool TrySetColor(Display expected, Tone color)
    {
        int index = Screens.IndexOf(expected);
        if (index < 0 || !expected.CanAdjust || Screens.Count(x => x.Key == expected.Key) != 1)
            return false;

        if (MismatchNextWriteTo == expected.Key)
        {
            MismatchNextWriteTo = null;
            color = color with { Gamma = color.Gamma + 0.05m };
        }
        Screens[index] = expected with { Color = color };
        Writes++;
        return true;
    }
}
