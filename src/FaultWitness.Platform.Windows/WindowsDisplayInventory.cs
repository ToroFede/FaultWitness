using System.Globalization;
using System.Runtime.InteropServices;
using FaultWitness.Core;

namespace FaultWitness.Platform.Windows;

internal static class WindowsDisplayInventory
{
    private const uint ActivePaths = 0x2;
    private const uint VirtualModeAware = 0x10;
    private const uint VirtualRefreshRateAware = 0x40;
    private const uint SupportsVirtualMode = 0x8;
    private const uint BoostRefreshRate = 0x10;
    private const uint AttachedToDesktop = 0x1;
    private const uint PrimaryDevice = 0x4;
    private const uint MirroringDriver = 0x8;
    private const int InvalidParameter = 87;
    private const int InsufficientBuffer = 122;
    private const int MaxModes = 512;
    private const string DisplayConfigSource = "QueryDisplayConfig";
    private const string GdiModesSource = "EnumDisplaySettingsEx";

    internal static InventoryGroup Read(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var flags = ActivePaths | VirtualModeAware | VirtualRefreshRateAware;
        var error = ReadPaths(flags, token, out var paths, out var modes);
        if (error == InvalidParameter)
        {
            flags = ActivePaths;
            error = ReadPaths(flags, token, out paths, out modes);
        }

        if (error != 0)
            return new(WindowsSystemInventory.Displays, []) { Availability = WindowsInventoryNativeSource.NativeStatus((uint)error) };

        var desktop = ReadDesktopDevices(token);
        var devices = new List<InventoryDevice>();
        var isPartial = false;
        foreach (var path in paths.DistinctBy(path => (path.Target.Adapter, path.Target.Id)))
        {
            token.ThrowIfCancellationRequested();
            var id = devices.Count + 1;
            var target = TargetName.Create(path.Target.Adapter, path.Target.Id);
            var targetError = GetTargetName(ref target);
            var monitorName = targetError == 0 ? WindowsInventoryNativeSource.CleanText(target.FriendlyName) : null;
            var virtualMode = (path.Flags & SupportsVirtualMode) != 0;
            var sourceMode = FindMode(modes, virtualMode ? path.Source.ModeIndex >> 16 : path.Source.ModeIndex, 1, path.Source.Adapter, path.Source.Id);
            var targetMode = FindMode(modes, virtualMode ? path.Target.ModeIndex >> 16 : path.Target.ModeIndex, 2, path.Target.Adapter, path.Target.Id);
            var color = ColorInfo.Create(path.Target.Adapter, path.Target.Id);
            var colorError = GetColorInfo(ref color);
            var gdi = SourceName.Create(path.Source.Adapter, path.Source.Id);
            var sameSource = paths.Count(candidate => candidate.Source.Adapter.Equals(path.Source.Adapter) && candidate.Source.Id == path.Source.Id);
            // A cloned desktop source cannot identify one physical display as primary.
            var sourceName = sameSource == 1 && GetSourceName(ref gdi) == 0 ? gdi.Name : null;
            var availableModes = !string.IsNullOrEmpty(sourceName)
                ? ReadModes(sourceName, token) : (Modes: Array.Empty<string>(), IsPartial: false);
            isPartial |= availableModes.IsPartial;

            devices.Add(new("display-" + id, [
                new("InventoryDisplayNumber", id.ToString(CultureInfo.InvariantCulture)),
                new("InventoryDisplayName", monitorName, monitorName is null ? MissingStatus(targetError) : InventoryAvailability.Available),
                DisplayRole(sourceName, desktop),
                DesktopPosition(sourceMode),
                Field("InventoryDisplayDesktopMode", Dimensions(sourceMode?.SourceWidth ?? 0, sourceMode?.SourceHeight ?? 0)),
                Field("InventoryDisplaySignalMode", Dimensions(targetMode?.Signal.Width ?? 0, targetMode?.Signal.Height ?? 0)),
                Field("InventoryDisplaySignalRefresh", Rate(targetMode?.Signal.VerticalRefresh.Numerator ?? 0,
                    targetMode?.Signal.VerticalRefresh.Denominator ?? 0)),
                Field("InventoryDisplayDesktopRefresh", Rate(path.Target.Refresh.Numerator, path.Target.Refresh.Denominator)),
                flags.HasFlagValue(VirtualRefreshRateAware)
                    ? WindowsSystemInventory.State("InventoryDisplayDrr", (path.Flags & BoostRefreshRate) != 0)
                    : WindowsSystemInventory.Missing("InventoryDisplayDrr"),
                ColorStatus("InventoryDisplayHdrSupported", colorError, (color.Value & 0x10) != 0),
                ColorStatus("InventoryDisplayHdrActive", colorError, color.Mode == 2),
                new InventoryField("InventoryDisplayVrr", null, InventoryAvailability.NotSupported),
                (availableModes.Modes.Length == 0
                    ? new InventoryField("InventoryDisplaySupportedModes", null, sameSource > 1
                        ? InventoryAvailability.NotSupported : InventoryAvailability.Unavailable)
                    : new InventoryField("InventoryDisplaySupportedModes", string.Join(" · ", availableModes.Modes))) with { Source = GdiModesSource }
            ]) { Source = DisplayConfigSource });
        }
        return new(WindowsSystemInventory.Displays, devices) { IsPartial = isPartial };
    }

    private static bool HasFlagValue(this uint flags, uint flag) => (flags & flag) != 0;

    private static List<DisplayDevice> ReadDesktopDevices(CancellationToken token)
    {
        var devices = new List<DisplayDevice>();
        for (uint index = 0; index < 128; index++)
        {
            token.ThrowIfCancellationRequested();
            var device = new DisplayDevice { Size = (uint)Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevicesW(IntPtr.Zero, index, ref device, 0)) break;
            devices.Add(device);
        }
        return devices;
    }

    internal static InventoryField DisplayRole(string? sourceName, IReadOnlyList<DisplayDevice> devices)
    {
        const string key = "InventoryDisplayRole";
        var matches = devices.Where(d => (d.StateFlags & (AttachedToDesktop | MirroringDriver)) == AttachedToDesktop &&
            !string.IsNullOrEmpty(sourceName) && string.Equals(sourceName, d.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
        var role = matches.Length == 1
            ? WindowsSystemInventory.Label(key, (matches[0].StateFlags & PrimaryDevice) != 0
                ? "InventoryDisplayPrimary" : "InventoryDisplaySecondary")
            : WindowsSystemInventory.Missing(key);
        return role with { Source = "EnumDisplayDevices" };
    }

    internal static InventoryField DesktopPosition(ModeInfo? mode) =>
        Field("InventoryDisplayPosition", mode is { Type: 1, SourceWidth: > 0, SourceHeight: > 0 } source
            ? FormattableString.Invariant($"X {source.SourceX}   Y {source.SourceY}") : null);

    private static ModeInfo? FindMode(ModeInfo[] modes, uint index, uint type, Luid adapter, uint id)
    {
        if (index >= modes.Length) return null;
        var mode = modes[index];
        return mode.Type == type && mode.Adapter.Equals(adapter) && mode.Id == id ? mode : null;
    }

    private static int ReadPaths(uint flags, CancellationToken token, out PathInfo[] paths, out ModeInfo[] modes)
    {
        paths = [];
        modes = [];
        // The active topology can change between the size query and the actual read.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var error = GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount);
            if (error != 0) return error;
            if (pathCount > 128 || modeCount > 512) return InsufficientBuffer;
            if (pathCount == 0) return 0;
            var pathBuffer = new PathInfo[pathCount];
            var modeBuffer = new ModeInfo[modeCount];
            error = QueryDisplayConfig(flags, ref pathCount, pathBuffer, ref modeCount, modeBuffer, IntPtr.Zero);
            if (error == InsufficientBuffer) continue;
            if (error != 0) return error;
            paths = pathBuffer[..(int)pathCount];
            modes = modeBuffer[..(int)modeCount];
            return 0;
        }
        return InsufficientBuffer;
    }

    private static (string[] Modes, bool IsPartial) ReadModes(string name, CancellationToken token)
    {
        var modes = new List<(uint Width, uint Height, uint Frequency)>();
        for (uint index = 0; index <= MaxModes; index++)
        {
            token.ThrowIfCancellationRequested();
            var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
            // GDI enumerates supported modes after initializing the cache with index zero.
            if (!EnumDisplaySettingsEx(name, index, ref mode, 0)) return (FormatModes(modes), false);
            if (index == MaxModes) return (FormatModes(modes), true);
            if (mode.Width > 0 && mode.Height > 0)
                modes.Add((mode.Width, mode.Height, mode.Frequency > 1 ? mode.Frequency : 0));
        }
        return (FormatModes(modes), false);
    }

    private static string[] FormatModes(IEnumerable<(uint Width, uint Height, uint Frequency)> modes) =>
        modes.GroupBy(mode => (mode.Width, mode.Height))
            .OrderByDescending(group => group.Key.Width).ThenByDescending(group => group.Key.Height)
            .Select(group =>
            {
                var frequencies = group.Select(mode => mode.Frequency).Where(value => value > 0).Distinct().OrderDescending().ToArray();
                var dimension = Dimensions(group.Key.Width, group.Key.Height)!;
                return frequencies.Length == 0 ? dimension :
                    dimension + " @ " + string.Join("/", frequencies.Select(value => value.ToString(CultureInfo.InvariantCulture))) + " Hz";
            }).ToArray();

    internal static string? Rate(uint numerator, uint denominator) => numerator > 0 && denominator > 0
        ? (numerator / (double)denominator).ToString("0.##", CultureInfo.InvariantCulture) + " Hz" : null;

    private static string? Dimensions(uint width, uint height) => width > 0 && height > 0
        ? FormattableString.Invariant($"{width} × {height}") : null;

    private static InventoryField Field(string key, string? value) =>
        value is null ? WindowsSystemInventory.Missing(key) : new(key, value);

    private static InventoryAvailability MissingStatus(int error) => WindowsInventoryNativeSource.NativeStatus((uint)error);

    private static InventoryField ColorStatus(string key, int error, bool enabled) => error == 0
        ? WindowsSystemInventory.State(key, enabled)
        : new(key, null, error == InvalidParameter ? InventoryAvailability.NotSupported : MissingStatus(error));

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rational { public uint Numerator, Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PathSource { public Luid Adapter; public uint Id, ModeIndex, StatusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PathTarget
    {
        public Luid Adapter;
        public uint Id, ModeIndex, OutputTechnology, Rotation, Scaling;
        public Rational Refresh;
        public uint ScanlineOrdering, TargetAvailable, StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PathInfo { public PathSource Source; public PathTarget Target; public uint Flags; }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    internal struct VideoSignal
    {
        [FieldOffset(16)] public Rational VerticalRefresh;
        [FieldOffset(24)] public uint Width;
        [FieldOffset(28)] public uint Height;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    internal struct ModeInfo
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(4)] public uint Id;
        [FieldOffset(8)] public Luid Adapter;
        [FieldOffset(16)] public VideoSignal Signal;
        [FieldOffset(16)] public uint SourceWidth;
        [FieldOffset(20)] public uint SourceHeight;
        [FieldOffset(28)] public int SourceX;
        [FieldOffset(32)] public int SourceY;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct InfoHeader
    {
        public uint Type, Size;
        public Luid Adapter;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct TargetName
    {
        public InfoHeader Header;
        public uint Flags, Technology;
        public ushort EdidManufacturer, EdidProduct;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;

        public static TargetName Create(Luid adapter, uint id) =>
            new() { Header = new() { Type = 2, Size = (uint)Marshal.SizeOf<TargetName>(), Adapter = adapter, Id = id } };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SourceName
    {
        public InfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;

        public static SourceName Create(Luid adapter, uint id) =>
            new() { Header = new() { Type = 1, Size = (uint)Marshal.SizeOf<SourceName>(), Adapter = adapter, Id = id } };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ColorInfo
    {
        public InfoHeader Header;
        public uint Value, Encoding, BitsPerChannel, Mode;

        public static ColorInfo Create(Luid adapter, uint id) =>
            new() { Header = new() { Type = 15, Size = (uint)Marshal.SizeOf<ColorInfo>(), Adapter = adapter, Id = id } };
    }

    // DISPLAY_DEVICEW ends in two 128-character identifiers. Leave them in native memory.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Size = 840)]
    internal struct DisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint StateFlags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 220)]
    internal struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(184)] public uint Frequency;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
        ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);

    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetTargetName(ref TargetName request);

    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetSourceName(ref SourceName request);

    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetColorInfo(ref ColorInfo request);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(IntPtr device, uint index, ref DisplayDevice display, uint flags);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsEx(string source, uint mode, ref DevMode settings, uint flags);
}
