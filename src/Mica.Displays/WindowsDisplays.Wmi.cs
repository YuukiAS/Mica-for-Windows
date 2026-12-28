using System.Management;
using System.Runtime.InteropServices;

namespace Mica.Displays;

public sealed partial class WindowsDisplays
{
    private record Edid(string Maker, string Model, string Serial);
    private record Backlight(string Instance, byte Current, byte[] Levels);

    private static bool WmiFailure(Exception error) =>
        error is ManagementException or COMException or UnauthorizedAccessException;

    // WMI adds a provider suffix (e.g. _0) to the PnP device instance.
    private static string DevicePath(string instance)
    {
        int suffix = instance.LastIndexOf('_');
        if (suffix > instance.LastIndexOf('\\') && uint.TryParse(instance.AsSpan(suffix + 1), out _))
            instance = instance[..suffix];
        return instance.ToUpperInvariant();
    }

    // The brightness classes can be absent on desktops. Keep the DDC path usable.
    private static ILookup<string, T> ActiveRows<T>(string className, Func<ManagementObject, T> project)
    {
        List<(string Path, T Value)> rows = [];
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", $"SELECT * FROM {className} WHERE Active = TRUE");
            using var results = search.Get();
            foreach (ManagementObject row in results)
            {
                using (row)
                {
                    if (row["InstanceName"] is string instance)
                        rows.Add((DevicePath(instance), project(row)));
                }
            }
        }
        catch (Exception error) when (WmiFailure(error))
        {
            rows.Clear();
        }
        return rows.ToLookup(r => r.Path, r => r.Value);
    }

    private static string Text(object? data) => data is ushort[] words
        ? new string(words.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim()
        : "";

    private static ILookup<string, Backlight> Backlights() =>
        ActiveRows("WmiMonitorBrightness", row => new Backlight((string)row["InstanceName"],
            (byte)row["CurrentBrightness"], row["Level"] as byte[] ?? []));

    private static Display AccessWmi(Display display, Output output, Backlight? light, int? percent)
    {
        if (light is null || light.Current > 100)
            return display with { Error = "WMI 亮度不可读" };
        if (percent is null)
            return display with { Percent = light.Current };

        var methods = ActiveRows("WmiMonitorBrightnessMethods",
            row => (Instance: (string)row["InstanceName"], Path: row.Path.Path));
        if (methods[output.Path].ToArray() is not [var method] ||
            !string.Equals(method.Instance, light.Instance, StringComparison.OrdinalIgnoreCase))
            return display with { Percent = light.Current, Error = "WMI 无对应写入设备" };

        bool success;
        try
        {
            using var target = new ManagementObject(method.Path);
            using var args = target.GetMethodParameters("WmiSetBrightness");
            args["Timeout"] = 0u;
            args["Brightness"] = light.Levels.Length == 0 ? (byte)percent.Value
                : Brightness.NearestLevel(percent.Value, light.Levels);
            using var result = target.InvokeMethod("WmiSetBrightness", args, null);
            success = result?["ReturnValue"] is uint status && status == 0;
        }
        catch (Exception error) when (WmiFailure(error))
        {
            success = false;
        }

        if (Backlights()[output.Path].ToArray() is not [var actual] || actual.Current > 100 ||
            !string.Equals(actual.Instance, light.Instance, StringComparison.OrdinalIgnoreCase))
            return display with { Error = "WMI 回读失败" };
        return display with { Percent = actual.Current, Error = success ? null : "WMI 写入失败" };
    }
}
