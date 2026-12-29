using System.Text.Json;

namespace Mica.Audio;

public readonly record struct HeadsetSettings(Guid? Id, bool AllowColdAttachWhenOccupancyUnknown = false);

// Keep the permission and the selected device in a single atomic record.
// A legacy GUID never grants permission. A one-off never calls Save.
public sealed class Preference(string path)
{
    public HeadsetSettings LoadSettings()
    {
        try
        {
            var text = File.ReadAllText(path);
            if (Guid.TryParseExact(text, "D", out var legacy) && legacy != Guid.Empty)
                return new(legacy);
            var settings = JsonSerializer.Deserialize<HeadsetSettings>(text);
            return settings.Id is Guid id && id != Guid.Empty ? settings : default;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return default;
        }
    }

    public Guid? Load() => LoadSettings().Id;

    public bool Save(Guid? id, bool allowColdAttachWhenOccupancyUnknown = false)
    {
        if (id == Guid.Empty || (id == null && allowColdAttachWhenOccupancyUnknown)) return false;
        var settings = new HeadsetSettings(id, allowColdAttachWhenOccupancyUnknown);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".new";
            File.WriteAllText(temp, id == null ? "" : JsonSerializer.Serialize(settings));
            File.Move(temp, path, true);
            return LoadSettings() == settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
