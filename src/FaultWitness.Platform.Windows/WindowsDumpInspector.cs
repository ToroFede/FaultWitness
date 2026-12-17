using System.Globalization;
using FaultWitness.Core;

namespace FaultWitness.Platform.Windows;

public sealed class WindowsDumpInspector : IDumpInspector
{
    private static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(8);
    private readonly Func<DumpArtifact, CancellationToken, Stream?> open;
    private readonly bool verifyFile;

    public WindowsDumpInspector() : this(OpenDiscoveredDump) => verifyFile = true;

    internal WindowsDumpInspector(Func<DumpArtifact, CancellationToken, Stream?> open) => this.open = open;

    public Task<DumpInspection> InspectAsync(Incident incident, DumpArtifact artifact, CancellationToken cancellationToken) =>
        Task.Run(() => InspectFileAsync(incident, artifact, cancellationToken));

    private async Task<DumpInspection> InspectFileAsync(Incident incident, DumpArtifact artifact, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(ReadLimit);
        using var combined = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        var association = artifact.IsShared ? DumpAssociation.SharedCandidate : DumpAssociation.Candidate;
        DumpInspection Fail(DumpReadStatus status) => new(artifact.Id, DumpFormat.Unknown, status, association);
        try
        {
            combined.Token.ThrowIfCancellationRequested();
            if (!incident.DumpArtifacts.Contains(artifact)) return Fail(DumpReadStatus.Unavailable);
            await using var stream = open(artifact, combined.Token);
            if (stream is null) return Fail(DumpReadStatus.Unavailable);
            var (format, status, data) = await new MinidumpReader(stream).ReadAsync(artifact.Origin, combined.Token).ConfigureAwait(false);
            combined.Token.ThrowIfCancellationRequested();
            if (verifyFile && stream is FileStream file && !WindowsDumpFile.StillMatches(file, artifact, combined.Token))
                return Fail(DumpReadStatus.Unavailable);
            if (data is not null) association = AssessAssociation(incident, artifact, data);
            return new(artifact.Id, format, status, association, data);
        }
        catch (OperationCanceledException) { return Fail(token.IsCancellationRequested ? DumpReadStatus.Cancelled : DumpReadStatus.TimedOut); }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
        { return Fail(DumpReadStatus.AccessDenied); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return Fail(DumpReadStatus.Missing); }
        catch (EndOfStreamException) { return Fail(DumpReadStatus.Corrupt); }
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException) { return Fail(DumpReadStatus.Unavailable); }
    }

    private static Stream? OpenDiscoveredDump(DumpArtifact artifact, CancellationToken token)
    {
        var full = Path.GetFullPath(artifact.Path);
        var allowed = Path.IsPathFullyQualified(artifact.Path) && Locations().Any(location => location.Origin == artifact.Origin &&
            (location.SingleFile
                ? string.Equals(full, location.Path, StringComparison.OrdinalIgnoreCase)
                : full.StartsWith(location.Path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        return allowed ? WindowsDumpFile.Open(artifact, token) : null;
    }

    internal static IReadOnlyList<(string Path, DumpOrigin Origin, bool SingleFile)> Locations()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return
        [
            (Path.Combine(windows, "Minidump"), DumpOrigin.Kernel, false),
            (Path.Combine(windows, "MEMORY.DMP"), DumpOrigin.Kernel, true),
            (Path.Combine(windows, "LiveKernelReports"), DumpOrigin.LiveKernel, false),
            (Path.Combine(local, "CrashDumps"), DumpOrigin.Application, false),
            (Path.Combine(local, "FaultWitness", "Captures"), DumpOrigin.Application, false)
        ];
    }

    internal static DumpAssociation AssessAssociation(Incident incident, DumpArtifact artifact, DumpMetadata data)
    {
        if (artifact.Origin != DumpOrigin.Application ||
            incident.Category is not (IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang or IncidentCategory.Audio))
            return DumpAssociation.Unrelated;
        if (data.ProcessStart is { } created && data.Timestamp is { } captured && created > captured)
            return DumpAssociation.Unrelated;
        var records = incident.SourceEvents.Append(incident.AnchorEvent).DistinctBy(record => record.Id)
            .Where(record => (record.Id == incident.AnchorEvent.Id || incident.Relations.Any(relation =>
                relation.From == record.Id && relation.To == incident.AnchorEvent.Id &&
                relation.Kind is RelationKind.SameReport or RelationKind.SameSignature or RelationKind.DerivedFrom)) &&
                !string.Equals(record.Field("TimestampBasis"), "FileWriteTime", StringComparison.OrdinalIgnoreCase)).ToArray();
        var nearby = records.Where(record => data.Timestamp is not { } time ||
            (time - record.TimestampUtc).Duration() <= TimeSpan.FromSeconds(30)).ToArray();
        if (records.Length > 0 && nearby.Length == 0) return DumpAssociation.Unrelated;
        var exceptionModule = data.FindExceptionModule();
        var matched = false;
        foreach (var record in nearby)
        {
            if (data.ProcessId is { } pid && record.ProcessId is { } expectedPid && pid != expectedPid)
                return DumpAssociation.Unrelated;
            var expectedStart = ProcessStart(record.Field("ProcessCreationTime"));
            if (data.ProcessStart is { } start && expectedStart is { } instance && start.ToUnixTimeSeconds() != instance)
                return DumpAssociation.Unrelated;
            if (data.Exception is { } exception && Hex(record.Field("ExceptionCode")) is { } expectedCode && exception.Code != expectedCode)
                return DumpAssociation.Unrelated;
            if (exceptionModule is not null && !string.IsNullOrWhiteSpace(record.Module) &&
                !string.Equals(exceptionModule.Name, Basename(record.Module), StringComparison.OrdinalIgnoreCase))
                return DumpAssociation.Unrelated;
            if (exceptionModule is not null && data.Exception is { } fault &&
                Hex(FirstOffset(record)) is { } expectedOffset && fault.Address - exceptionModule.BaseAddress != expectedOffset)
                return DumpAssociation.Unrelated;
            var executable = record.Process is { Length: > 0 } program
                ? data.Modules.FirstOrDefault(module => module.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(module.Name, Basename(program), StringComparison.OrdinalIgnoreCase))
                : null;
            if (executable?.Version is { } version && Version.TryParse(record.Field("AppVersion"), out var expectedVersion) &&
                version.Revision >= 0 && expectedVersion.Revision >= 0 && version != expectedVersion)
                return DumpAssociation.Unrelated;
            if (data.Timestamp is not null && data.ProcessId is not null && record.ProcessId is not null &&
                data.ProcessStart is not null && expectedStart is not null && executable is not null &&
                HasConfirmationAnchor(record, incident.Category, data.Exception) &&
                (incident.Category == IncidentCategory.ApplicationHang || exceptionModule is not null ||
                 string.IsNullOrWhiteSpace(record.Module) && FirstOffset(record).Length == 0))
                matched = true;
        }
        if (artifact.IsShared) return DumpAssociation.SharedCandidate;
        return matched ? DumpAssociation.Confirmed : DumpAssociation.Candidate;
    }

    private static bool HasConfirmationAnchor(NormalizedEvent record, IncidentCategory category, DumpExceptionRecord? exception)
    {
        if (record.SourceType != SourceType.EventLog || !string.Equals(record.Platform, "Windows", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(record.Channel, "Application", StringComparison.OrdinalIgnoreCase)) return false;
        return category == IncidentCategory.ApplicationHang
            ? record.EventId == 1002 && string.Equals(record.Provider, "Application Hang", StringComparison.OrdinalIgnoreCase)
            : record.EventId == 1000 && string.Equals(record.Provider, "Application Error", StringComparison.OrdinalIgnoreCase) &&
                exception is { } fault && Hex(record.Field("ExceptionCode")) == fault.Code;
    }

    private static string FirstOffset(NormalizedEvent record)
    {
        foreach (var key in new[] { "FaultingModuleOffset", "ExceptionOffset", "FaultOffset" })
            if (record.Field(key) is { Length: > 0 } value) return value;
        return string.Empty;
    }

    private static long? ProcessStart(string value)
    {
        var hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!long.TryParse(hex ? value.AsSpan(2) : value.AsSpan(), hex ? NumberStyles.HexNumber : NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var fileTime) || fileTime <= 0) return null;
        try { return DateTimeOffset.FromFileTime(fileTime).ToUnixTimeSeconds(); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static ulong? Hex(string value) => ulong.TryParse(
        value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value.AsSpan(2) : value.AsSpan(),
        NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    private static string Basename(string value) => value.Replace('\\', '/').Split('/')[^1];
}
