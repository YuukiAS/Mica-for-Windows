namespace Mica.Displays;

// All data, including the mapping from instance to HMONITOR, lasts for one operation.
// The UI can hold a Display across reconnects. It must never hold a native monitor handle.
public sealed partial class WindowsDisplays : IDisplayBackend
{
    private record Target(Display Info, Output Output, Backlight? Light)
    {
        public Display Access(int? percent)
        {
            if (Info.Error is not null)
                return Info;
            return Info.Internal ? AccessWmi(Info, Output, Light, percent) : AccessDdc(Info, Output, percent);
        }
    }

    public IReadOnlyList<Display> Read() => Targets().Select(t => t.Access(null)).ToArray();

    public Display Write(string id, int percent)
    {
        if (Targets().Where(t => t.Info.Id == id).ToArray() is not [var target])
            throw new InvalidOperationException("显示器已断开或无法唯一识别");
        return target.Access(Math.Clamp(percent, 0, 100));
    }

    // Prefer the EDID serial within a PnP product. Numerous panels ship with a
    // missing or shared serial. In that case use the complete device instance path.
    public static string[] MatchIds(IReadOnlyList<(string Path, string? Serial)> devices)
    {
        var keys = devices.Select(d =>
        {
            string? serial = d.Serial?.Trim();
            string[] parts = d.Path.Split('\\');
            return parts.Length == 3 && !string.IsNullOrEmpty(serial) && serial.Any(c => c != '0')
                ? $@"EDID\{parts[1]}\{serial}" : null;
        }).ToArray();
        return keys.Select((key, index) => key != null && keys.Count(k => k == key) == 1
            ? key : devices[index].Path).ToArray();
    }

    private static IEnumerable<Target> Targets()
    {
        var identities = ActiveRows("WmiMonitorID", row => new Edid(Text(row["ManufacturerName"]),
            Text(row["UserFriendlyName"]), Text(row["SerialNumberID"])));
        var connectors = ActiveRows("WmiMonitorConnectionParams", row => (uint)row["VideoOutputTechnology"]);
        var lights = Backlights();
        var outputs = Outputs().ToArray();
        var ids = MatchIds(outputs.Select(o => (o.Path, identities[o.Path].FirstOrDefault()?.Serial)).ToArray());
        for (int i = 0; i < outputs.Length; i++)
        {
            var output = outputs[i];
            string path = output.Path;
            var edid = identities[path].ToArray();
            var connector = connectors[path].ToArray();
            var brightness = lights[path].ToArray();

            // D3DKMDT_VIDEO_OUTPUT_TECHNOLOGY: LVDS, embedded DP, embedded UDI, internal.
            bool builtIn = connector is [6 or 11 or 13 or 0x80000000] ||
                (connector is [] or [uint.MaxValue] && brightness.Length > 0);
            var error = output.Error;
            if (edid.Length > 1 || connector.Length > 1 || brightness.Length > 1 ||
                outputs.Count(o => o.Path == path) > 1)
                error = "无法唯一识别设备";
            var display = new Display(ids[i], Name(path, edid.FirstOrDefault()), builtIn, null, error);
            MonitorInfo geometry = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(output.Handle, ref geometry))
                display = display with { Left = geometry.Left, Primary = (geometry.Flags & 1) != 0 };
            yield return new Target(display, output, brightness.FirstOrDefault());
        }
    }

    private static string Name(string path, Edid? edid)
    {
        string[] parts = path.Split('\\');
        if (parts.Length != 3 || parts[1].Length < 4)
            return "显示器";
        string code = edid?.Maker is { Length: > 0 } maker ? maker : parts[1][..3];
        string model = edid?.Model is { Length: > 0 } name ? name : parts[1][3..];
        string brand = code switch
        {
            "DEL" => "Dell", "LEN" => "Lenovo", "SAM" => "Samsung", "GSM" => "LG",
            "HWP" or "HPN" => "HP", "ACI" or "AUS" => "ASUS", "ACR" => "Acer",
            "BEN" or "BNQ" => "BenQ", "PHL" => "Philips", "VSC" => "ViewSonic",
            _ => code
        };
        return model.StartsWith(brand + " ", StringComparison.OrdinalIgnoreCase) ? model : $"{brand} {model}";
    }
}
