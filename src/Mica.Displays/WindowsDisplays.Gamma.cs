using System.Runtime.InteropServices;

namespace Mica.Displays;

public sealed partial class WindowsDisplays : IGammaOutput
{
    public GammaReading? ReadGamma(string id) => AccessGamma(id, null, null);

    public bool WriteGamma(string id, GammaReading expected, ushort[] ramp) =>
        ramp.Length == 768 && AccessGamma(id, expected, ramp) != null;

    private static GammaReading? AccessGamma(string id, GammaReading? expected, ushort[]? write)
    {
        try
        {
            // Match before opening a DC. A DDC failure is independent of GDI.
            if (Targets().Where(t => t.Info.Id == id).ToArray() is not [var target] ||
                target.Info.Error != null) return null;
            var output = target.Output;
            MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(output.Handle, ref info) || !StandardColor(info.Device)) return null;
            string connection = info.Device + "|" + output.Path;
            if (expected != null && expected.Connection != connection) return null;
            nint dc = CreateDCW(info.Device, null, 0, 0);
            if (dc == 0) return null;
            try
            {
                var ramp = new ushort[768];
                if (!GetDeviceGammaRamp(dc, ramp) || Paths(output.Handle) is not [var path] ||
                    path != output.Path) return null;
                if (write != null && (!ramp.SequenceEqual(expected!.Ramp) || !SetDeviceGammaRamp(dc, write)))
                    return null;
                int scale = GetDpiForMonitor(output.Handle, 0, out uint dpi, out _) == 0
                    ? (int)Math.Round(dpi * 100d / 96) : 0;
                return new(connection, ramp, scale, info.Right - info.Left, info.Bottom - info.Top);
            }
            finally { DeleteDC(dc); }
        }
        catch (InvalidOperationException) { return null; }
    }

    // Avoid undefined gamma behavior on HDR/advanced-color paths. A source must
    // resolve to exactly one active target, even if enumeration missed a clone.
    private static bool StandardColor(string device)
    {
        const uint activePaths = 2;
        if (GetDisplayConfigBufferSizes(activePaths, out uint n, out uint m) != 0 || n == 0) return false;
        var paths = new ConfigPath[n];
        if (QueryDisplayConfig(activePaths, ref n, paths, ref m, new ConfigMode[m], 0) != 0) return false;
        int matches = 0;
        for (int i = 0; i < n; i++)
        {
            var p = paths[i];
            SourceName source = new() { Header = new(1, Marshal.SizeOf<SourceName>(), p.Source, p.SourceId) };
            if (GetSource(ref source) != 0) return false;
            if (source.Device != device) continue;
            AdvancedColor target = new() { Header = new(9, Marshal.SizeOf<AdvancedColor>(), p.Target, p.TargetId) };
            if (++matches > 1 || GetColor(ref target) != 0 || (target.Flags & 2) != 0) return false;
        }
        return matches == 1;
    }

    // Windows SDK DISPLAYCONFIG_PATH_INFO and MODE_INFO. Only the LUID and
    // source/target IDs are consumed, keep the remaining native union opaque.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct ConfigPath
    {
        [FieldOffset(0)] public long Source;
        [FieldOffset(8)] public uint SourceId;
        [FieldOffset(20)] public long Target;
        [FieldOffset(28)] public uint TargetId;
    }
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct ConfigMode { [FieldOffset(0)] public uint Type; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Header(uint type, int size, long adapter, uint id)
    {
        public uint Type = type;
        public int Size = size;
        public long Adapter = adapter;
        public uint Id = id;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct SourceName
    {
        public Header Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct AdvancedColor
    {
        public Header Header;
        public uint Flags, Encoding, Bits;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint n, [Out] ConfigPath[] paths,
        ref uint m, [Out] ConfigMode[] modes, nint topology);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetSource(ref SourceName source);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetColor(ref AdvancedColor target);
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateDCW(string driver, string? device, nint output, nint init);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")]
    private static extern bool GetDeviceGammaRamp(nint dc, [Out] ushort[] ramp);
    [DllImport("gdi32.dll")]
    private static extern bool SetDeviceGammaRamp(nint dc, [In] ushort[] ramp);
}
