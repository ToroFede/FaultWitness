using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using FaultWitness.Core;
using FaultWitness.Platform;

namespace FaultWitness.Platform.Windows;

/// <summary>Windows-only collector. Access failures are reported as coverage, never as absence of evidence.</summary>
public sealed class WindowsDiagnosticsProvider : IPlatformDiagnosticsProvider, ISystemInformationProvider, IDiagnosticCapabilityProvider
{
    private static readonly string[] Channels = ["System", "Application"];

    public async Task<EventBatch> ReadAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        if (toUtc > now) toUtc = now; // Future time cannot be examined, even if the query returns successfully.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fromUtc, toUtc);
        var tasks = Channels.Select(channel => ReadEventLogAsync(channel, fromUtc, toUtc, cancellationToken)).Append(ReadWerAsync(fromUtc, toUtc, cancellationToken)).Append(ReadReliabilityAsync(fromUtc, toUtc, cancellationToken)).Append(DiscoverCrashArtifactsAsync(fromUtc, toUtc, cancellationToken));
        var batches = await Task.WhenAll(tasks).ConfigureAwait(false);
        return new EventBatch(batches.SelectMany(static batch => batch.Events), batches.SelectMany(static batch => batch.Coverage));
    }

    public static async Task<EventBatch> ReadTrialLogsAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fromUtc, toUtc);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(toUtc, DateTimeOffset.UtcNow);
        // WER reports can be written after a trial ended. Only the original event
        // time can place a crash inside it, never the file's modification time.
        var batches = await Task.WhenAll(Channels.Select(c => ReadEventLogAsync(c, fromUtc, toUtc, token))
            .Append(ReadWerAsync(fromUtc, toUtc, token))).ConfigureAwait(false);
        return TrialWindow(batches, fromUtc, toUtc);
    }

    internal static EventBatch TrialWindow(IReadOnlyList<EventBatch> batches, DateTimeOffset fromUtc, DateTimeOffset toUtc) =>
        new(batches.SelectMany(b => b.Events)
            .Where(e => e.TimestampUtc > fromUtc && e.TimestampUtc <= toUtc &&
                (e.SourceType != SourceType.Wer || e.Field("TimestampBasis") == "EventTime")), batches.SelectMany(b => b.Coverage));

    public async Task<IReadOnlyDictionary<string, string>> GetInventoryAsync(CancellationToken cancellationToken) =>
        (await new WindowsSystemInventory().GetAsync(cancellationToken).ConfigureAwait(false)).ToSummary();

    public Task<IReadOnlyList<DiagnosticReadinessItem>> GetReadinessAsync(CancellationToken cancellationToken) =>
        new WindowsDiagnosticReadiness().GetAsync(cancellationToken);

    private static Task<EventBatch> ReadEventLogAsync(string channel, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var records = new List<NormalizedEvent>();
        try
        {
            var start = fromUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
            var end = toUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
            var query = new EventLogQuery(channel, PathType.LogName, $"*[System[TimeCreated[@SystemTime >= '{start}' and @SystemTime <= '{end}']]]") { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            for (EventRecord? record = reader.ReadEvent(); record is not null; record = reader.ReadEvent())
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (record)
                {
                    records.Add(NormalizeEventRecord(record, channel));
                }
            }
            using var oldestReader = new EventLogReader(new EventLogQuery(channel, PathType.LogName));
            using var oldest = oldestReader.ReadEvent();
            var retained = oldest?.TimeCreated is { } first && first.ToUniversalTime() <= fromUtc.UtcDateTime;
            var state = retained ? CoverageState.Complete : CoverageState.Partial;
            return new EventBatch(records, [new SourceCoverage(SourceType.EventLog, state, fromUtc, toUtc,
                retained ? "coverage.event_log_complete" : "coverage.event_log_partial", channel)]);
        }
        catch (UnauthorizedAccessException)
        {
            return new EventBatch(records, [new SourceCoverage(SourceType.EventLog, CoverageState.AccessDenied, fromUtc, toUtc, "coverage.event_log_access_denied", channel)]);
        }
        catch (Exception exception) when (exception is EventLogException or InvalidDataException or System.Xml.XmlException or InvalidOperationException)
        {
            return new EventBatch(records, [new SourceCoverage(SourceType.EventLog, CoverageState.Partial, fromUtc, toUtc, "coverage.event_log_partial", channel)]);
        }
    }, cancellationToken);

    internal static NormalizedEvent NormalizeImportedEventRecord(EventRecord record, string sourcePath) => NormalizeEventRecord(record, record.LogName ?? "Imported", $"import:{Path.GetFileName(sourcePath)}:{record.RecordId}", SourceType.Imported);

    private static NormalizedEvent NormalizeEventRecord(EventRecord record, string channel) => NormalizeEventRecord(record, channel, $"{channel}:{record.RecordId?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}", SourceType.EventLog);

    private static NormalizedEvent NormalizeEventRecord(EventRecord record, string channel, string sourceReference, SourceType sourceType)
    {
        var raw = record.ToXml();
        return NormalizeXml(raw, sourceType, sourceReference);
    }

    public static NormalizedEvent NormalizeXml(string raw, SourceType sourceType, string sourceReference)
    {
        if (raw.Length > 1024 * 1024) throw new InvalidDataException("Event XML limit exceeded.");
        using var reader = System.Xml.XmlReader.Create(new StringReader(raw),
            new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 });
        var xml = XDocument.Load(reader);
        var system = xml.Root?.Elements().SingleOrDefault(static element => element.Name.LocalName == "System")
            ?? throw new InvalidDataException("Missing event system fields.");
        string Value(string name) => system.Elements().FirstOrDefault(element => element.Name.LocalName == name)?.Value ?? string.Empty;
        var provider = system.Elements().FirstOrDefault(static element => element.Name.LocalName == "Provider")?.Attribute("Name")?.Value
            ?? throw new InvalidDataException("Missing provider.");
        var channel = Value("Channel");
        var time = system.Elements().FirstOrDefault(static element => element.Name.LocalName == "TimeCreated")?.Attribute("SystemTime")?.Value;
        if (!DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp) ||
            !int.TryParse(Value("EventID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            throw new InvalidDataException("Missing event identity or timestamp.");
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(channel) || id < 0)
            throw new InvalidDataException("Invalid event identity.");
        var fields = ParseEventFields(xml);
        fields["OriginalRecordId"] = Value("EventRecordID");
        fields["OriginalChannel"] = channel;
        var recordId = Guid.NewGuid();
        if (sourceType == SourceType.Imported)
        {
            // System/Computer identifies the origin. EventData may describe a different target.
            fields["Computer"] = Value("Computer").Trim();
            if (fields["Computer"].Length > 0 && fields["OriginalRecordId"].Length > 0)
                recordId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(raw)).AsSpan(0, 16));
        }
        string? process = FirstField(fields, "AppName", "ProcessName");
        string? module = FirstField(fields, "ModuleName", "FaultingModuleName", "FaultModuleName");
        void Alias(string target, params string[] names)
        {
            if (!fields.ContainsKey(target) && FirstField(fields, names) is { } value) fields[target] = value;
        }
        Alias("ReportId", "IntegratorReportId", "ReportIdentifier");
        Alias("AppVersion", "FaultingApplicationVersion");
        Alias("ModuleVersion", "FaultingModuleVersion");
        Alias("AppPath", "FaultingApplicationPath");
        Alias("ProcessCreationTime", "FaultingApplicationStartTime", "AppStartTime");
        var processId = ParseFaultingProcessId(FirstField(fields, "FaultingProcessId", "ProcessId", "PID"));
        if (provider.Equals("Windows Error Reporting", StringComparison.OrdinalIgnoreCase) &&
            channel.Equals("Application", StringComparison.OrdinalIgnoreCase) && id == 1001 &&
            FirstField(fields, "EventName", "EventType")?.ToUpperInvariant() is "APPCRASH" or "BEX" or "BEX64")
        {
            process ??= FirstField(fields, "P1");
            module ??= FirstField(fields, "P4");
            Alias("AppVersion", "P2");
            Alias("ModuleVersion", "P5");
            Alias("ExceptionCode", "P7");
        }
        if (id == 1001 && channel.Equals("System", StringComparison.OrdinalIgnoreCase) &&
            (provider.Equals("Microsoft-Windows-WER-SystemErrorReporting", StringComparison.OrdinalIgnoreCase) ||
             provider.Equals("BugCheck", StringComparison.OrdinalIgnoreCase)))
        {
            var first = FirstField(fields, "param1")?.TrimStart().Split(' ', '(')[0];
            if (first?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true) fields["BugcheckCode"] = first;
            Alias("DumpPath", "param2");
        }
        var version = int.TryParse(Value("Version"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedVersion) ? parsedVersion : (int?)null;
        byte.TryParse(Value("Level"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var level);
        return new NormalizedEvent(recordId, sourceType, "Windows", timestamp.ToUniversalTime(), channel, provider,
            id, version, ToSeverity(level), process, processId, module, FirstField(fields, "DeviceName", "DeviceInstanceId", "Device"),
            fields, sourceReference, raw);
    }

    private static int? ParseFaultingProcessId(string? value)
    {
        if (value is null) return null;
        var hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        return int.TryParse(hex ? value.AsSpan(2) : value.AsSpan(),
            hex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) && pid > 0
            ? pid : null;
    }

    private static Dictionary<string, string> ParseEventFields(XDocument document)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var data in document.Descendants().Where(element => element.Name.LocalName == "Data"))
        {
            var name = data.Attribute("Name")?.Value;
            if (!string.IsNullOrWhiteSpace(name) && !fields.TryAdd(name, data.Value))
                throw new InvalidDataException("Ambiguous duplicate event field.");
        }
        return fields;
    }

    private static string? FirstField(Dictionary<string, string> fields, params string[] names)
    {
        foreach (var name in names) if (fields.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
        return null;
    }

    private static IncidentSeverity ToSeverity(byte? level) => level switch { 1 or 2 => IncidentSeverity.High, 3 => IncidentSeverity.Medium, 4 => IncidentSeverity.Low, _ => IncidentSeverity.Informational };

    private static Task<EventBatch> ReadWerAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var wer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER");
        return ReadWerArchive([Path.Combine(wer, "ReportArchive"), Path.Combine(wer, "ReportQueue")],
            fromUtc, toUtc, cancellationToken);
    }, cancellationToken);

    internal static EventBatch ReadWerArchive(IReadOnlyList<string> roots, DateTimeOffset fromUtc, DateTimeOffset toUtc,
        CancellationToken token, int reportLimit = 512, int entryLimit = 16_384, long bytesRemaining = 32 * 1024 * 1024)
    {
        token.ThrowIfCancellationRequested();
        var events = new List<NormalizedEvent>();
        var pending = new Stack<(string Path, int Depth)>(roots.Reverse().Select(root => (root, 0)));
        var options = new System.IO.EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        var reports = 0;
        var entries = 0;
        var examined = false;
        var accessDenied = false;
        var limits = new ImportLimits();
        bool CanContinue() => reports < reportLimit && entries < entryLimit && bytesRemaining > 0;
        while (pending.TryPop(out var directory) && CanContinue())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!WindowsDumpFile.IsUnredirectedFixedPath(directory.Path, token)) continue;
                foreach (var item in new DirectoryInfo(directory.Path).EnumerateFileSystemInfos("*", options))
                {
                    token.ThrowIfCancellationRequested();
                    if (!CanContinue()) break;
                    entries++;
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if ((item.Attributes & FileAttributes.Directory) != 0)
                    {
                        if (directory.Depth < 4) pending.Push((item.FullName, directory.Depth + 1));
                        continue;
                    }
                    if (!item.Name.Equals("Report.wer", StringComparison.OrdinalIgnoreCase)) continue;
                    reports++;
                    var parsed = ReadLocalWerReport(item.FullName, limits, ref bytesRemaining, token);
                    if (parsed is not null && parsed.TimestampUtc >= fromUtc && parsed.TimestampUtc <= toUtc)
                        events.Add(parsed);
                }
                examined = true;
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
            { accessDenied = true; }
            catch (IOException) { }
        }
        // Retention and a bounded walk never establish absence. Only valid EventTime fields anchor observed dates.
        var observedDates = events.Where(item => item.Field("TimestampBasis") == "EventTime")
            .Select(item => (DateTimeOffset?)item.TimestampUtc).ToArray();
        var state = examined || events.Count > 0 ? CoverageState.Partial : accessDenied ? CoverageState.AccessDenied : CoverageState.Unavailable;
        return new EventBatch(events, [new(SourceType.Wer, state, observedDates.Min(), observedDates.Max(),
            state == CoverageState.Partial ? "coverage.wer_partial" : "coverage.wer_unavailable")]);
    }

    private static NormalizedEvent? ReadLocalWerReport(string path, ImportLimits limits, ref long remaining, CancellationToken token)
    {
        try
        {
            using var input = WindowsDumpFile.OpenReport(path, token, out var observation);
            if (input is null || input.Length > limits.WerBytes) return null;
            if (input.Length > remaining)
            {
                remaining = 0;
                return null;
            }
            remaining -= input.Length;
            var parsed = WerParser.Parse(input, observation.WriteUtc, path, limits, token) with { SourceType = SourceType.Wer };
            return WindowsDumpFile.ReportStillMatches(input, path, observation, token) ? parsed : null;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or
            System.Security.SecurityException or System.Text.DecoderFallbackException or ArgumentOutOfRangeException) { return null; }
    }

    private static Task<EventBatch> ReadReliabilityAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var events = new List<NormalizedEvent>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT TimeGenerated, ProductName, SourceName, EventIdentifier, RecordNumber, Logfile FROM Win32_ReliabilityRecords");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using var ownedItem = item;
                cancellationToken.ThrowIfCancellationRequested();
                var timestampValue = item["TimeGenerated"]?.ToString();
                if (string.IsNullOrWhiteSpace(timestampValue)) continue;
                var timestamp = ManagementDateTimeConverter.ToDateTime(timestampValue).ToUniversalTime();
                if (timestamp < fromUtc.UtcDateTime || timestamp > toUtc.UtcDateTime) continue;
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ProductName"] = item["ProductName"]?.ToString() ?? string.Empty,
                    ["OriginalChannel"] = item["Logfile"]?.ToString() ?? string.Empty,
                    ["OriginalRecordId"] = item["RecordNumber"]?.ToString() ?? string.Empty
                };
                var provider = item["SourceName"]?.ToString() ?? "Reliability";
                var eventId = int.TryParse(item["EventIdentifier"]?.ToString(), out var value) ? value : 0;
                var process = fields["ProductName"].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? fields["ProductName"] : null;
                events.Add(new NormalizedEvent(Guid.NewGuid(), SourceType.Reliability, "Windows", timestamp, "Reliability", provider, eventId, null, IncidentSeverity.Low, process, null, null, null, fields, $"reliability:{item["RecordNumber"]}"));
            }
            return new EventBatch(events, [new SourceCoverage(SourceType.Reliability, CoverageState.Complete, fromUtc, toUtc, "coverage.reliability_complete")]);
        }
        catch (UnauthorizedAccessException) { return new EventBatch(events, [new SourceCoverage(SourceType.Reliability, CoverageState.AccessDenied, fromUtc, toUtc, "coverage.reliability_access_denied")]); }
        catch (ManagementException) { return new EventBatch(events, [new SourceCoverage(SourceType.Reliability, CoverageState.Unavailable, fromUtc, toUtc, "coverage.reliability_unavailable")]); }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ArgumentOutOfRangeException or FormatException)
        { return new EventBatch(events, [new SourceCoverage(SourceType.Reliability, CoverageState.Partial, fromUtc, toUtc, "coverage.reliability_partial")]); }
    }, cancellationToken);

    private static Task<EventBatch> DiscoverCrashArtifactsAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var events = new List<NormalizedEvent>();
        var options = new System.IO.EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 4, AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var location in WindowsDumpInspector.Locations())
        {
            try
            {
                if (!WindowsDumpFile.IsUnredirectedFixedPath(location.Path, cancellationToken)) continue;
                var files = location.SingleFile ? new[] { location.Path } :
                    Directory.EnumerateFiles(location.Path, "*.dmp", options);
                foreach (var file in files.Take(512))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    (Guid Id, DateTime WriteUtc)? discovered;
                    try { discovered = WindowsDumpFile.Discover(file, location.Origin, cancellationToken); }
                    catch (Exception exception) when (exception is UnauthorizedAccessException or IOException) { continue; }
                    if (discovered is not { } sample) continue;
                    var stamp = sample.WriteUtc;
                    // Retain nearby files that may have been written after the event window.
                    if (stamp < fromUtc.UtcDateTime.AddSeconds(-120) || stamp > toUtc.UtcDateTime.AddSeconds(120)) continue;
                    var kind = location.Origin == DumpOrigin.Application ? "Unknown" : "Kernel";
                    events.Add(new NormalizedEvent(sample.Id, SourceType.CrashArtifact, "Windows", stamp, null, "CrashArtifact", 0, null, IncidentSeverity.Medium, null, null, null, null,
                        new Dictionary<string, string> { ["FileName"] = Path.GetFileName(file), ["DumpKind"] = kind,
                            ["DumpOrigin"] = location.Origin.ToString(), ["ClassificationBasis"] = "DiscoveryLocation" }, file));
                }
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException) { }
        }
        return new EventBatch(events, [new SourceCoverage(SourceType.CrashArtifact, CoverageState.Partial, fromUtc, toUtc, "coverage.crash_artifacts_partial")]);
    }, cancellationToken);
}
