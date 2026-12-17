using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using FaultWitness.Core;
using FaultWitness.Platform.Disk;

namespace FaultWitness.Platform;

public sealed record ReportLimits(long FileBytes = 64 * 1024 * 1024, long WerBytes = 1024 * 1024,
    int WerLines = 2000, int LineCharacters = 8192, int Entries = 8,
    long EntryBytes = 8 * 1024 * 1024, long ExpandedBytes = 16 * 1024 * 1024, int Events = 20000);

public static class ReportReader
{
    private static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = 32 };

    public static bool IsLocalFile(FileInfo file, long maxBytes)
    {
        try
        {
            var path = LocalPath(file);
            using var guard = new DiskMetadata.DirectoryGuard(Path.GetDirectoryName(path)!);
            _ = CheckFile(path, maxBytes, guard.Key);
            return true;
        }
        catch (Exception error) when (DiskMetadata.Expected(error) || error is InvalidDataException) { return false; }
    }

    internal static string LocalPath(FileSystemInfo file)
    {
        var path = file.FullName;
        // The system's standard /tmp and /var aliases point into /private on macOS.
        // Resolve only these exact system mappings, then validate every component of the physical path.
        if (OperatingSystem.IsMacOS() &&
            (path.StartsWith("/tmp/", StringComparison.Ordinal) || path.StartsWith("/var/", StringComparison.Ordinal)))
        {
            var alias = path[..4];
            var target = new DirectoryInfo(alias).LinkTarget;
            if (target is not null)
            {
                if (Path.GetFullPath(target, "/") != "/private" + alias) throw new InvalidDataException("Unsafe input.");
                return "/private" + path;
            }
        }
        return path;
    }

    private static DiskEntry CheckFile(string path, long maxBytes, FileKey parent)
    {
        var entry = DiskMetadata.Read(path);
        if (entry.Directory || entry.Key.Volume != parent.Volume || entry.Links != 1 || entry.Length > maxBytes)
            throw new InvalidDataException("Unsafe input.");
        return entry;
    }

    public static async Task<ImportResult> ImportAsync(string path, CancellationToken token)
    {
        try
        {
            var records = await ReadAsync(path, new ReportLimits(), token).ConfigureAwait(false);
            return new(new EventBatch(records, [new(SourceType.Imported, CoverageState.Partial,
                records.Count == 0 ? null : records.Min(e => e.TimestampUtc),
                records.Count == 0 ? null : records.Max(e => e.TimestampUtc), "coverage.import_sample")]), []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or
            InvalidOperationException or JsonException or OverflowException or FormatException or NotSupportedException)
        {
            var denied = ex is UnauthorizedAccessException;
            return new(new EventBatch([], [new(SourceType.Imported, denied ? CoverageState.AccessDenied : CoverageState.Unavailable,
                null, null, denied ? "coverage.import_access_denied" : "coverage.import_unavailable")]), ["ImportRejected"]);
        }
    }

    public static async Task<List<NormalizedEvent>> ReadAsync(string path, ReportLimits limits, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        return await ReadVerifiedAsync(file, limits.FileBytes, (source, cancellation) =>
            file.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                ? ReadBundleAsync(source, limits, cancellation)
                : ReadRecordsAsync(source, limits, cancellation), token).ConfigureAwait(false);
    }

    internal static async Task<T> ReadVerifiedAsync<T>(FileInfo file, long maximumBytes,
        Func<FileStream, CancellationToken, Task<T>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var local = LocalPath(file);
            var directory = Path.GetDirectoryName(local) ?? throw new InvalidDataException("Unsafe input.");
            using var guard = new DiskMetadata.DirectoryGuard(directory);
            var expected = CheckFile(local, maximumBytes, guard.Key);
            using var handle = DiskMetadata.OpenVerifiedRead(local, expected);
            await using var source = new FileStream(handle, FileAccess.Read);
            var result = await read(source, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            using var verified = new DiskMetadata.DirectoryGuard(directory);
            if (verified.Key != guard.Key || DiskMetadata.InspectRead(handle) != expected ||
                DiskMetadata.Read(local) != expected) throw new InvalidDataException("Input changed.");
            return result;
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            throw new InvalidDataException("File verification unavailable.");
        }
    }

    // Validate the actual central records before ZipArchive allocates objects for every entry.
    // These small, single-disk bundles need neither spanning nor ZIP64 directory counts.
    private const int FooterSize = 22;
    private const int HeaderSize = 46;
    // At most the two allowed names, each with a 16-bit extra-field and comment length.
    private const int IndexWindow = FooterSize + ushort.MaxValue + 2 * (HeaderSize + 18 + 2 * ushort.MaxValue);

    internal static void CheckBundleIndex(ReadOnlySpan<byte> data, int maxEntries, long prefix = 0)
    {
        var footerOffset = data.LastIndexOf("PK\u0005\u0006"u8);
        if (footerOffset < 0 || data.Length - footerOffset < FooterSize) throw new InvalidDataException("Missing directory.");
        var footer = data[footerOffset..];
        var count = BinaryPrimitives.ReadUInt16LittleEndian(footer[10..]);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(footer[12..]);
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(footer[16..]);
        if (count == 0 || count > maxEntries || count > 2 || BinaryPrimitives.ReadUInt32LittleEndian(footer[4..]) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(footer[8..]) != count ||
            footer.Length != FooterSize + BinaryPrimitives.ReadUInt16LittleEndian(footer[20..]) ||
            offset < prefix || (long)offset + size != prefix + footerOffset)
            throw new InvalidDataException("Invalid directory bounds.");
        var index = data.Slice((int)(offset - prefix), (int)size);
        for (var i = 0; i < count; i++)
        {
            if (index.Length < HeaderSize || !index.StartsWith("PK\u0001\u0002"u8))
                throw new InvalidDataException("Invalid directory entry.");
            var length = HeaderSize + BinaryPrimitives.ReadUInt16LittleEndian(index[28..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(index[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(index[32..]);
            if (length > index.Length) throw new InvalidDataException("Invalid directory length.");
            index = index[length..];
        }
        if (!index.IsEmpty) throw new InvalidDataException("Unexpected directory entries.");
    }

    private static async Task<List<NormalizedEvent>> ReadBundleAsync(FileStream source, ReportLimits limits, CancellationToken cancellationToken)
    {
        // Keep the index checked above and the index parsed by ZipArchive in the same bounded snapshot.
        var length = source.Length;
        if (length > limits.FileBytes || length > Array.MaxLength) throw new InvalidDataException("Archive too large.");
        var tail = new byte[(int)Math.Min(length, IndexWindow)];
        var prefix = (int)length - tail.Length;
        source.Position = prefix;
        await source.ReadExactlyAsync(tail, cancellationToken).ConfigureAwait(false);
        CheckBundleIndex(tail, limits.Entries, prefix);
        var data = tail;
        if (prefix != 0)
        {
            data = new byte[(int)length];
            tail.CopyTo(data, prefix);
            source.Position = 0;
            await source.ReadExactlyAsync(data.AsMemory(0, prefix), cancellationToken).ConfigureAwait(false);
        }
        using var snapshot = new MemoryStream(data, writable: false);
        using var archive = new ZipArchive(snapshot, ZipArchiveMode.Read);
        if (archive.Entries.Count > limits.Entries) throw new InvalidDataException("Too many entries.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        ZipArchiveEntry? eventsEntry = null;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Exact allowlist also rejects UNC, drive-relative paths, nested ZIPs and both slash styles.
            if (entry.FullName is not "events.json" and not "support-summary.md" || !names.Add(entry.FullName) ||
                entry.Length > limits.EntryBytes) throw new InvalidDataException("Unsafe archive entry.");
            expanded = checked(expanded + entry.Length);
            if (expanded > limits.ExpandedBytes) throw new InvalidDataException("Expansion limit exceeded.");
            if (entry.FullName == "events.json") eventsEntry = entry;
        }
        if (eventsEntry is null) throw new InvalidDataException("Missing events.");
        await using var stream = eventsEntry.Open();
        return await ReadRecordsAsync(stream, limits, cancellationToken, eventsEntry.Length).ConfigureAwait(false);
    }

    private static async Task<List<NormalizedEvent>> ReadRecordsAsync(Stream stream, ReportLimits limits, CancellationToken cancellationToken,
        long? expectedLength = null)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > limits.EntryBytes || buffer.Length + read > expectedLength)
                throw new InvalidDataException("Actual expansion limit exceeded.");
            buffer.Write(chunk, 0, read);
        }
        if (expectedLength.HasValue && expectedLength.Value != buffer.Length) throw new InvalidDataException("Truncated entry.");
        buffer.Position = 0;
        using var document = await JsonDocument.ParseAsync(buffer, new JsonDocumentOptions { MaxDepth = 32 }, cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        var events = new List<NormalizedEvent>();
        if (root.ValueKind == JsonValueKind.Array)
        {
            if (root.GetArrayLength() > limits.Events) throw new InvalidDataException("Record limit exceeded.");
            events = root.Deserialize<List<NormalizedEvent>>(JsonOptions) ?? throw new InvalidDataException("Invalid event array.");
        }
        else
        {
            // Only observations are imported. Never accept classifications or actions from the report.
            if (!root.TryGetProperty("ProductVersion", out _) || !root.TryGetProperty("Incidents", out var incidents) ||
                incidents.GetArrayLength() > limits.Events) throw new InvalidDataException("Invalid report.");
            var legacy = !root.TryGetProperty("SchemaVersion", out var schema);
            if (!legacy && schema.GetInt32() != 2) throw new InvalidDataException("Unsupported report schema.");
            var observed = new Dictionary<Guid, string>();
            foreach (var incident in incidents.EnumerateArray())
            {
                if (!incident.TryGetProperty("Events", out var records)) throw new InvalidDataException("Missing observations.");
                foreach (var record in records.EnumerateArray())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (events.Count >= limits.Events) throw new InvalidDataException("Record limit exceeded.");
                    var item = record.Deserialize<NormalizedEvent>(JsonOptions) ?? throw new InvalidDataException("Missing event.");
                    if (legacy)
                    {
                        // The original JSON omitted origin, platform and ID. Never infer them from the host.
                        item = item with { Id = Guid.NewGuid(), SourceType = SourceType.Imported, Platform = "Unknown" };
                    }
                    else if (!observed.TryAdd(item.Id, record.GetRawText()))
                    {
                        if (observed[item.Id] != record.GetRawText()) throw new InvalidDataException("Conflicting records.");
                        continue;
                    }
                    events.Add(item);
                }
            }
        }
        if (events.Count > limits.Events) throw new InvalidDataException("Record limit exceeded.");
        var ids = new HashSet<Guid>();
        foreach (var item in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item is null || item.Id == Guid.Empty || !ids.Add(item.Id) || item.Fields is null ||
                item.Fields.Count > 256 || item.Fields.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != item.Fields.Count ||
                new[] { item.Channel, item.Platform, item.SourceReference, item.Process, item.Device, item.Module, item.Provider }
                    .Any(value => value is not null && (value.Length > limits.LineCharacters || value.Any(char.IsControl))) ||
                item.RawData?.Length > limits.WerBytes || string.IsNullOrWhiteSpace(item.Platform) || string.IsNullOrWhiteSpace(item.Provider) ||
                string.IsNullOrWhiteSpace(item.SourceReference) || item.TimestampUtc == default ||
                item.TimestampUtc.Offset != TimeSpan.Zero || !Enum.IsDefined(item.SourceType) ||
                !Enum.IsDefined(item.Severity) || item.EventId < 0 ||
                item.Fields.Any(pair => pair.Key.Length > 256 || pair.Value is null || pair.Value.Length > limits.LineCharacters))
                throw new InvalidDataException("Invalid normalized event.");
        }
        return events.Select(static item => item with { RawData = null, SourceReference = $"bundle:{item.Id:N}" }).ToList();
    }
}
