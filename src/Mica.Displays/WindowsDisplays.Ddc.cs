using System.Runtime.InteropServices;

namespace Mica.Displays;

public sealed partial class WindowsDisplays
{
    private const byte Luminance = 0x10;
    private const uint Active = 1, InterfaceName = 1;
    private record Output(nint Handle, string Path, string? Error = null);

    // EDD_GET_DEVICE_INTERFACE_NAME returns \\?\DISPLAY#model#instance#{guid}.
    // Match the entire PnP instance, never DISPLAY1, the primary flag, or the model alone.
    public static string? InstancePath(string deviceInterface)
    {
        string[] parts = deviceInterface.ToUpperInvariant().Split('#');
        if (parts.Length != 4 || parts[0] != @"\\?\DISPLAY" ||
            parts[1].Length == 0 || parts[2].Length == 0 || !parts[3].StartsWith('{'))
            return null;
        return $@"DISPLAY\{parts[1]}\{parts[2]}";
    }

    private static IEnumerable<Output> Outputs()
    {
        List<nint> handles = [];
        if (!EnumDisplayMonitors(0, 0, (handle, _, _, _) => { handles.Add(handle); return true; }, 0))
            throw new InvalidOperationException("无法枚举显示器");

        foreach (var handle in handles)
        {
            var paths = Paths(handle);
            if (paths.Count == 0)
                yield return new Output(handle, $"unknown:{handle}", "无法识别设备");
            foreach (var path in paths)
                yield return new Output(handle, path, paths.Count > 1 ? "无法区分镜像屏幕" : null);
        }
    }

    private static List<string> Paths(nint handle)
    {
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        List<string> paths = [];
        if (!GetMonitorInfoW(handle, ref info))
            return paths;
        DisplayDevice device = new() { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint index = 0; EnumDisplayDevicesW(info.Device, index, ref device, InterfaceName); index++)
        {
            if ((device.Flags & Active) != 0 && InstancePath(device.Id) is { } path)
                paths.Add(path);
        }
        return paths;
    }

    private static Display AccessDdc(Display display, Output output, int? percent)
    {
        // A logical desktop may represent several physical outputs (e.g. mirroring).
        // dxva2 gives no instance paths for them. Never infer compatibility from array order.
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(output.Handle, out uint count) || count == 0)
            return display with { Error = "DDC/CI 不可用" };
        if (count != 1)
            return display with { Error = "无法区分物理屏幕" };
        if (!GetPhysicalMonitorsFromHMONITOR(output.Handle, 1, out var monitor))
            return display with { Error = "DDC/CI 连接失败" };
        try
        {
            Display ReadVcp(out uint maximum)
            {
                if (!GetVCPFeatureAndVCPFeatureReply(monitor.Handle, Luminance, 0, out var raw, out maximum)
                    || maximum == 0 || raw > maximum)
                    return display with { Error = "DDC/CI 亮度不可读" };
                return display with { Percent = Brightness.ToPercent(raw, maximum) };
            }

            var before = ReadVcp(out var maximum);
            if (percent is null || before.Error is not null)
                return before;

            // The topology may have changed while the comparatively slow DDC query ran.
            if (Paths(output.Handle) is not [var path] || path != output.Path)
                return display with { Error = "屏幕连接已变化" };
            bool written = SetVCPFeature(monitor.Handle, Luminance, Brightness.ToRaw(percent.Value, maximum));
            var after = ReadVcp(out _);
            if (after.Percent is null)
                return display with { Error = "DDC/CI 回读失败" };
            return written ? after : after with { Error = "DDC/CI 写入失败" };
        }
        finally
        {
            DestroyPhysicalMonitor(monitor.Handle);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Label;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public int Left, Top, Right, Bottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    private delegate bool MonitorCallback(nint monitor, nint dc, nint bounds, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string adapter, uint index, ref DisplayDevice device, uint flags);
    [DllImport("dxva2.dll")]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);
    [DllImport("dxva2.dll")]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, out PhysicalMonitor single);
    [DllImport("dxva2.dll")]
    private static extern bool DestroyPhysicalMonitor(nint monitor);
    [DllImport("dxva2.dll")]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(nint monitor, byte code, nint type, out uint value, out uint maximum);
    [DllImport("dxva2.dll")]
    private static extern bool SetVCPFeature(nint monitor, byte code, uint value);
}
