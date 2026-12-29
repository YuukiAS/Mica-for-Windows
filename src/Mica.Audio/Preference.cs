namespace Mica.Audio;

// Only an explicit opt-in writes an identity. A one-off never calls Save.
public sealed class Preference(string path)
{
    public Guid? Load()
    {
        try
        {
            return Guid.TryParseExact(File.ReadAllText(path), "D", out var id) && id != Guid.Empty ? id : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public bool Save(Guid? id)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".new";
            File.WriteAllText(temp, id?.ToString("D") ?? "");
            File.Move(temp, path, true);
            return Load() == id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
