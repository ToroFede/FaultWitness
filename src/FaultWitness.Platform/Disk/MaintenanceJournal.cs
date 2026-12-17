using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace FaultWitness.Platform.Disk;

public enum MaintenanceOutcome : byte { Pending, Completed, Blocked }

public sealed record MaintenanceRecord(DateTimeOffset Time, bool Restore, long Bytes, MaintenanceOutcome Outcome)
{
    internal byte[] Fingerprint { get; init; } = [];
}

/// <summary>Fixed-size records only. No path, profile identifier, settings, exception, or user-supplied text.</summary>
public static class MaintenanceJournal
{
    internal const string FileName = "faultwitness-maintenance.v1";
    private const int RecordSize = 64;
    private const int MaximumRecords = 1024;
    // Distinguish the old development layout without a fingerprint, even at matching file lengths.
    private static ReadOnlySpan<byte> Magic => "FW-JRN64-1"u8;

    public static IReadOnlyList<MaintenanceRecord> Read(string directory)
    {
        if (!OperatingSystem.IsWindows()) return [];
        try
        {
            using var guard = new DiskMetadata.DirectoryGuard(directory);
            using var handle = DiskMetadata.OpenWindows(Path.Combine(directory, FileName), 0x80000000, 1);
            return Parse(handle, guard.Key);
        }
        catch (Exception error) when (DiskMetadata.Expected(error)) { return []; }
    }

    private static List<MaintenanceRecord> Parse(SafeFileHandle handle, FileKey parent)
    {
        var info = DiskMetadata.Inspect(handle);
        if (info.Directory || info.Links != 1 || info.Key.Volume != parent.Volume || info.Length == 0
            || info.Length % RecordSize != 0 || info.Length > MaximumRecords * RecordSize)
            throw new IOException();
        var bytes = new byte[info.Length];
        if (RandomAccess.Read(handle, bytes, 0) != bytes.Length) throw new IOException();
        var result = new List<MaintenanceRecord>();
        for (var index = 0; index < bytes.Length; index += RecordSize)
        {
            var record = bytes.AsSpan(index, RecordSize);
            var timestamp = BinaryPrimitives.ReadInt64LittleEndian(record[16..]);
            var length = BinaryPrimitives.ReadInt64LittleEndian(record[24..]);
            if (!record.StartsWith(Magic) || record[10] > 1 || record[11] > (byte)MaintenanceOutcome.Blocked ||
                BinaryPrimitives.ReadUInt32LittleEndian(record[12..]) != 0 || length is < 1 or > 4096 ||
                timestamp < 0 || timestamp > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                throw new IOException();
            var entry = new MaintenanceRecord(DateTimeOffset.FromUnixTimeSeconds(timestamp), record[10] == 1,
                length, (MaintenanceOutcome)record[11]) { Fingerprint = record[32..].ToArray() };
            if (entry.Outcome != MaintenanceOutcome.Pending)
            {
                if (result.Count == 0 || result[^1].Outcome != MaintenanceOutcome.Pending ||
                    result[^1].Restore != entry.Restore || result[^1].Bytes != entry.Bytes ||
                    !result[^1].Fingerprint.SequenceEqual(entry.Fingerprint))
                    throw new IOException();
                result.RemoveAt(result.Count - 1);
            }
            result.Add(entry);
        }
        result.Reverse();
        return result;
    }

    internal static bool MatchesParkedCopy(IReadOnlyList<MaintenanceRecord> records, long length, byte[] fingerprint)
    {
        var last = records.FirstOrDefault(entry => entry.Outcome != MaintenanceOutcome.Blocked);
        return last is not null && last.Bytes == length && (!last.Restore || last.Outcome == MaintenanceOutcome.Pending)
            && last.Fingerprint.SequenceEqual(fingerprint);
    }

    internal static SafeFileHandle Begin(string directory, FileKey parent, bool restore, long length, byte[] fingerprint)
    {
        var path = Path.Combine(directory, FileName);
        var create = !File.Exists(path);
        if (create && restore) throw new IOException();
        var handle = DiskMetadata.OpenWindows(path, 0xc0000000, 0, create);
        try
        {
            if (!create)
            {
                var history = Parse(handle, parent);
                // Leave room for an undo after parking, and verify recovery again under an exclusive journal handle.
                if (RandomAccess.GetLength(handle) > (MaximumRecords - (restore ? 2 : 4)) * RecordSize ||
                    (restore && !MatchesParkedCopy(history, length, fingerprint))) throw new IOException();
            }
            // The journal handle serializes decisions across processes using this profile.
            if (!restore && SettingsMaintenance.HasParkedCopy(directory)) throw new IOException();
            Append(handle, parent, restore, length, fingerprint, MaintenanceOutcome.Pending);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static void Append(SafeFileHandle handle, FileKey parent, bool restore, long length, byte[] fingerprint, MaintenanceOutcome outcome)
    {
        var info = DiskMetadata.Inspect(handle);
        if (info.Directory || info.Links != 1 || info.Key.Volume != parent.Volume) throw new IOException();
        Span<byte> record = stackalloc byte[RecordSize];
        record.Clear();
        Magic.CopyTo(record);
        record[10] = restore ? (byte)1 : (byte)0;
        record[11] = (byte)outcome;
        BinaryPrimitives.WriteInt64LittleEndian(record[16..], DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        BinaryPrimitives.WriteInt64LittleEndian(record[24..], length);
        fingerprint.CopyTo(record[32..]);
        RandomAccess.Write(handle, record, info.Length);
        RandomAccess.FlushToDisk(handle);
    }
}
