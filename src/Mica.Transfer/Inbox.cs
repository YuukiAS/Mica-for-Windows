using System.Security.Cryptography;

namespace Mica.Transfer;

public sealed class Inbox : IDisposable
{
    readonly string root;
    readonly Dictionary<string, (string Target, bool Replace)> plan = new();
    readonly Dictionary<string, string> staged = new();
    public IReadOnlyList<string> Names => plan.Values.Select(v => Path.GetFileName(v.Target)).ToList();
    public static bool SafeLeaf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 220 || name != name.Trim() || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name != Path.GetFileName(name) ||
            name.Any(c => char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)) return false;
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return false;
        return !(stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
            "0123456789¹²³".Contains(stem[3]));
    }

    internal static long Validate(Offer offer)
    {
        if (offer.Files is not { Count: > 0 and <= 256 }) throw new InvalidDataException();
        long total = 0;
        foreach (var (id, item) in offer.Files)
        {
            if (item == null || item.Id != id || id.Length is 0 or > 80 || !SafeLeaf(item.FileName) ||
                item.Sha256 is not { Length: 64 } || !item.Sha256.All(Uri.IsHexDigit) ||
                item.Size < 0 || item.Size > long.MaxValue - total)
                throw new InvalidDataException();
            total += item.Size;
        }
        return total;
    }

    public static long Available(string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\"))
            throw new InvalidDataException();
        var dir = new DirectoryInfo(folder);
        for (var d = dir; d != null; d = d.Parent)
            if (!d.Exists || d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
        var drive = new DriveInfo(dir.Root.FullName);
        if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) throw new IOException();
        return drive.AvailableFreeSpace;
    }

    public Inbox(Offer offer, Destination destination)
    {
        root = Path.GetFullPath(destination.Directory);
        if (Validate(offer) > Available(root)) throw new IOException("Insufficient space");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in offer.Files.Values)
        {
            string leaf = item.FileName;
            string stem = Path.GetFileNameWithoutExtension(leaf), ext = Path.GetExtension(leaf);
            for (int i = 1; ; i++)
            {
                if (i > 10000) throw new IOException();
                var name = i == 1 ? leaf : stem == "" ? $"{leaf} ({i})" : $"{stem} ({i}){ext}";
                string path = Path.Combine(root, name);
                bool replace = i == 1 && destination.Replace.Contains(leaf) && File.Exists(path);
                if (Directory.Exists(path) || (!replace && File.Exists(path)) || !used.Add(path)) continue;
                if (replace && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                plan.Add(item.Id, (path, replace));
                break;
            }
        }
    }

    internal async Task StageAsync(Item item, Stream body, Action<int> advance, CancellationToken token)
    {
        if (Available(root) < item.Size || staged.ContainsKey(item.Id)) throw new IOException();
        string temp = Path.Combine(root, $".mica-{Guid.NewGuid():N}.part");
        await using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        staged.Add(item.Id, temp);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long remaining = item.Size;
        while (true)
        {
            int n = await body.ReadAsync(buffer, token);
            if (n == 0) break;
            if ((remaining -= n) < 0) throw new InvalidDataException();
            hash.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0,n), token);
            advance(n);
        }
        if (remaining != 0 || !Convert.ToHexString(hash.GetHashAndReset()).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256");
    }

    internal void Publish()
    {
        Available(root);
        foreach (var (id, (path, replace)) in plan)
        {
            if (!staged.ContainsKey(id) || Directory.Exists(path) ||
                File.Exists(path) && (!replace || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)))
                throw new IOException();
        }
        foreach (var (id, (path, replace)) in plan)
        {
            File.Move(staged[id], path, replace);
            staged.Remove(id);
        }
    }

    public void Dispose()
    {
        foreach (var file in staged.Values)
            try { Available(root); File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        staged.Clear();
    }
}
