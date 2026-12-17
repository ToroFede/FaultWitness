using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FaultWitness.Core;

namespace FaultWitness.Platform;

/// <summary>Reads allowlisted record metadata only. Never resolves a path supplied in a report.</summary>
public static class PortableCrashReader
{
    internal const string MessageId = "fc2e22bc6ee647b6b90729ab34a250b1";
    internal const int MaximumBytes = 8 * 1024 * 1024;
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 48 };

    public static Task<ImportResult> ImportAsync(string path, CancellationToken token) => Task.Run(async () =>
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".ips" or ".jsonl")) throw new InvalidDataException();
            var bytes = await ReadFileAsync(new(path), MaximumBytes, timeout.Token).ConfigureAwait(false);
            IReadOnlyList<NormalizedEvent> records = extension == ".ips"
                ? [ReadIps(bytes)]
                : ReadJournal(bytes, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            return new ImportResult(new EventBatch(records, [new(SourceType.Imported, CoverageState.Partial,
                records.Min(item => item.TimestampUtc), records.Max(item => item.TimestampUtc), "coverage.import_sample")]), []);
        }
        catch (Exception exception) when (IsInputError(exception) || exception is OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            var denied = exception is UnauthorizedAccessException;
            return new ImportResult(new EventBatch([], [new(SourceType.Imported,
                denied ? CoverageState.AccessDenied : CoverageState.Unavailable, null, null,
                denied ? "coverage.import_access_denied" : "coverage.import_unavailable")]),
                ["ImportRejected"]);
        }
    }, token);

    internal static bool IsInputError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or JsonException or ArgumentException or NotSupportedException or InvalidOperationException;

    internal static Task<byte[]> ReadFileAsync(FileInfo file, long remaining, CancellationToken token) =>
        ReportReader.ReadVerifiedAsync(file, Math.Min(remaining, MaximumBytes), async (stream, cancellation) =>
        {
            var length = stream.Length;
            if (length is <= 0 or > MaximumBytes || length > remaining) throw new InvalidDataException();
            var bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, cancellation).ConfigureAwait(false);
            return bytes;
        }, token);

    // Apple crash .ips files consist of one metadata line followed by the report object.
    // https://developer.apple.com/documentation/xcode/interpreting-the-json-format-of-a-crash-report
    internal static NormalizedEvent ReadIps(ReadOnlyMemory<byte> bytes)
    {
        var newline = bytes.Span.IndexOf((byte)'\n');
        if (newline is < 1 or > 65536) throw new InvalidDataException();
        using var metadata = JsonDocument.Parse(bytes[..newline], Options);
        if (Text(metadata.RootElement, "bug_type") != "309") throw new InvalidDataException();
        using var report = JsonDocument.Parse(bytes[(newline + 1)..], Options);
        var body = report.RootElement;
        var process = ProcessName(Text(body, "procName"));
        var pid = Number(Text(body, "pid"));
        var exception = body.TryGetProperty("exception", out var value) ? Text(value, "type") : "";
        if (!exception.StartsWith("EXC_", StringComparison.Ordinal) || exception.Length is <= 4 or > 64 ||
            !exception.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_') ||
            exception is "EXC_CORPSE_NOTIFY" ||
            body.TryGetProperty("isNonFatal", out var nonFatal) && nonFatal.ToString() is not ("0" or "False") ||
            body.TryGetProperty("isSimulated", out var simulated) && simulated.ToString() is not ("0" or "False"))
            throw new InvalidDataException();

        var time = Text(body, "captureTime");
        if (time.Length > 5 && time[^5] is '+' or '-') time = time.Insert(time.Length - 2, ":");
        if (!DateTimeOffset.TryParseExact(time, ["yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", "yyyy-MM-dd HH:mm:ss zzz"],
            CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var timestamp)) throw new InvalidDataException();
        var incident = Text(body, "incident");
        var headerIncident = Text(metadata.RootElement, "incident_id");
        if (incident.Length > 0 && headerIncident.Length > 0 && !incident.Equals(headerIncident, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        var id = Fingerprint("ips", incident.Length > 0 ? incident : headerIncident, timestamp, pid, process, exception);
        return new(id, SourceType.EventLog, "macOS", timestamp, "DiagnosticReports", "com.apple.DiagnosticReports", 309,
            null, IncidentSeverity.Medium, process, pid, null, null, new Dictionary<string, string>
            {
                ["ExceptionCode"] = exception, ["Format"] = "ips"
            }, $"DiagnosticReports/309/{id:N}");
    }

    internal static List<NormalizedEvent> ReadJournal(ReadOnlyMemory<byte> bytes, CancellationToken token, bool live = false)
    {
        var events = new Dictionary<Guid, NormalizedEvent>();
        var lines = 0;
        while (!bytes.IsEmpty)
        {
            token.ThrowIfCancellationRequested();
            var end = bytes.Span.IndexOf((byte)'\n');
            var line = end < 0 ? bytes : bytes[..end];
            bytes = end < 0 ? default : bytes[(end + 1)..];
            if (line.Length > 65536 || ++lines > 4096) throw new InvalidDataException();
            try
            {
                using var document = JsonDocument.Parse(line, Options);
                var row = document.RootElement;
                if (Text(row, "MESSAGE_ID") != MessageId ||
                    Text(row, "_EXE") is not ("/usr/lib/systemd/systemd-coredump" or "/lib/systemd/systemd-coredump"))
                    continue;
                var item = ReadCore(row);
                events.TryAdd(item.Id, item);
            }
            catch (Exception exception) when (live && IsInputError(exception))
            {
                // An incomplete journal entry must not hide independent, valid records in the same scan.
            }
        }
        if (events.Count == 0) throw new InvalidDataException();
        return [.. events.Values];
    }

    // https://www.freedesktop.org/software/systemd/man/latest/systemd-coredump.html
    // _PID and _EXE describe the logging service. Only COREDUMP_* identifies the crashed process.
    private static NormalizedEvent ReadCore(JsonElement row)
    {
        var signal = Number(Text(row, "COREDUMP_SIGNAL"));
        if (signal > 64) throw new InvalidDataException();
        var pid = Number(Text(row, "COREDUMP_PID"));
        var path = Text(row, "COREDUMP_EXE");
        var process = ProcessName(path.Length == 0 ? Text(row, "COREDUMP_COMM") : path[(path.LastIndexOf('/') + 1)..]);
        var micros = Text(row, "COREDUMP_TIMESTAMP");
        // __REALTIME_TIMESTAMP is the journal write time, not necessarily the time of the crash.
        if (!long.TryParse(micros, NumberStyles.None, CultureInfo.InvariantCulture, out var unix) ||
            unix is < 1 or > 253402300799999999) throw new InvalidDataException();
        var timestamp = DateTimeOffset.UnixEpoch.AddTicks(unix * 10);
        var code = signal.ToString(CultureInfo.InvariantCulture);
        var id = Fingerprint("journal", Text(row, "_BOOT_ID"), timestamp, pid, process, code);
        return new(id, SourceType.EventLog, "Linux", timestamp, "journal", "systemd-coredump",
            signal, null, IncidentSeverity.Medium, process, pid, null, null,
            new Dictionary<string, string> { ["ExceptionCode"] = code, ["MessageId"] = MessageId }, $"journal/{id:N}");
    }

    private static string Text(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number
            ? value.ToString() : string.Empty;

    private static string ProcessName(string name) =>
        string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.Any(c => c is '/' or '\\' or '|' ||
            char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format) ? throw new InvalidDataException() : name;

    private static int Number(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number : throw new InvalidDataException();

    private static Guid Fingerprint(string source, string reference, DateTimeOffset time, int pid, string process, string code)
    {
        if (reference.Length > 128 || time.Year is < 1970 or > 9998) throw new InvalidDataException();
        var identity = FormattableString.Invariant($"{source}|{time.UtcTicks}|{pid}|{process}|{code}|{reference}");
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
    }
}
