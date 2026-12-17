using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FaultWitness.Platform.Disk;

internal readonly record struct FileKey(ulong Volume, ulong Id);
internal readonly record struct DiskEntry(FileKey Key, bool Directory, long Length, long Allocated, long Modified, uint Links)
{
    internal uint ModifiedNanoseconds { get; init; }
}

internal static class DiskMetadata
{
    internal static bool Expected(Exception error) => error is IOException or UnauthorizedAccessException
        or ArgumentException or NotSupportedException or EntryPointNotFoundException or DllNotFoundException;

    internal static string LocalRoot(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path != Path.GetFullPath(path))
            throw new IOException();
        var root = Path.GetPathRoot(path)!;
        if (OperatingSystem.IsWindows())
        {
            if (root.Length != 3 || !char.IsAsciiLetter(root[0]) || path.AsSpan(2).Contains(':')
                || !IsDirectVolume(root) || new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable))
                throw new IOException();
            return root;
        }

        // Match the deepest mount before accessing the selected path. Never probe a network share.
        if (OperatingSystem.IsLinux())
        {
            var match = File.ReadLines("/proc/self/mountinfo")
                .Select(line => line.Split(' '))
                .Where(parts => parts.Length > 6)
                .Select(parts => (Path: parts[4].Replace(@"\040", " ", StringComparison.Ordinal)
                    .Replace(@"\011", "\t", StringComparison.Ordinal).Replace(@"\012", "\n", StringComparison.Ordinal)
                    .Replace(@"\134", @"\", StringComparison.Ordinal), Type: parts[Array.IndexOf(parts, "-") + 1]))
                .Where(item => item.Path == "/" || path == item.Path || path.StartsWith(item.Path + "/", StringComparison.Ordinal))
                .MaxBy(item => item.Path.Length);
            if (match.Type is not ("ext2" or "ext3" or "ext4" or "xfs" or "btrfs" or "tmpfs" or "overlay" or "zfs" or "f2fs" or "vfat" or "exfat" or "ntfs3"))
                throw new IOException();
        }
        else if (!OperatingSystem.IsMacOS() || path.StartsWith("/net/", StringComparison.Ordinal)
            || path.StartsWith("/Network/", StringComparison.Ordinal)) throw new IOException();
        return root;
    }

    private static bool IsDirectVolume(string root)
    {
        var target = new char[1024];
        return QueryDosDeviceW(root[..2], target, (uint)target.Length) != 0 &&
            target.AsSpan().StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase);
    }

    internal sealed class DirectoryGuard : IDisposable
    {
        private readonly Stack<SafeFileHandle> held = new();
        internal FileKey Key { get; }

        internal DirectoryGuard(string path)
        {
            var root = LocalRoot(path);
            var current = root;
            try
            {
                Key = Read(root).Key;
                foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    current = Path.Combine(current, part);
                    DiskEntry entry;
                    if (OperatingSystem.IsWindows())
                    {
                        // Reject reparse points and deny delete sharing while enumerating or renaming.
#pragma warning disable CA2000 // DirectoryGuard owns these handles, including on constructor failure.
                        held.Push(OpenWindows(current, 0x80, 3));
#pragma warning restore CA2000
                        entry = Inspect(held.Peek());
                    }
                    else entry = Read(current);
                    if (!entry.Directory) throw new IOException();
                    Key = entry.Key;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            while (held.TryPop(out var handle)) handle.Dispose();
        }
    }

    internal static DiskEntry Read(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            using var handle = OpenWindows(path, 0x80, 7);
            return Inspect(handle);
        }

        if (OperatingSystem.IsLinux())
        {
            // AT_SYMLINK_NOFOLLOW | AT_NO_AUTOMOUNT, STATX_BASIC_STATS | STATX_MNT_ID
            if (Statx(-100, path, 0x900, 0x7ff | 0x1000, out var file) != 0
                || (file.Mask & 0x1746) != 0x1746) throw new IOException();
            return FromLinux(file);
        }

        if (OperatingSystem.IsMacOS() && DarwinStat(path, out var mac) == 0 && (mac.Mode & 0xf000) != 0xa000
            && DarwinFs(path, out var fs) == 0 && (fs.Flags & 0x1000) != 0)
            return FromMac(mac);
        throw new IOException();
    }

    private static DiskEntry FromMac(MacFile mac) =>
        UnixEntry(mac.Device, mac.Inode, mac.Mode, mac.Size, mac.Blocks, mac.Modified, mac.Links)
            with { ModifiedNanoseconds = mac.ModifiedNanoseconds };

    internal static SafeFileHandle OpenVerifiedRead(string path, DiskEntry expected)
    {
        if (expected.Directory || expected.Links != 1) throw new IOException();
        var handle = OperatingSystem.IsWindows() ? OpenWindows(path, 0x80000000, 1) : OpenUnixRead(path);
        try
        {
            if (InspectRead(handle) != expected) throw new IOException();
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle OpenUnixRead(string path)
    {
        // O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC. A FIFO swapped in after lstat cannot block open.
        var fd = Open(path, OperatingSystem.IsLinux() ? 0xA0800 : 0x1000104);
        if (fd < 0) throw new IOException();
        return new SafeFileHandle(fd, true);
    }

    internal static DiskEntry InspectRead(SafeFileHandle handle)
    {
        if (OperatingSystem.IsWindows()) return Inspect(handle);
        if (OperatingSystem.IsLinux() && StatxHandle(handle, "", 0x1000, 0x17ff, out var file) == 0 &&
            (file.Mask & 0x1746) == 0x1746)
            return FromLinux(file);
        if (OperatingSystem.IsMacOS() && DarwinFstat(handle, out var mac) == 0) return FromMac(mac);
        throw new IOException();
    }

    private static DiskEntry FromLinux(LinuxFile file) =>
        UnixEntry(file.MountId, file.Inode, file.Mode, file.Size, file.Blocks, file.Modified, file.Links)
            with { ModifiedNanoseconds = file.ModifiedNanoseconds };

    private static DiskEntry UnixEntry(ulong volume, ulong inode, ushort mode, long size, long blocks, long modified, uint links)
    {
        var type = mode & 0xf000;
        if (type is not (0x4000 or 0x8000) || size < 0 || blocks < 0 || blocks > long.MaxValue / 512)
            throw new IOException();
        return new(new(volume, inode), type == 0x4000, size, blocks * 512, modified, links);
    }

    internal static SafeFileHandle OpenWindows(string path, uint access, uint share, bool createNew = false)
    {
        // CREATE_NEW or OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT
        var handle = CreateFileW(path, access, share, 0, createNew ? 1u : 3u, 0x02200000, 0);
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        throw new IOException();
    }

    internal static DiskEntry Inspect(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var file)
            || (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0
            || !GetFileInformationByHandleEx(handle, 1, out var sizes, 24)
            || sizes.Allocation < 0 || sizes.Length < 0) throw new IOException();

        return new(new(file.Volume, ((ulong)file.High << 32) | file.Low),
            (file.Attributes & FileAttributes.Directory) != 0, sizes.Length, sizes.Allocation, file.Modified, file.Links);
    }

    // Fixed ABI offsets, independent of managed structure packing.
    [StructLayout(LayoutKind.Explicit, Size = 52)]
    private struct WinFile
    {
        [FieldOffset(0)] internal FileAttributes Attributes;
        [FieldOffset(20)] internal long Modified;
        [FieldOffset(28)] internal uint Volume;
        [FieldOffset(40)] internal uint Links;
        [FieldOffset(44)] internal uint High;
        [FieldOffset(48)] internal uint Low;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct FileSizes
    {
        [FieldOffset(0)] internal long Allocation;
        [FieldOffset(8)] internal long Length;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxFile
    {
        [FieldOffset(0)] internal uint Mask;
        [FieldOffset(16)] internal uint Links;
        [FieldOffset(28)] internal ushort Mode;
        [FieldOffset(32)] internal ulong Inode;
        [FieldOffset(40)] internal long Size;
        [FieldOffset(48)] internal long Blocks;
        [FieldOffset(112)] internal long Modified;
        [FieldOffset(120)] internal uint ModifiedNanoseconds;
        [FieldOffset(144)] internal ulong MountId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct MacFile
    {
        [FieldOffset(0)] internal uint Device;
        [FieldOffset(4)] internal ushort Mode;
        [FieldOffset(6)] internal ushort Links;
        [FieldOffset(8)] internal ulong Inode;
        [FieldOffset(48)] internal long Modified;
        [FieldOffset(56)] internal uint ModifiedNanoseconds;
        [FieldOffset(96)] internal long Size;
        [FieldOffset(104)] internal long Blocks;
    }

    [StructLayout(LayoutKind.Explicit, Size = 2168)]
    private struct MacFs
    {
        [FieldOffset(64)] internal uint Flags;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint QueryDosDeviceW(string drive, [Out] char[] target, uint capacity);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out WinFile file);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out FileSizes sizes, uint length);

    [DllImport("libc", EntryPoint = "open", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int Open(string path, int flags);

    [DllImport("libc", EntryPoint = "statx", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int Statx(int fd, string path, int flags, uint mask, out LinuxFile file);

    [DllImport("libc", EntryPoint = "statx", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int StatxHandle(SafeFileHandle fd, string path, int flags, uint mask, out LinuxFile file);

    // Darwin uses the unsuffixed ABI when 64-bit inodes are the only supported layout.
    private static bool DarwinArm => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    private static int DarwinFstat(SafeFileHandle fd, out MacFile file) =>
        DarwinArm ? DarwinArmFstat(fd, out file) : DarwinIntelFstat(fd, out file);

    private static int DarwinStat(string path, out MacFile file) =>
        DarwinArm ? DarwinArmStat(path, out file) : DarwinIntelStat(path, out file);

    private static int DarwinFs(string path, out MacFs fs) =>
        DarwinArm ? DarwinArmFs(path, out fs) : DarwinIntelFs(path, out fs);

    [DllImport("libSystem.dylib", EntryPoint = "fstat")]
    private static extern int DarwinArmFstat(SafeFileHandle fd, out MacFile file);

    [DllImport("libSystem.dylib", EntryPoint = "lstat", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int DarwinArmStat(string path, out MacFile file);

    [DllImport("libSystem.dylib", EntryPoint = "statfs", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int DarwinArmFs(string path, out MacFs fs);

    [DllImport("libSystem.dylib", EntryPoint = "fstat$INODE64")]
    private static extern int DarwinIntelFstat(SafeFileHandle fd, out MacFile file);

    [DllImport("libSystem.dylib", EntryPoint = "lstat$INODE64", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int DarwinIntelStat(string path, out MacFile file);

    [DllImport("libSystem.dylib", EntryPoint = "statfs$INODE64", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int DarwinIntelFs(string path, out MacFs fs);
}
