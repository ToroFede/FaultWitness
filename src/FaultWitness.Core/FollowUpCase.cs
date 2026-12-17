using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FaultWitness.Core;

public enum TrialScenario { Usual, Startup, Workload }
public enum TrialDeclaration { Unknown, Completed, Closed, Hung, Restarted }
public enum TrialChangeKind { Other, Settings, Version }
public enum TrialMode { Guided, Process }
public enum TrialObservation { Incomplete, RegularExit, NonzeroExit }
public enum TrialSignalKind { Module, Graphics }
public enum TrialSignalSource { SessionInventory, EventWindow, CrashDump }
public enum TrialMatch { Unknown, Original, Different, Conflict }
public enum FollowUpStatus { Insufficient, Recurs, NotObserved, Unreliable }
public enum FollowUpReason { NoSession, ShortExposure, NoBaseline, CoverageMismatch, MultipleChanges, DifferentError,
    MatchingError, ComparableSessions, ReportedSymptom, Incomplete, ConflictingEvidence, UnknownSignature }

public sealed record TrialChange(DateTimeOffset AtUtc, bool Multiple, TrialChangeKind Kind);

/// <summary>One specific measurement. No measurement is represented by an empty list.</summary>
public sealed record TrialSignal(TrialSignalKind Kind, string IdentityKey, TrialSignalSource Source, bool Present)
{
    public DateTimeOffset? FirstSeenUtc { get; init; }
    public static string DisplayResetKey { get; } = Key("Windows/System/Display/4101");

    internal static DateTimeOffset[]? DisplayResetTimes(EventBatch batch)
    {
        if (batch.Coverage.Any(c => c.SourceType == SourceType.Imported) || batch.Events.Any(e => e.SourceType == SourceType.Imported) ||
            !batch.Coverage.Any(c => c.SourceType == SourceType.EventLog && c.State == CoverageState.Complete &&
                c.Channel == "System" && c.DetailKey == "coverage.event_log_complete")) return null;
        // The Windows collector queries every record in the channel before rule filtering.
        // Save timestamps only. Saturation leaves the measurement unknown.
        const int limit = 4096;
        var times = batch.Events.Where(e => e.SourceType == SourceType.EventLog && e.Platform == "Windows" &&
            e.Channel == "System" && e.EventId == 4101 && string.Equals(e.Provider, "Display", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.TimestampUtc).Distinct().Take(limit + 1).ToArray();
        return times.Length <= limit ? times : null;
    }

    public static string Key(string name) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
}

public sealed record TrialSession(DateTimeOffset StartUtc, DateTimeOffset EndUtc, TrialScenario Scenario,
    TrialMode Mode, TrialObservation Observation, TrialDeclaration Declaration)
{
    public string? AppVersion { get; init; }
    public bool LaunchUnverified { get; init; }
    public bool HasTechnicalCoverage { get; init; }
    public IReadOnlyList<TrialSignal> Signals { get; init; } = [];

    public static TrialSession Guided(DateTimeOffset start, DateTimeOffset end, TrialScenario scenario, TrialDeclaration declaration) =>
        new(start, end, scenario, TrialMode.Guided, TrialObservation.Incomplete, declaration);
}

public sealed record TrialOccurrence(DateTimeOffset AtUtc, TrialMatch Match, string? ReportKey = null)
{
    public int? EventId { get; init; }
}

/// <summary>Minimal identity for distinguishing a contradictory value from a missing value.</summary>
public sealed record TrialFingerprint(string? Module, string? ModuleVersion, string? Code, string? Offset,
    string? Bucket, string? AppVersion, string? AppPathKey)
{
    private static readonly string[] StampFields = ["ModuleTimeStamp", "FaultingModuleTimeStamp", "Sig[5].Value"];
    public string? ImageTimestamp { get; init; }
    internal static TrialFingerprint From(NormalizedEvent anchor)
    {
        static string? Digest(string? value)
        {
            var normalized = value?.Trim().ToUpperInvariant();
            return normalized is null or "" or "-" or "?" or "0" or "UNKNOWN" or "N/A" || normalized.Contains('<') ? null : TrialSignal.Key(normalized);
        }
        var code = anchor.Field("ExceptionCode").Trim();
        if (anchor.Platform == "Windows")
        {
            if (code.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) code = code[2..];
            code = uint.TryParse(code, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var exception) && exception > 0
                ? exception.ToString("X8", CultureInfo.InvariantCulture) : "";
        }
        string? offset = null;
        foreach (var key in new[] { "FaultingModuleOffset", "ExceptionOffset", "FaultOffset" })
        {
            var value = anchor.Field(key);
            var hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value;
            if (ulong.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number))
            {
                offset = Digest(number.ToString("X", CultureInfo.InvariantCulture));
                break;
            }
        }
        var processPath = anchor.Field("AppPath");
        if (string.IsNullOrWhiteSpace(processPath)) processPath = anchor.Process ?? "";
        var hasPath = processPath.Contains('/') || processPath.Contains('\\');
        var bucket = anchor.Field("WERBucket");
        if (string.IsNullOrWhiteSpace(bucket)) bucket = anchor.Field("Bucket");
        var stamp = StampFields.Select(anchor.Field).FirstOrDefault(v => v.Length > 0) ?? "";
        if (stamp.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) stamp = stamp[2..];
        return new(Digest(anchor.Module?.Replace('\\', '/').Split('/')[^1]), Digest(anchor.Field("ModuleVersion")),
            Digest(code), offset, Digest(bucket), Digest(anchor.Field("AppVersion")),
            hasPath ? TrialSignal.Key(anchor.Platform == "Windows" ? processPath.ToUpperInvariant() : processPath) : null)
        { ImageTimestamp = uint.TryParse(stamp, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var pe) && pe > 0
            ? Digest(pe.ToString("X", CultureInfo.InvariantCulture)) : null };
    }

    internal static bool Conflict(string? left, string? right) => left is not null && right is not null && left != right;
}

/// <summary>One explicitly followed local application episode. No user-authored text or event payloads.</summary>
public sealed record FollowUpCase(string AppName, string SignatureKey, IncidentCategory Category, string Platform,
    TrialFingerprint Fingerprint, DateTimeOffset CreatedUtc, DateTimeOffset OriginUtc)
{
    public SourceType TechnicalSource { get; init; }
    public string? ChannelKey { get; init; }
    public bool OriginConflict { get; init; }
    public IReadOnlyList<TrialChange> Changes { get; init; } = [];
    public IReadOnlyList<TrialSession> Sessions { get; init; } = [];
    public IReadOnlyList<TrialOccurrence> Occurrences { get; init; } = [];
    public TrialDeclaration Declaration { get; init; }
    public DateTimeOffset BoundaryUtc => Changes.Count == 0 ? CreatedUtc : Changes[^1].AtUtc;

    public static FollowUpCase? Start(Incident selected, bool imported, DateTimeOffset now)
    {
        if (imported || Imported(selected) || !UsableTime(selected.AnchorEvent) || selected.Category is not (IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang))
            return null;
        var app = BaseName(selected);
        if (selected.StartTimeUtc > now || string.IsNullOrWhiteSpace(selected.Signature) || !ValidAppName(app) || selected.AnchorEvent.Platform is not ("Windows" or "Linux" or "macOS")) return null;
        return new(app, TrialSignal.Key(selected.Signature), selected.Category, selected.AnchorEvent.Platform,
            TrialFingerprint.From(selected.AnchorEvent), now, selected.StartTimeUtc)
            {
                TechnicalSource = selected.AnchorEvent.SourceType, ChannelKey = ChannelDigest(selected.AnchorEvent.Channel),
                OriginConflict = Contradicted(selected),
                Occurrences = [new(selected.StartTimeUtc, TrialMatch.Original, ReportKey(selected.AnchorEvent)) { EventId = selected.AnchorEvent.EventId }]
            };
    }

    private static string BaseName(Incident incident) => (incident.AnchorEvent.Process ?? "").Replace('\\', '/').Split('/')[^1];

    public static bool ValidAppName(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 160 &&
        value != "." && value != ".." && value.Trim() == value &&
        value.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ' ' or '(' or ')');

    private static bool Imported(Incident item) => item.FromImportedReport || item.AnchorEvent.SourceType == SourceType.Imported ||
        item.SourceEvents.Any(e => e.SourceType == SourceType.Imported);

    private static bool UsableTime(NormalizedEvent anchor) => anchor.SourceType != SourceType.Reliability &&
        !string.Equals(anchor.Field("TimestampBasis"), "FileWriteTime", StringComparison.OrdinalIgnoreCase);
    private static string? ChannelDigest(string? channel) => channel == null ? null : TrialSignal.Key(channel.ToUpperInvariant());
    private static string? ReportKey(NormalizedEvent record)
    {
        foreach (var key in new[] { "ReportId", "ReportIdentifier", "IntegratorReportId" })
            if (Guid.TryParse(record.Field(key), out var id) && id != Guid.Empty) return TrialSignal.Key(id.ToString("N"));
        return null;
    }

    private static bool Contradicted(Incident i)
    {
        var anchor = i.AnchorEvent;
        var identity = TrialFingerprint.From(anchor);
        var linked = i.Relations.Where(r => r.To == anchor.Id && r.Kind is RelationKind.SameReport or RelationKind.DerivedFrom)
            .Select(r => r.From).ToHashSet();
        foreach (var record in i.SourceEvents.Where(e => linked.Contains(e.Id)))
        {
            var other = TrialFingerprint.From(record);
            if (TrialFingerprint.Conflict(identity.Code, other.Code) || TrialFingerprint.Conflict(identity.Module, other.Module) ||
                TrialFingerprint.Conflict(identity.ModuleVersion, other.ModuleVersion) || TrialFingerprint.Conflict(identity.AppVersion, other.AppVersion))
                return true;
        }
        foreach (var dump in i.DumpInspections.Where(d => d.Association == DumpAssociation.Confirmed && d.Status == DumpReadStatus.Read))
        {
            var code = anchor.Field("ExceptionCode");
            if (code.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) code = code[2..];
            if (dump.Metadata?.Exception is {} exception && uint.TryParse(code, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) &&
                exception.Code != value) return true;
            if (dump.Metadata?.FindExceptionModule() is {} module && !string.IsNullOrWhiteSpace(anchor.Module) &&
                !string.Equals(module.Name.Replace('\\','/').Split('/')[^1], anchor.Module.Replace('\\','/').Split('/')[^1], StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public FollowUpCase AddChange(DateTimeOffset at, bool multiple = false, TrialChangeKind kind = TrialChangeKind.Other)
    {
        if ((Changes.Count > 0 && at <= Changes[^1].AtUtc) || at < CreatedUtc || !Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(at));
        if (Changes.Count >= 128) throw new InvalidOperationException("Change limit reached.");
        return this with { Changes = [.. Changes, new(at, multiple, kind)] };
    }

    public FollowUpCase AddSession(TrialSession session)
    {
        if (session.EndUtc <= session.StartUtc || session.EndUtc - session.StartUtc > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(session));
        if (Sessions.Contains(session)) return this;
        if (Sessions.Any(other => other.StartUtc < session.EndUtc && session.StartUtc < other.EndUtc))
            throw new ArgumentException("Session times overlap.", nameof(session));
        if (Sessions.Count >= 512) throw new InvalidOperationException("Session limit reached.");
        return this with { Sessions = Sessions.Append(session).OrderBy(s => s.StartUtc).ToArray() };
    }

    public FollowUpCase Reassess(ScanResult latestLocal)
    {
        if (latestLocal.Coverage.Any(c => c.SourceType == SourceType.Imported)) return this;
        var observations = Occurrences.ToHashSet();
        var loadedAt = new List<DateTimeOffset>();
        var originConflict = OriginConflict;
        foreach (var incident in latestLocal.Incidents)
        {
            var anchor = incident.AnchorEvent;
            if (Imported(incident) || !UsableTime(anchor) || anchor.Platform != Platform ||
                incident.Category is not (IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang) ||
                !string.Equals(AppName, BaseName(incident), Platform == "Windows" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                continue;
            var fp = TrialFingerprint.From(anchor);
            if (TrialFingerprint.Conflict(Fingerprint.AppPathKey, fp.AppPathKey)) continue;
            var match = Contradicted(incident) ? TrialMatch.Conflict : Match(incident, fp);
            if (incident.StartTimeUtc == OriginUtc && match is TrialMatch.Conflict or TrialMatch.Different) originConflict = true;
            var observation = new TrialOccurrence(incident.StartTimeUtc, match, ReportKey(anchor)) { EventId = anchor.EventId };
            observations.Remove(observation with { EventId = null });
            observations.Add(observation);
            if (match == TrialMatch.Original && Fingerprint.Module is { } module && incident.DumpInspections.Any(d =>
                d.Association == DumpAssociation.Confirmed && d.Status == DumpReadStatus.Read && d.Metadata is { HasModuleList: true } data &&
                data.Modules.Any(m => TrialSignal.Key(m.Name.Replace('\\', '/').Split('/')[^1].Trim().ToUpperInvariant()) == module)))
                loadedAt.Add(incident.StartTimeUtc);
        }
        // A report may be delivered twice or arrive with a later registration timestamp.
        var unique = observations.Where(o => o.ReportKey == null).Concat(
            observations.Where(o => o.ReportKey != null).GroupBy(o => o.ReportKey).Select(g =>
            {
                var earliest = g.MinBy(o => o.AtUtc)!;
                var known = g.Select(o => o.Match).Where(m => m != TrialMatch.Unknown).Distinct().ToArray();
                return earliest with { Match = known.Length > 1 ? TrialMatch.Conflict : known.FirstOrDefault() };
            })).OrderBy(o => o.AtUtc).ThenBy(o => o.Match).TakeLast(2048).ToArray();
        var channels = latestLocal.Coverage.Where(c => c.SourceType == TechnicalSource && ChannelDigest(c.Channel) == ChannelKey)
            .Select(c => c.Channel).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var systemCoverage = latestLocal.Coverage.Where(c => c.State != CoverageState.Complete ||
            c.DetailKey == "coverage.event_log_complete").ToArray();
        var sessions = Sessions.Select(session =>
        {
            var updated = session;
            if (!session.HasTechnicalCoverage && channels.Any(channel =>
                CoveragePolicy.IsComplete(latestLocal.Coverage, TechnicalSource, channel, session.StartUtc, session.EndUtc)))
                updated = updated with { HasTechnicalCoverage = true };
            if (session.LaunchUnverified) return updated;
            bool During(DateTimeOffset t) => session.StartUtc < t && t <= session.EndUtc;
            if (Platform == "Windows" && latestLocal.DisplayResetTimesUtc is { } times &&
                CoveragePolicy.IsComplete(systemCoverage, SourceType.EventLog, "System", session.StartUtc, session.EndUtc))
            {
                // Keep the first reset, even if a later scan supplies an earlier failure.
                var first = times.Where(During).Min(t => (DateTimeOffset?)t);
                updated = RecordSignal(updated, new(TrialSignalKind.Graphics, TrialSignal.DisplayResetKey,
                    TrialSignalSource.EventWindow, first != null) { FirstSeenUtc = first });
            }
            if (Fingerprint.Module is { } module && loadedAt.Exists(During))
                updated = RecordSignal(updated, new(TrialSignalKind.Module, module, TrialSignalSource.CrashDump, true));
            return updated;
        }).ToArray();
        originConflict |= unique.Any(o => o.AtUtc == OriginUtc && o.Match == TrialMatch.Conflict);
        return OriginConflict == originConflict && Sessions.SequenceEqual(sessions) && Occurrences.SequenceEqual(unique)
            ? this : this with { Sessions = sessions, Occurrences = unique, OriginConflict = originConflict };
    }

    private static TrialSession RecordSignal(TrialSession session, TrialSignal signal)
    {
        var existing = session.Signals.FirstOrDefault(s => s.Kind == signal.Kind && s.IdentityKey == signal.IdentityKey && s.Source == signal.Source);
        if (existing != null)
        {
            if (existing == signal || existing.Present && (signal.FirstSeenUtc == null ||
                existing.FirstSeenUtc <= signal.FirstSeenUtc)) return session;
            return session with { Signals = session.Signals.Select(s => s == existing ? signal : s).ToArray() };
        }
        return session.Signals.Count < 16 ? session with { Signals = [.. session.Signals, signal] } : session;
    }

    private TrialMatch Match(Incident incident, TrialFingerprint fp)
    {
        if (incident.Category != Category || TrialFingerprint.Conflict(Fingerprint.Code, fp.Code) ||
            TrialFingerprint.Conflict(Fingerprint.Module, fp.Module)) return TrialMatch.Different;
        var binaryKnown = Fingerprint.Module is not null && Fingerprint.Module == fp.Module &&
            Fingerprint.ModuleVersion is not null && Fingerprint.ModuleVersion == fp.ModuleVersion &&
            Fingerprint.ImageTimestamp is not null && Fingerprint.ImageTimestamp == fp.ImageTimestamp;
        if (binaryKnown && TrialFingerprint.Conflict(Fingerprint.Offset, fp.Offset)) return TrialMatch.Different;
        if (TrialSignal.Key(incident.Signature) != SignatureKey &&
            !(Platform == "Windows" && LegacyCrashSignature.WithPrefix(Category, incident.Signature) is { } legacy &&
              TrialSignal.Key(legacy) == SignatureKey)) return TrialMatch.Unknown;
        if (Fingerprint.Bucket != null && Fingerprint.Bucket == fp.Bucket ||
            Fingerprint.Code != null && Fingerprint.Code == fp.Code && (Platform != "Windows" || Fingerprint.Module != null && Fingerprint.Module == fp.Module))
            return TrialMatch.Original;
        return TrialMatch.Unknown;
    }
}
