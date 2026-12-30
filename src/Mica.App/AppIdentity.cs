using System.IO;

namespace Mica.Brightness;

internal static class AppIdentity
{
    internal const string Stable = "YuukiAS.Mica";
    internal const string Rc = "YuukiAS.Mica.RC";
#if MICA_RC
    internal const string Id = Rc;
#else
    internal const string Id = Stable;
#endif
    internal static string Data(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Id, name);
}
