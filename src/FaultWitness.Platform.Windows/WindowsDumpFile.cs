using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FaultWitness.Core;
using Microsoft.Win32.SafeHandles;

namespace FaultWitness.Platform.Windows;

/// <summary>Validates the opened Windows file object before any payload is read.</summary>
internal static class WindowsDumpFile
{
    private const uint ReadAttributes = 0x80;
    private const uint ListDirectory = 1;
    private const uint GenericRead = 0x80000000;
    private const uint ShareRead = 1;
    private const uint OpenExisting = 3;
    private const uint Overlapped = 0x40000000;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const string ExtendedPath = @"\\?\";
    private static readonly byte[] ProcessKey = RandomNumberGenerator.GetBytes(32);

    internal static bool IsUnredirectedFixedPath(string path, CancellationToken token) =>
        IsUnredirectedLocalPath(path, allowRemovable: false, token);

    private static bool IsUnredirectedLocalPath(string path, bool allowRemovable, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.AsSpan(2).Contains(':')) return false;
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var type = new DriveInfo(root).DriveType;
        if (type != DriveType.Fixed && !(allowRemovable && type == DriveType.Removable)) return false;
        var current = root;
        foreach (var segment in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            token.ThrowIfCancellationRequested();
            current = Path.Combine(current, segment);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
        }
        return true;
    }

    internal static (Guid Id, DateTime WriteUtc)? Discover(string path, DumpOrigin origin, CancellationToken token)
    {
        if (!IsUnredirectedFixedPath(path, token)) return null;
        using var handle = OpenHandle(path, ReadAttributes);
        var information = ReadInformation(handle, path, token);
        if (information is null) return null;
        var value = information.Value;
        return (Fingerprint(path, origin, value), DateTime.FromFileTimeUtc(value.WriteTime));
    }

    internal static FileStream? Open(DumpArtifact artifact, CancellationToken token) =>
        OpenVerified(artifact.Path, artifact.Origin, artifact.Id, token, out _);

    internal static FileStream? OpenReport(string path, CancellationToken token, out FileObservation observation, bool allowRemovable = false) =>
        OpenVerified(path, null, null, token, out observation, allowRemovable);

    private static FileStream? OpenVerified(string path, DumpOrigin? origin, Guid? expectedId, CancellationToken token,
        out FileObservation observation, bool allowRemovable = false)
    {
        observation = default;
        if (!IsUnredirectedLocalPath(path, allowRemovable, token)) return null;
        SafeFileHandle? handle = OpenHandle(path, GenericRead, Overlapped);
        try
        {
            if (ReadInformation(handle, path, token) is not { } information) return null;
            var actualId = Fingerprint(path, origin, information);
            if (expectedId is { } id && actualId != id) return null;
            observation = new(actualId, DateTime.FromFileTimeUtc(information.WriteTime));
            var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1, isAsync: true);
            handle = null;
            return stream;
        }
        finally { handle?.Dispose(); }
    }

    internal static bool StillMatches(FileStream stream, DumpArtifact artifact, CancellationToken token) =>
        StillMatches(stream, artifact.Path, artifact.Origin, artifact.Id, token);

    internal static bool ReportStillMatches(FileStream stream, string path, FileObservation observation, CancellationToken token,
        bool allowRemovable = false) =>
        StillMatches(stream, path, null, observation.Id, token, allowRemovable);

    private static bool StillMatches(FileStream stream, string path, DumpOrigin? origin, Guid id, CancellationToken token,
        bool allowRemovable = false)
    {
        if (!IsUnredirectedLocalPath(path, allowRemovable, token) || !Matches(stream.SafeFileHandle)) return false;
        using var current = OpenHandle(path, ReadAttributes);
        return Matches(current);

        bool Matches(SafeFileHandle handle) => ReadInformation(handle, path, token) is { } information &&
            Fingerprint(path, origin, information) == id;
    }

    internal readonly record struct FileObservation(Guid Id, DateTime WriteUtc);

    /// <summary>Keeps the canonical parent path in place for Windows APIs that reopen a file by name.</summary>
    internal sealed class ImportDirectoryGuard : IDisposable
    {
        private readonly Stack<SafeFileHandle> directories = new();

        internal ImportDirectoryGuard(string path, CancellationToken token)
        {
            if (!IsUnredirectedLocalPath(path, allowRemovable: true, token)) throw new InvalidDataException();
            var parent = Path.GetDirectoryName(path)!;
            var root = Path.GetPathRoot(parent)!;
            var current = root;
            try
            {
                foreach (var segment in parent[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    current = Path.Combine(current, segment);
                    token.ThrowIfCancellationRequested();
#pragma warning disable CA2000 // The guard owns its handles, including when construction fails.
                    directories.Push(OpenHandle(current, ReadAttributes | ListDirectory, BackupSemantics));
#pragma warning restore CA2000
                    if (ReadInformation(directories.Peek(), current, token, directory: true) is null)
                        throw new InvalidDataException();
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
            while (directories.TryPop(out var handle)) handle.Dispose();
        }
    }

    private static SafeFileHandle OpenHandle(string path, uint access, uint flags = 0)
    {
        var handle = CreateFile(ExtendedPath + Path.GetFullPath(path), access, ShareRead, IntPtr.Zero,
            OpenExisting, flags | OpenReparsePoint, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw error switch
        {
            2 => new FileNotFoundException(),
            3 => new DirectoryNotFoundException(),
            5 => new UnauthorizedAccessException(),
            _ => new IOException("Windows could not open the diagnostic file.")
        };
    }

    private static FileInformation? ReadInformation(SafeFileHandle handle, string path, CancellationToken token, bool directory = false)
    {
        token.ThrowIfCancellationRequested();
        if (!GetFileInformationByHandle(handle, out var information) ||
            ((FileAttributes)information.Attributes & FileAttributes.ReparsePoint) != 0 ||
            (((FileAttributes)information.Attributes & FileAttributes.Directory) != 0) != directory ||
            !directory && information.Links != 1 || information.IndexHigh == 0 && information.IndexLow == 0)
            return null;

        var expected = ExtendedPath + Path.GetFullPath(path);
        var buffer = new char[expected.Length + 1];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        return length > 0 && length < buffer.Length && expected.AsSpan().Equals(buffer.AsSpan(0, (int)length), StringComparison.OrdinalIgnoreCase)
            ? information : null;
    }

    private static Guid Fingerprint(string path, DumpOrigin? origin, FileInformation information)
    {
        var name = Encoding.Unicode.GetBytes(Path.GetFullPath(path).ToUpperInvariant());
        var data = new byte[40 + name.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(data, information.VolumeSerial);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), information.IndexHigh);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), information.IndexLow);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), information.SizeHigh);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16), information.SizeLow);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(20), information.CreationTime);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(28), information.WriteTime);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(36), origin is { } dump ? (int)dump : -1);
        name.CopyTo(data.AsSpan(40));
        var digest = HMACSHA256.HashData(ProcessKey, data);
        return new Guid(digest.AsSpan(0, 16));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        public readonly long CreationTime => ((long)CreatedHigh << 32) | CreatedLow;
        public readonly long WriteTime => ((long)WriteHigh << 32) | WriteLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] path, uint length, uint flags);
}
