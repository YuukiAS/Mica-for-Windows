using Microsoft.Win32;

namespace Mica.Brightness;

internal static class StartupEntry
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = AppIdentity.Id;
    private static string Command => $"\"{Environment.ProcessPath}\"";

    internal static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(Name, Command, RegistryValueKind.String);
    }

    internal static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
        if (string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase))
            key!.DeleteValue(Name, throwOnMissingValue: false);
    }
}
