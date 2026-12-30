using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Security.Cryptography.DataProtection;

namespace Mica.Transfer;

public record Device(string Alias, string Fingerprint, int Port, string Version = "2.2",
    string Protocol = "https", string DeviceType = "desktop", bool Announce = false, int Mica = 0)
{
    public string Code => Fingerprint[..4];
    internal bool Valid => Version is "2.0" or "2.1" or "2.2" && Protocol == "https"
        && Port is > 0 and <= 65535 && Fingerprint is { Length: 64 } && Fingerprint.All(Uri.IsHexDigit)
        && Alias is { Length: > 0 and <= 64 } && !Alias.Any(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
}
public record Peer(Device Info, IPAddress Address);
public record Item(string Id, string FileName, long Size, string FileType, string Sha256);
public record Offer(Device Info, Dictionary<string, Item> Files);
public record Destination(string Directory, IReadOnlySet<string> Replace);
public record Meter(long Bytes, long Total, TimeSpan Elapsed);
internal record Ticket(string SessionId, Dictionary<string, string> Files);
internal record Hello(Device Info, string Commitment);
internal record Challenge(string Id, string Nonce);
internal record Proof(string Id, string Secret);

// Stable local identity, no certificate store or machine-wide settings.
public sealed class Identity : IDisposable
{
    internal X509Certificate2 Certificate { get; }
    public string Fingerprint { get; }
    readonly string? directory;
    readonly Dictionary<string, string> trusted;
    public IReadOnlyDictionary<string, string> Trusted => trusted;

    Identity(X509Certificate2 cert, string? folder)
    {
        Certificate = cert;
        Fingerprint = cert.GetCertHashString(HashAlgorithmName.SHA256);
        directory = folder;
        trusted = folder != null && File.Exists(TrustFile)
            ? JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(TrustFile)) ?? new()
            : new();
    }

    string TrustFile => Path.Combine(directory!, "trusted.json");
    public void Remember(Device device) => Change(device.Fingerprint, device.Alias);
    public void Forget(string fingerprint) => Change(fingerprint, null);

    void Change(string fingerprint, string? alias)
    {
        var next = new Dictionary<string,string>(trusted);
        if (alias == null) next.Remove(fingerprint);
        else next[fingerprint] = alias;
        if (directory != null)
        {
            var temp = Path.Combine(directory, Path.GetRandomFileName());
            File.WriteAllText(temp, JsonSerializer.Serialize(next));
            File.Move(temp, TrustFile, true);
        }
        trusted.Clear();
        foreach (var entry in next) trusted.Add(entry.Key, entry.Value);
    }

    static byte[] Generate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Mica", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        return cert.Export(X509ContentType.Pfx);
    }

    public static Identity Temporary() => new(X509CertificateLoader.LoadPkcs12(Generate(), null), null);

    public static async Task<Identity> OpenAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "identity.dat");
        if (!File.Exists(path))
        {
            var bytes = Generate();
            var encrypted = await new DataProtectionProvider("LOCAL=user").ProtectAsync(bytes.AsBuffer());
            CryptographicOperations.ZeroMemory(bytes);
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await output.WriteAsync(encrypted.ToArray());
        }
        var raw = await new DataProtectionProvider().UnprotectAsync(File.ReadAllBytes(path).AsBuffer());
        var data = raw.ToArray();
        try { return new(X509CertificateLoader.LoadPkcs12(data, null, X509KeyStorageFlags.DefaultKeySet), directory); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static string Random() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    internal static string Digest(string data) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
    internal static string Number(string sender, string receiver, string secret, string nonce)
    {
        var hash = Digest($"Mica/1:{sender}:{receiver}:{secret}:{nonce}");
        return (Convert.ToUInt32(hash[..8], 16) % 1000000).ToString("000000").Insert(3, " ");
    }

    public void Dispose() => Certificate.Dispose();
}
