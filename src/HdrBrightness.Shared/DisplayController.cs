using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HdrBrightness;

internal sealed record HdrDisplay(DisplayController.Target Target, string? DevicePath,
    string Name, bool HdrActive);

internal static class DisplayController
{
    private const uint OnlyActivePaths = 2;
    private const int InsufficientBuffer = 122;
    private const uint GetSourceName = 1;
    private const uint GetTargetName = 2;
    private const uint GetAdvancedColorInfo = 9;
    private const uint GetSdrWhiteLevel = 11;
    private const uint GetAdvancedColorInfo2 = 15;
    // The setter ABI is documented by ledoge/set_maxtml (main_sdrwhite.c).
    private const uint SetSdrWhiteLevel = 0xFFFFFFEE;
    private const uint SdrWhiteAtZero = 1000; // 80 cd/m², in units of 1/1000 of 80 cd/m²
    private const uint SdrWhitePerPercent = 50; // 4 cd/m² per slider step

    public static List<HdrDisplay> GetDisplays()
    {
        var displays = new List<HdrDisplay>();
        var targets = new HashSet<Target>();
        foreach (var path in GetActivePaths())
        {
            var target = new Target(path.Target.Adapter, path.Target.Id);
            if (!targets.Add(target))
                continue;

            var color = ReadColorState(target);
            if (!color.Supported)
                continue;

            var monitor = ReadTargetName(target);
            var source = new SourceName { Header = Header<SourceName>(GetSourceName, path.Source.Adapter, path.Source.Id) };
            int sourceResult = DisplayConfigGetDeviceInfo(ref source);
            string displayId = sourceResult == 0 && !string.IsNullOrWhiteSpace(source.DeviceName)
                ? source.DeviceName.Replace(@"\\.\", "", StringComparison.Ordinal)
                : $"#{displays.Count + 1}";
            string label = string.IsNullOrWhiteSpace(monitor.FriendlyName)
                ? displayId : $"{monitor.FriendlyName} · {displayId}";
            // Cloned targets can share a source name, even for identical monitor models.
            if (displays.Exists(display => display.Name == label))
                label = $"{label} / {displays.Count + 1}";
            displays.Add(new HdrDisplay(target, monitor.DevicePath, label, color.Active));
        }
        return displays;
    }

    public static HdrDisplay? SelectDisplay(List<HdrDisplay> displays, string? preferred, HdrDisplay? previous = null) =>
        (preferred is null ? null : displays.Find(display =>
            string.Equals(display.DevicePath, preferred, StringComparison.OrdinalIgnoreCase)))
        ?? (previous is null ? null : displays.Find(display => display.Target == previous.Target &&
            string.Equals(display.DevicePath, previous.DevicePath, StringComparison.OrdinalIgnoreCase)))
        ?? displays.Find(display => display.HdrActive)
        ?? (displays.Count == 0 ? null : displays[0]);

    public static int ReadBrightness(HdrDisplay display)
    {
        var request = new WhiteLevel { Header = Header<WhiteLevel>(GetSdrWhiteLevel, display.Target) };
        Check(DisplayConfigGetDeviceInfo(ref request));
        if (request.Level == 0)
            throw new Win32Exception(13);

        double percent = ((double)request.Level - SdrWhiteAtZero) / SdrWhitePerPercent;
        return (int)Math.Clamp(Math.Round(percent), 0, 100);
    }

    public static void WriteBrightness(HdrDisplay display, int percent)
    {
        var target = display.Target;
        if (display.DevicePath is { } devicePath &&
            !string.Equals(ReadTargetName(target).DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
            throw new Win32Exception(1167);

        if (!ReadColorState(target).Active)
            throw new Win32Exception(50);

        var request = new WriteWhiteLevel
        {
            Header = Header<WriteWhiteLevel>(SetSdrWhiteLevel, target),
            Level = SdrWhiteAtZero + (uint)Math.Clamp(percent, 0, 100) * SdrWhitePerPercent,
            FinalValue = 1,
        };
        Check(DisplayConfigSetDeviceInfo(ref request));
    }

    public static int ToNits(int percent) => 80 + 4 * percent;

    private static PathInfo[] GetActivePaths()
    {
        // The configuration can change between the size query and the actual read.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            Check(GetDisplayConfigBufferSizes(OnlyActivePaths, out uint pathCount, out uint modeCount));
            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            int result = QueryDisplayConfig(OnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (result == InsufficientBuffer)
                continue;
            Check(result);
            Array.Resize(ref paths, (int)pathCount);
            return paths;
        }
        throw new Win32Exception(InsufficientBuffer);
    }

    private static (bool Supported, bool Active) ReadColorState(Target target)
    {
        var modern = new AdvancedColorInfo2
        {
            Header = Header<AdvancedColorInfo2>(GetAdvancedColorInfo2, target),
        };
        int result = DisplayConfigGetDeviceInfo(ref modern);
        if (result == 0)
            return ((modern.Flags & (1u << 4)) != 0 || modern.ActiveMode == 2, modern.ActiveMode == 2);

        // Older Windows 11 builds only identify the display's Advanced Color mode.
        var legacy = new AdvancedColorInfo
        {
            Header = Header<AdvancedColorInfo>(GetAdvancedColorInfo, target),
        };
        if (DisplayConfigGetDeviceInfo(ref legacy) == 0)
        {
            bool wideColorOnly = (legacy.Flags & 4) != 0;
            return (!wideColorOnly && (legacy.Flags & 1) != 0, !wideColorOnly && (legacy.Flags & 2) != 0);
        }
        return (false, false);
    }

    private static (string? FriendlyName, string? DevicePath) ReadTargetName(Target target)
    {
        var monitor = new TargetName { Header = Header<TargetName>(GetTargetName, target) };
        return DisplayConfigGetDeviceInfo(ref monitor) == 0
            ? (monitor.FriendlyName, string.IsNullOrWhiteSpace(monitor.DevicePath) ? null : monitor.DevicePath)
            : (null, null);
    }

    private static void Check(int result)
    {
        if (result != 0)
            throw new Win32Exception(result);
    }

    private static DeviceInfoHeader Header<T>(uint type, Target target) where T : struct =>
        Header<T>(type, target.Adapter, target.Id);

    private static DeviceInfoHeader Header<T>(uint type, Luid adapter, uint id) where T : struct =>
        new() { Type = type, Size = (uint)Marshal.SizeOf<T>(), Adapter = adapter, Id = id };

    internal readonly record struct Target(Luid Adapter, uint Id);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public uint Type;
        public uint Size;
        public Luid Adapter;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathSource
    {
        public Luid Adapter;
        public uint Id;
        public uint ModeIndex;
        public uint Status;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathTarget
    {
        public Luid Adapter;
        public uint Id;
        public uint ModeIndex;
        public int OutputTechnology;
        public int Rotation;
        public int Scaling;
        public uint RefreshRateNumerator;
        public uint RefreshRateDenominator;
        public int ScanLineOrdering;
        public int TargetAvailable; // Win32 BOOL
        public uint Status;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public PathSource Source;
        public PathTarget Target;
        public uint Flags;
    }

    // QueryDisplayConfig requires a mode buffer, but this app only consumes the paths.
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct ModeInfo
    {
        [FieldOffset(16)] public ulong ModeUnionAlignment;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string? DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public int OutputTechnology;
        public ushort EdidManufacturer;
        public ushort EdidProduct;
        public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColorInfo
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public int ColorEncoding;
        public uint BitsPerChannel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColorInfo2
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public int ColorEncoding;
        public uint BitsPerChannel;
        public int ActiveMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WhiteLevel
    {
        public DeviceInfoHeader Header;
        public uint Level;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WriteWhiteLevel
    {
        public DeviceInfoHeader Header;
        public uint Level;
        public byte FinalValue;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
        ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topologyId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceName request);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetName request);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref AdvancedColorInfo request);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref AdvancedColorInfo2 request);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref WhiteLevel request);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigSetDeviceInfo(ref WriteWhiteLevel request);
}
