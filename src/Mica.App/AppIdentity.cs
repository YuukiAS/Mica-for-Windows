using System.IO;

namespace Mica.Brightness;

internal static class AppIdentity
{
#if MICA_RC
    internal const string Id = "YuukiAS.Mica.RC";
#else
    internal const string Id = "YuukiAS.Mica";
#endif
    internal static string Data(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Id, name);
}
