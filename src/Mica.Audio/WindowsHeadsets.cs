using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Mica.Audio;

public sealed class WindowsHeadsets : IHeadsetBackend
{
    private const string Container = "System.Devices.Aep.ContainerId";
    private const string Connected = "System.Devices.Aep.IsConnected";
    private readonly SemaphoreSlim serial = new(1);

    public Task<Snapshot> ReadAsync(CancellationToken token) => Task.Run(() => ScanAsync(token), token);

    private static async Task<Snapshot> ScanAsync(CancellationToken token)
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(token);
        var radio = adapter == null ? null : await adapter.GetRadioAsync().AsTask(token);
        var paired = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            [Container, Connected], DeviceInformationKind.AssociationEndpoint).AsTask(token);
        var endpoints = CoreAudio.RenderDevices();
        var result = new List<Headset>();
        foreach (var device in paired)
        {
            if (!device.Pairing.IsPaired || !device.Properties.TryGetValue(Container, out var value)
                || value is not Guid id || id == Guid.Empty || string.IsNullOrWhiteSpace(device.Name)) continue;
            var matches = endpoints.Where(e => e.Container == id && e.Headphones).ToArray();
            if (matches.Length == 0) continue;
            // Windows has no remote multipoint occupancy count. Only reconnect
            // an audio profile on an existing local classic Bluetooth link.
            bool linked = device.Properties.TryGetValue(Connected, out var connected) && connected is true;
            var output = endpoints.FirstOrDefault(e => e.Default);
            result.Add(new(id, device.Name, linked ? Capacity.Available : Capacity.Unknown,
                matches.Any(e => e.Active), output == null ? Output.Unknown :
                output.Container == id ? Output.Headset : output.Speakers ? Output.Speakers : Output.Other));
        }
        return new(radio?.State == RadioState.On, result.GroupBy(d => d.Id)
            .Where(g => g.Count() == 1).Select(g => g.Single()).ToArray());
    }

    public async Task<bool> RequestAsync(Guid id, Command command, CancellationToken token)
    {
        if (command is not Command.Connect and not Command.Disconnect) return false;
        await serial.WaitAsync(token);
        try
        {
            var snapshot = await ReadAsync(token);
            if (!snapshot.BluetoothOn || snapshot.Find(id) is not { } device) return false;
            if (command == Command.Connect && (device.AudioReady || device.Capacity != Capacity.Available)) return false;
            if (command == Command.Disconnect && !device.AudioReady) return false;
            return await Task.Run(() => CoreAudio.Request(id, command, token), token);
        }
        finally { serial.Release(); }
    }
}

// Resolve the KS filter through the selected render endpoint's topology.
// Never pair, remove a device, change its services or set a system default.
internal static class CoreAudio
{
    internal sealed record Endpoint(Guid Container, string Id, bool Active, bool Default, bool Speakers, bool Headphones);
    private static readonly Key ContainerKey = new(new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    private static readonly Key FormFactor = new(new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);

    internal static List<Endpoint> RenderDevices()
    {
        var devices = (IEnumerator)new Enumerator();
        var result = new List<Endpoint>();
        string? primary = null;
        if (devices.Default(0, 1, out var current) >= 0) primary = current.Id();
        var collection = devices.Enumerate(0, 1 | 8); // eRender, ACTIVE or UNPLUGGED
        uint count = collection.Count();
        for (uint i = 0; i < count; i++)
        {
            try
            {
                var device = collection.Item(i);
                var properties = device.Properties(0);
                var container = Read(properties, ContainerKey);
                var id = device.Id();
                bool isDefault = id == primary;
                var form = Read(properties, FormFactor) as uint?;
                result.Add(new(container is Guid guid ? guid : Guid.Empty, id, device.State() == 1,
                    isDefault, isDefault && form == 1, form is 3 or 5));
            }
            catch (COMException) { /* disappeared during enumeration */ }
        }
        return result;
    }

    private static object? Read(IStore properties, Key key)
    {
        properties.GetValue(ref key, out var value);
        try
        {
            if (value.Type == 72 && value.Pointer != 0) return Marshal.PtrToStructure<Guid>(value.Pointer);
            if (value.Type == 19) return value.Number;
            return null;
        }
        finally { PropVariantClear(ref value); }
    }

    internal static bool Request(Guid id, Command command, CancellationToken token)
    {
        var endpoints = RenderDevices().Where(e => e.Container == id && e.Headphones).ToArray();
        if (id == Guid.Empty || endpoints.Length == 0 || endpoints.Any(e => e.Active) != (command == Command.Disconnect))
            return false;
        var target = endpoints.First(e => e.Active == (command == Command.Disconnect));
        var devices = (IEnumerator)new Enumerator();
        var device = devices.Get(target.Id);
        if (!id.Equals(Read(device.Properties(0), ContainerKey))) return false;
        var topology = (ITopology)device.Activate(typeof(ITopology).GUID, 23, 0);
        if (topology.Count() != 1) return false;
        var filter = devices.Get(topology.Connector(0).ConnectedDeviceId());
        var control = (IKsControl)filter.Activate(typeof(IKsControl).GUID, 23, 0);
        var property = new KsProperty(command);
        token.ThrowIfCancellationRequested();
        return control.KsProperty(ref property, (uint)Marshal.SizeOf<KsProperty>(), 0, 0, out _) >= 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KsProperty(Command command)
    {
        public Guid Set = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"); // KSPROPSETID_BtAudio
        public uint Id = command == Command.Connect ? 0u : 1u; // KSPROPERTY_ONESHOT_RECONNECT / DISCONNECT
        public uint Flags = 1; // KSPROPERTY_TYPE_GET, no value buffer
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Key(Guid format, uint index)
    {
        public readonly Guid Format = format;
        public readonly uint Index = index;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
        [FieldOffset(8)] public uint Number;
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class Enumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator
    {
        ICollection Enumerate(int flow, uint states);
        [PreserveSig] int Default(int flow, int role, out IDevice device);
        IDevice Get([MarshalAs(UnmanagedType.LPWStr)] string id);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICollection
    {
        uint Count();
        IDevice Item(uint index);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object Activate(in Guid iid, int context, nint parameters);
        IStore Properties(int mode);
        [return: MarshalAs(UnmanagedType.LPWStr)] string Id();
        uint State();
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStore
    {
        void Count(out uint count);
        void At(uint index, out Key key);
        void GetValue(ref Key key, out Variant value);
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITopology
    {
        uint Count();
        IConnector Connector(uint index);
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IConnector
    {
        void GetType(out int type);
        void GetDataFlow(out int flow);
        void ConnectTo(IConnector other);
        void Disconnect();
        void IsConnected(out int connected);
        void GetConnectedTo(out IConnector other);
        void GetConnectorIdConnectedTo(out nint id);
        [return: MarshalAs(UnmanagedType.LPWStr)] string ConnectedDeviceId();
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IKsControl
    {
        [PreserveSig] int KsProperty(ref KsProperty property, uint length, nint data, uint size, out uint returned);
    }
}
