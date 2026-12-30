using Microsoft.Win32;

namespace Mica.Brightness;

internal static class StartupEntry
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly StartupRegistration Current = new(AppIdentity.Id, Environment.ProcessPath!);

    internal static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return Current.Owns(key?.GetValue(Current.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        }
    }

    internal static void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(Current.Name, Current.Command, RegistryValueKind.String);
    }

    internal static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
        if (key != null)
            Current.RemoveIfOwned(name => key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
                name => key.DeleteValue(name, throwOnMissingValue: false));
    }
}

internal sealed record StartupRegistration(string Name, string Executable)
{
    internal string Command => $"\"{Executable}\"";

    internal bool Owns(object? value) =>
        string.Equals(value as string, Command, StringComparison.OrdinalIgnoreCase);

    internal void RemoveIfOwned(Func<string, object?> read, Action<string> remove)
    {
        if (Owns(read(Name))) remove(Name);
    }
}
