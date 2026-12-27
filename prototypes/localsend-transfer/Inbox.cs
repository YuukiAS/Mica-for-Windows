using System.IO;
using System.Text;

namespace Mica.Transfer;

// Only the synthetic app can create an inbox. There is no user-selected path.
internal sealed class Inbox
{
    readonly Lazy<DirectoryInfo> storage = new(Create);
    DirectoryInfo RootFolder => storage.Value;
    public bool Created => storage.IsValueCreated;
    const string Group = "观测资料";
    public string Root => RootFolder.FullName;

    static DirectoryInfo Create()
    {
        var root = Directory.CreateTempSubdirectory("Mica-Transfer-");
        // An old synthetic receipt makes collisions visible on the first run.
        var seed = root.CreateSubdirectory(Group);
        using var file = File.Open(Path.Combine(seed.FullName, "观测记录.md"), FileMode.CreateNew);
        file.Write(Encoding.UTF8.GetBytes("# 已有演练记录\n保留本文件。\n"));
        return root;
    }

    public static bool SafeLeaf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 110 || name != name.Trim() || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name != Path.GetFileName(name)) return false;
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return false;
        return !(stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
            "0123456789¹²³".Contains(stem[3]));
    }

    public Receipt Publish(IReadOnlyCollection<Parcel> batch)
    {
        // Receive all payloads in bounded memory. Only then stage this batch in
        // a fresh private folder and expose it with a single same-volume rename.
        var staging = RootFolder.CreateSubdirectory("stage-" + Guid.NewGuid().ToString("N"));
        var names = new List<string>();
        foreach (var parcel in batch)
        {
            string leaf = parcel.Metadata.FileName;
            if (!SafeLeaf(leaf)) throw new InvalidDataException("Unsupported file name.");
            string stem = Path.GetFileNameWithoutExtension(leaf), ext = Path.GetExtension(leaf);
            for (int i = 1; i <= 100; i++)
            {
                string name = i == 1 ? leaf : $"{stem} ({i}){ext}";
                string path = Path.Combine(staging.FullName, name);
                if (File.Exists(path)) continue;
                using var file = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(parcel.Data);
                names.Add(name);
                break;
            }
        }
        if (names.Count != batch.Count) throw new IOException("No available file name.");
        for (int i = 1; i <= 1000; i++)
        {
            string folder = i == 1 ? Group : $"{Group} ({i})";
            string target = Path.Combine(Root, folder);
            if (Directory.Exists(target) || File.Exists(target)) continue;
            try
            {
                Directory.Move(staging.FullName, target);
                return new(target, names.ToArray());
            }
            catch (IOException) when (Directory.Exists(target) || File.Exists(target)) { }
        }
        throw new IOException("No available batch folder.");
    }
}
