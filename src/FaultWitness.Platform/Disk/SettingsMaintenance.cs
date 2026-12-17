using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FaultWitness.Platform.Disk;

/// <summary>One opt-in operation. A parked settings copy remains discoverable across restarts.</summary>
public sealed class SettingsMaintenance
{
    public const string Temporary = "settings.json.tmp";
    private const string Suffix = ".faultwitness-parked";
    public const string Parked = Temporary + Suffix;
    private readonly string original;
    private readonly string directory;
    private readonly Predicate<byte[]> validSettings;
    private readonly DiskEntry identity;
    private readonly FileKey parent;
    private readonly byte[] digest;

    public bool Restore { get; }
    public string Name => Restore ? original + Suffix : original;
    public string Destination => Restore ? original : original + Suffix;
    public long Size => identity.Length;
    public static bool CanRename => OperatingSystem.IsWindows();

    private SettingsMaintenance(string path, Predicate<byte[]> validator, bool restore, string originalName, DiskEntry file, FileKey folder, byte[] bytes)
    {
        directory = path;
        original = originalName;
        validSettings = validator;
        Restore = restore;
        identity = file;
        parent = folder;
        digest = Fingerprint(parent, identity, bytes);
    }

    // Bind recovery to the same folder and file, even when a replacement has the same size, date or content.
    private byte[] Fingerprint(FileKey parent, DiskEntry file, byte[] bytes)
    {
        Span<byte> material = stackalloc byte[64];
        BinaryPrimitives.WriteUInt64LittleEndian(material, parent.Volume);
        BinaryPrimitives.WriteUInt64LittleEndian(material[8..], parent.Id);
        BinaryPrimitives.WriteUInt64LittleEndian(material[16..], file.Key.Id);
        BinaryPrimitives.WriteInt64LittleEndian(material[24..], file.Modified);
        SHA256.HashData(bytes, material[32..]);
        // Preserve the fingerprint of legacy copies. Bind a generated name to its original spelling.
        if (original == Temporary) return SHA256.HashData(material);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(material);
        hash.AppendData(Encoding.ASCII.GetBytes(original));
        return hash.GetHashAndReset();
    }

    public static SettingsMaintenance? Preview(string directory, Predicate<byte[]> validator)
    {
        ArgumentNullException.ThrowIfNull(validator);
        try
        {
            if (Path.GetPathRoot(directory) == directory) return null;
            using var guard = new DiskMetadata.DirectoryGuard(directory);
            var folder = guard.Key;
            var names = GetNames(directory);
            // Recovery always takes priority. Never park another copy over an unresolved operation.
            if (names.ParkedName is { } parked) return Inspect(parked, true);
            foreach (var name in names.TemporaryNames.Order(StringComparer.Ordinal).Take(64))
            {
                var match = Inspect(name, false);
                if (match is not null) return match;
            }
            return null;

            SettingsMaintenance? Inspect(string name, bool restore)
            {
                var source = Path.Combine(directory, restore ? name + Suffix : name);
                var file = DiskMetadata.Read(source);
                var active = Path.Combine(directory, "settings.json");
                var current = DiskMetadata.Read(active);
                if (!Eligible(file, folder) || !Eligible(current, folder)) return null;

                var modified = OperatingSystem.IsWindows()
                    ? DateTimeOffset.FromFileTime(file.Modified)
                    : DateTimeOffset.FromUnixTimeSeconds(file.Modified);
                if (!restore && DateTimeOffset.UtcNow - modified < TimeSpan.FromDays(7)) return null;
                using var input = OpenPreview(source);
                using var settings = OpenPreview(active);
                if (OperatingSystem.IsWindows() &&
                    (DiskMetadata.Inspect(input) != file || DiskMetadata.Inspect(settings) != current)) return null;
                var bytes = Read(input, file);
                var saved = Read(settings, current);
                if (!validator(bytes) || !validator(saved) || (!restore && !bytes.SequenceEqual(saved))) return null;
                var operation = new SettingsMaintenance(directory, validator, restore, name, file, folder, bytes);
                if (restore && !MaintenanceJournal.MatchesParkedCopy(MaintenanceJournal.Read(directory), file.Length, operation.digest))
                    return null;
                return operation;
            }
        }
        catch (Exception error) when (DiskMetadata.Expected(error)) { return null; }
    }

    private static (string? ParkedName, List<string> TemporaryNames) GetNames(string directory)
    {
        string? parked = null;
        var temporary = new List<string>();
        var visited = 0;
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (++visited > ProfileFootprint.EntryLimit) throw new IOException();
            var name = Path.GetFileName(entry);
            if (ProfileFootprint.IsTemporary(name)) temporary.Add(name);
            else if (name.EndsWith(Suffix, StringComparison.Ordinal) && ProfileFootprint.IsTemporary(name[..^Suffix.Length]))
            {
                if (parked is not null) throw new IOException();
                parked = name[..^Suffix.Length];
            }
        }
        return (parked, temporary);
    }

    internal static bool HasParkedCopy(string directory) => GetNames(directory).ParkedName is not null;

    private static SafeFileHandle OpenPreview(string path)
    {
        if (OperatingSystem.IsWindows()) return DiskMetadata.OpenWindows(path, 0x80000000, 1);
        // O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC. Do not follow a replacement link or wait on a FIFO.
        var flags = OperatingSystem.IsLinux() ? 0xA0800 : 0x1000104;
        var descriptor = Open(path, flags);
        if (descriptor < 0) throw new IOException();
        return new SafeFileHandle(descriptor, true);
    }

    [DllImport("libc", EntryPoint = "open", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int Open(string path, int flags);

    private static bool Eligible(DiskEntry file, FileKey folder) =>
        !file.Directory && file.Key.Volume == folder.Volume && file.Links == 1 && file.Length is > 0 and <= 4096;

    private static byte[] Read(SafeFileHandle handle, DiskEntry file)
    {
        var bytes = new byte[file.Length];
        if (RandomAccess.GetLength(handle) != bytes.Length || RandomAccess.Read(handle, bytes, 0) != bytes.Length)
            throw new IOException();
        return bytes;
    }

    public bool TryApply()
    {
        if (!CanRename) return false;
        try
        {
            var path = directory;
            using var guard = new DiskMetadata.DirectoryGuard(path);
            if (guard.Key != parent || Path.GetPathRoot(path) == path) return false;

            using var current = DiskMetadata.OpenWindows(Path.Combine(path, "settings.json"), 0x80000000, 1);
            var active = DiskMetadata.Inspect(current);
            if (!Eligible(active, parent)) return false;
            var saved = Read(current, active);
            // GENERIC_READ | DELETE, no sharing. Rename this exact handle, never reopen the source by name.
            using var input = DiskMetadata.OpenWindows(Path.Combine(path, Name), 0x80010000, 0);
            if (DiskMetadata.Inspect(input) != identity) return false;
            var bytes = Read(input, identity);
            if (!digest.SequenceEqual(Fingerprint(parent, identity, bytes)) || !validSettings(bytes) || !validSettings(saved)
                || (!Restore && !saved.SequenceEqual(bytes))) return false;

            var target = Path.Combine(path, Destination);
            var name = Encoding.Unicode.GetBytes(target);
            // FILE_RENAME_INFO, ReplaceIfExists = FALSE, RootDirectory = NULL.
            int offset = 2 * IntPtr.Size;
            var buffer = new byte[offset + 4 + name.Length + 2];
            BitConverter.TryWriteBytes(buffer.AsSpan(offset), name.Length);
            name.CopyTo(buffer, offset + 4);
            using var journal = MaintenanceJournal.Begin(path, parent, Restore, Size, digest);
            var moved = SetFileInformationByHandle(input, 3, buffer, (uint)buffer.Length);
            try
            {
                MaintenanceJournal.Append(journal, parent, Restore, Size, digest,
                    moved ? MaintenanceOutcome.Completed : MaintenanceOutcome.Blocked);
            }
            catch (Exception error) when (DiskMetadata.Expected(error))
            {
                // A durable pending record remains. Never report that a completed rename was rolled back.
            }
            return moved;
        }
        catch (Exception error) when (DiskMetadata.Expected(error)) { return false; }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] buffer, uint size);
}
