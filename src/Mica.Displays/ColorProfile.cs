using System.Text.Json;

namespace Mica.Displays;

public readonly record struct Channel(int Brightness, int Contrast)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => Brightness is >= -30 and <= 30 && Contrast is >= -30 and <= 30;
}

public sealed record Tone(int Kelvin = 6500, Channel Red = default, Channel Green = default,
    Channel Blue = default, double Gamma = 1, int Dim = 100)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => Kelvin is >= 3000 and <= 7500 && Red.Valid && Green.Valid && Blue.Valid &&
        Gamma is >= .7 and <= 1.3 && Dim is >= 60 and <= 100;

    // Compose against the original calibration, never against a previous preview.
    // Kelvin is an approximate white point. Keep 6500 K neutral for all three channels.
    public ushort[] Compose(ushort[] original)
    {
        if (!Valid || original.Length != 768) throw new ArgumentException("Invalid color settings");
        var ramp = new ushort[768];
        double warmth = (6500 - Kelvin) / 3500d;
        Fill(0, Red, 1 + Math.Min(0, warmth) * .35);
        Fill(256, Green, 1 - Math.Abs(warmth) * .14);
        Fill(512, Blue, 1 - Math.Max(0, warmth) * .40);
        return ramp;

        void Fill(int offset, Channel channel, double gain)
        {
            for (int i = 0; i < 256; i++)
            {
                double x = Math.Pow(i / 255d, 1 / Gamma);
                x = (x - .5) * (1 + channel.Contrast / 100d) + .5 + channel.Brightness / 100d;
                double sample = Math.Clamp(x * gain * Dim / 100, 0, 1) * 255;
                int index = (int)sample;
                int a = original[offset + index], b = original[offset + Math.Min(index + 1, 255)];
                ramp[offset + i] = (ushort)Math.Round(a + (sample - index) * (b - a));
            }
        }
    }
}

public sealed record ColorPreset(string Name, Dictionary<string, Tone> Devices)
{
    public const string LibraryName = "图书馆日常";
    // TODO.md hardware references (32% external, 58% internal) are deliberately
    // outside the software preset. Only a user-confirmed save binds the template to IDs.
    public static Tone Library(bool builtIn) => builtIn
        ? new(5800, new(0, 0), new(-7, -7), new(-18, -18))
        : new(6200, new(-10, -10), new(-11, -11), new(0, 0));

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 48 &&
        Devices is { Count: > 0 } && Devices.All(p => !string.IsNullOrWhiteSpace(p.Key) && p.Value is { Valid: true });
}

public sealed class PresetStore(string path)
{
    public static PresetStore Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YuukiAS.Mica", "colors.json"));

    // A missing device is never substituted by another panel of the same type.
    public ColorPreset[] Load()
    {
        if (!File.Exists(path)) return [];
        var entries = JsonSerializer.Deserialize<ColorPreset[]>(File.ReadAllText(path));
        if (entries == null || entries.Any(p => p is not { Valid: true }) ||
            entries.DistinctBy(p => p.Name).Count() != entries.Length)
            throw new InvalidDataException("Invalid preset");
        return entries;
    }

    public void Save(ColorPreset preset)
    {
        if (!preset.Valid) throw new InvalidDataException("Invalid preset");
        var entries = Load().Where(p => p.Name != preset.Name).Prepend(preset).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
            var saved = new PresetStore(temporary).Load();
            if (saved.Length != entries.Length || saved.Where((p, i) => p.Name != entries[i].Name ||
                p.Devices.Count != entries[i].Devices.Count ||
                p.Devices.Any(d => entries[i].Devices.GetValueOrDefault(d.Key) != d.Value)).Any())
                throw new IOException("Preset readback failed");
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}
