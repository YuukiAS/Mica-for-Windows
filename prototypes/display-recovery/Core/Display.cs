namespace Mica.Displays;

public record Channel(int Brightness, int Contrast);
public record Tone(Channel Red, Channel Green, Channel Blue, decimal Gamma)
{
    public static readonly Tone Neutral = new(new(0, 0), new(0, 0), new(0, 0), 1.00m);
}

// Key follows the physical sample. Connection changes on reattachment, and Number
// is only a label. Backlight and Scale are observations, never color write arguments.
public record Display(string Key, int Connection, int Number, int Backlight, int Scale,
    Tone Color, bool Hdr = false, bool Readable = true, bool Writable = true)
{
    public bool CanAdjust => !Hdr && Readable && Writable;
}

public static class Library
{
    public const string Portable = "fixture/portable";
    public const string Laptop = "fixture/e16";
    public static IReadOnlyDictionary<string, Tone> Targets { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, Tone>(
            new Dictionary<string, Tone>
            {
                [Portable] = new(new(-10, -10), new(-11, -11), new(0, 0), 1.00m),
                [Laptop] = new(new(0, 0), new(-7, -7), new(-18, -18), 1.00m)
            });
}

public interface IColorOutput
{
    IReadOnlyList<Display> Snapshot();

    // False means no write occurred. Reject stale or ambiguous observations.
    bool TrySetColor(Display expected, Tone color);
}
