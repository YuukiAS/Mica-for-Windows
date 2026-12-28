namespace Mica.Brightness;

// Deliberately has no device handles, persistent settings or hardware write path.
public sealed class PanelState
{
    public const int LaptopDefault = 58;
    public const int PortableDefault = 32;

    public int Laptop { get; private set; } = LaptopDefault;
    public int Portable { get; private set; } = PortableDefault;
    public bool Linked { get; set; }

    // Linking is opt-in and starts with the next movement, preserving both current levels.
    public void SetLevel(bool laptop, double value)
    {
        int percent = (int)Math.Round(Math.Clamp(value, 0, 100));
        if (laptop || Linked)
            Laptop = percent;
        if (!laptop || Linked)
            Portable = percent;
    }

    public void Reset()
    {
        Linked = false;
        Laptop = LaptopDefault;
        Portable = PortableDefault;
    }
}
