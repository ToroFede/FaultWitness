using System.Globalization;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export;

/// <summary>One localized, lossless projection of existing incident facts for the UI and reports.</summary>
public static class IncidentDiagnosticSummary
{
    public static IncidentDiagnosticProjection Build(Incident incident, IReadOnlyList<SourceCoverage> coverage,
        LocalizationService text, Func<NormalizedEvent, LocalizationService, string>? friendlyEvent = null)
    {
        var activeFindings = incident.Findings.Where(static item => item.Disposition != FindingDisposition.Suppressed).ToArray();
        var findingRows = activeFindings.Select(item => new IncidentFindingProjection(
            text.Get(item.ObservedKey), text.Get(item.InterpretationKey), text.Get(item.NotEstablishedKey))).ToArray();
        var primary = PrimaryFinding(incident);
        var observed = primary is null ? text.Get("BackgroundDescription") : text.Get(primary.ObservedKey);
        var actionKeys = activeFindings.SelectMany(static item => item.RecommendedActionKeys);
        if (incident.UnassignedReportCount > 0) actionKeys = actionKeys.Prepend("GuidedCheckReport");
        var confirmedDumps = incident.DumpInspections.Count(item => item.Association == DumpAssociation.Confirmed);
        var pendingDumps = Math.Max(0, incident.ArtifactCandidateCount - confirmedDumps);
        if (confirmedDumps > 0) actionKeys = actionKeys.Prepend("DumpCompareRecurrence");
        if (pendingDumps > 0) actionKeys = actionKeys.Prepend("GuidedCheckDump");
        var actions = actionKeys.Distinct().ToArray();
        var interpretations = activeFindings.Select(static item => item.InterpretationKey).Select(text.Get).Distinct().ToArray();
        var limitations = activeFindings.Select(static item => item.NotEstablishedKey).Select(text.Get).Distinct().ToArray();
        var hypotheses = activeFindings.SelectMany(static item => item.HypothesisKeys).Select(text.Get).Distinct().ToArray();

        var events = incident.SourceEvents.Append(incident.AnchorEvent).DistinctBy(static item => item.Id)
            .OrderByDescending(item => item.Id == incident.AnchorEvent.Id).ThenBy(static item => item.TimestampUtc).ToArray();
        var sources = events.Select(item => Source(item, text)).ToArray();
        var evidenceGroups = Enum.GetValues<EvidenceKind>().Select(kind => new IncidentEvidenceGroupProjection(kind,
            text.Get("Evidence" + kind), text.Get("NoEvidenceInGroup"),
            incident.Evidence.Where(item => item.Kind == kind).Select(item => new IncidentEvidenceProjection(item,
                DescribeEvidence(item, incident, activeFindings, coverage, text, friendlyEvent))).ToArray())).ToArray();
        var coverageRows = BuildCoverageRows(coverage, text);
        var coverageLimitations = coverageRows.Where(static item => !item.IsComplete)
            .Select(item => item.Name + " — " + item.State).Distinct().ToArray();
        if (coverageRows.Count == 0) coverageLimitations = [text.Get("CoverageNotChecked")];
        if (incident.UnassignedReportCount > 0)
            limitations = limitations.Append(text.Format("GuidedUnassignedReports", incident.UnassignedReportCount)).ToArray();
        if (pendingDumps > 0)
            limitations = limitations.Append(text.Format("GuidedDumpCandidates", pendingDumps)).ToArray();

        var factEvents = incident.Category is IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang
            ? events.Where(e => IncidentDifferential.SameEpisode(incident, e)).ToArray() : events;
        var facts = Facts(factEvents, sources, text);
        return new(observed, findingRows, interpretations, limitations, hypotheses, actions, evidenceGroups,
            sources, facts.Where(static item => item.IsEssential).ToArray(), facts.Where(static item => !item.IsEssential).ToArray(),
            coverageRows, coverageLimitations)
        {
            Dumps = incident.DumpInspections.ToDictionary(item => item.ArtifactId, item => DumpProjection.Build(item, text))
        };
    }

    public static string SelectObservedSummary(Incident incident, LocalizationService text)
    {
        var primary = PrimaryFinding(incident);
        return primary is null ? text.Get("BackgroundDescription") : text.Get(primary.ObservedKey);
    }

    private static Finding? PrimaryFinding(Incident incident) => incident.Findings
        .Where(static item => item.Disposition != FindingDisposition.Suppressed)
        .OrderBy(static item => item.Disposition).ThenBy(static item => item.Strength).FirstOrDefault();

    public static string DescribeUnknownEvidence(Evidence evidence, IReadOnlyList<SourceCoverage> coverage, LocalizationService text)
    {
        var family = evidence.Family.Split('.', 2);
        if (!Enum.TryParse<SourceType>(family[0], out var sourceType)) return text.Get(evidence.LocalizationKey) + " · " + evidence.Family;
        var channel = family.Length > 1 && family[1].Length > 0 ? family[1] : null;
        var key = SourceKey(sourceType, channel);
        var states = coverage.Where(item => item.SourceType == sourceType &&
                string.Equals(item.Channel, channel, StringComparison.OrdinalIgnoreCase) && item.State != CoverageState.Complete)
            .Select(item => text.Get("Coverage" + item.State)).Distinct().ToArray();
        return text.Get(key) + " — " + (states.Length == 0 ? text.Get("IncidentCoverageUnknown") : string.Join(" / ", states)) +
            (evidence.LocalizationKey == "evidence.source.unknown" ? "" : ". " + text.Get(evidence.LocalizationKey));
    }

    public static string SourceKey(SourceCoverage source) => SourceKey(source.SourceType, source.Channel);

    public static IReadOnlyList<DiagnosticCoverageProjection> BuildCoverageRows(IReadOnlyList<SourceCoverage> coverage,
        LocalizationService text) => coverage.Select(item => Coverage(item, text)).ToArray();

    private static string SourceKey(SourceType sourceType, string? channel) => sourceType switch
    {
        SourceType.EventLog when channel == "journal" => "PortableJournal",
        SourceType.EventLog when channel == "DiagnosticReports" => "PortableReports",
        SourceType.EventLog => string.Equals(channel, "System", StringComparison.OrdinalIgnoreCase) ? "SourceSystem" :
            string.Equals(channel, "Application", StringComparison.OrdinalIgnoreCase) ? "SourceApplication" : "SourceEventLog",
        SourceType.Wer => "SourceWer",
        SourceType.Reliability => "SourceReliability",
        SourceType.CrashArtifact => "SourceArtifacts",
        SourceType.Imported => "ImportedData",
        _ => "SourceUnavailable"
    };

    private static string DescribeEvidence(Evidence evidence, Incident incident, Finding[] findings,
        IReadOnlyList<SourceCoverage> coverage, LocalizationService text,
        Func<NormalizedEvent, LocalizationService, string>? friendlyEvent)
    {
        if (evidence.Kind == EvidenceKind.Positive && evidence.SourceEvent is { } record)
        {
            var description = friendlyEvent is not null ? friendlyEvent(record, text) :
                evidence.ObservationId == incident.AnchorEvent.Id.ToString() && findings.Length > 0
                    ? text.Get(PrimaryFinding(incident)!.ObservedKey)
                    : text.Format("ObservedSourceRecord", text.Get("SourceType" + record.SourceType), record.Provider);
            var identity = string.Join(" · ", new[] { record.Process, record.Module }.Where(static value => !string.IsNullOrWhiteSpace(value)));
            return description + " · " + text.Get("SourceType" + record.SourceType) + " · " +
                IncidentDifferential.Stamp(record.TimestampUtc, text) + (identity.Length == 0 ? "" : " · " + identity);
        }
        return evidence.Kind == EvidenceKind.Unknown ? DescribeUnknownEvidence(evidence, coverage, text) : text.Get(evidence.LocalizationKey);
    }

    private static IncidentSourceProjection Source(NormalizedEvent item, LocalizationService text)
    {
        var label = text.Get(SourceKey(item.SourceType, item.Channel));
        var heading = string.Join(" · ", new[] { label, item.Provider, item.EventId.ToString(CultureInfo.InvariantCulture) });
        var details = new List<string>
        {
            text.Get("DetailProvider") + ": " + item.Provider,
            text.Get("DetailChannel") + ": " + (string.IsNullOrWhiteSpace(item.Channel) ? text.Get("NotAvailable") : item.Channel),
            text.Get("DetailEventId") + ": " + item.EventId.ToString(CultureInfo.InvariantCulture)
        };
        if (item.EventVersion is { } version) details.Add(text.Get("DetailEventVersion") + ": " + version.ToString(CultureInfo.InvariantCulture));
        if (item.Field("OriginalRecordId") is { Length: > 0 } recordId) details.Add(text.Get("DetailRecordId") + ": " + recordId);
        details.Add(text.Get("SourceRecord") + ": " + item.SourceReference);
        details.Add(text.Get("DetailUtcTime") + ": " + item.TimestampUtc.ToString("O", CultureInfo.InvariantCulture));
        details.Add(text.Get("LocalTime") + ": " + IncidentDifferential.Stamp(item.TimestampUtc, text));
        return new(item, heading, string.Join(Environment.NewLine, details));
    }

    private static DiagnosticCoverageProjection Coverage(SourceCoverage source, LocalizationService text) => new(source,
        text.Get(SourceKey(source)), text.Get("Coverage" + source.State), text.Get("CoverageHelp" + source.State),
        source.ExaminedFromUtc is null ? text.Get("IntervalUnknown") :
            text.Format("IntervalValue", source.ExaminedFromUtc.Value.ToLocalTime().ToString("g", text.Culture),
                source.ExaminedToUtc?.ToLocalTime().ToString("g", text.Culture) ?? text.Get("NotAvailable")));

    private static List<DiagnosticFactProjection> Facts(IReadOnlyList<NormalizedEvent> events,
        IReadOnlyList<IncidentSourceProjection> sources, LocalizationService text)
    {
        var rows = new List<DiagnosticFactProjection>();
        Add("DetailApplicationExecutable", static item => FileName(First(item, "AppName", "ApplicationName", "FaultingApplicationName") is { Length: > 0 } name ? name : item.Process ?? string.Empty), true);
        Add("DetailFaultingModule", static item => FileName(First(item, "FaultModuleName", "ModuleName", "FaultingModuleName") is { Length: > 0 } name ? name : item.Module ?? string.Empty), true);
        Add("DetailExceptionCode", static item => First(item, "ExceptionCode", "Sig[6].Value"), true, code => ExceptionMeaning(code, text));
        Add("DetailApplicationVersion", static item => First(item, "AppVersion", "FaultingApplicationVersion", "Sig[1].Value"), false);
        Add("DetailModuleVersion", static item => First(item, "ModuleVersion", "FaultingModuleVersion", "Sig[4].Value"), false);
        Add("DetailFaultOffset", static item => First(item, "FaultingModuleOffset", "ExceptionOffset", "FaultOffset", "Sig[7].Value"), false);
        Add("DetailProcessId", static item => item.ProcessId?.ToString(CultureInfo.InvariantCulture) ?? First(item, "ProcessId", "PID"), false);
        Add("DetailReportIdentifier", static item => First(item, "ReportId", "ReportIdentifier", "IntegratorReportId"), false);
        return rows;

        void Add(string labelKey, Func<NormalizedEvent, string> read, bool essential, Func<string, string>? explain = null)
        {
            var grouped = new List<(string Value, List<NormalizedEvent> Records)>();
            foreach (var item in events)
            {
                var value = read(item)?.Trim();
                if (string.IsNullOrWhiteSpace(value)) continue;
                value = labelKey == "DetailExceptionCode" ? FormatExceptionCode(value) : value;
                var group = grouped.FirstOrDefault(candidate => string.Equals(candidate.Value, value, StringComparison.OrdinalIgnoreCase));
                if (group.Records is null) grouped.Add((value, [item]));
                else group.Records.Add(item);
            }
            foreach (var (value, records) in grouped)
            {
                var sourceRows = records.Select(record => sources.First(source => source.Source.Id == record.Id)).ToArray();
                var meaning = explain?.Invoke(value) ?? string.Empty;
                rows.Add(new(text.Get(labelKey), value, meaning, sourceRows,
                    text.Format("DiagnosticSourceRecords", sourceRows.Length), text.Get("DiagnosticStatusObserved"),
                    text.Get("DiagnosticStatusInterpretation"), essential));
            }
        }

    }

    internal static string ExceptionMeaning(string code, LocalizationService text)
    {
        var key = code.Trim().StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? code.Trim()[2..] : code.Trim();
        return text.Get(key.ToUpperInvariant() switch
        {
            "C0000005" => "DiagnosticExceptionAccessViolation",
            "80000003" => "DiagnosticExceptionBreakpoint",
            "C000001D" => "DiagnosticExceptionIllegalInstruction",
            "C0000094" => "DiagnosticExceptionDivideByZero",
            "C000041D" => "DiagnosticExceptionCallback",
            _ => "DiagnosticExceptionUnknown"
        });
    }

    private static string First(NormalizedEvent item, params string[] keys) =>
        keys.Select(item.Field).FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    private static string FileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var clean = value.Trim().Trim('"');
        var separator = Math.Max(clean.LastIndexOf('\\'), clean.LastIndexOf('/'));
        return separator < 0 ? clean : clean[(separator + 1)..];
    }

    private static string FormatExceptionCode(string value)
    {
        var code = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value;
        return code.Length == 8 && code.All(Uri.IsHexDigit) ? "0x" + code.ToUpperInvariant() : value;
    }
}

public sealed record IncidentDiagnosticProjection(string ObservedSummary,
    IReadOnlyList<IncidentFindingProjection> Findings, IReadOnlyList<string> Interpretations,
    IReadOnlyList<string> Limitations, IReadOnlyList<string> Hypotheses, IReadOnlyList<string> ActionKeys,
    IReadOnlyList<IncidentEvidenceGroupProjection> EvidenceGroups, IReadOnlyList<IncidentSourceProjection> Sources,
    IReadOnlyList<DiagnosticFactProjection> EssentialFacts, IReadOnlyList<DiagnosticFactProjection> TechnicalFacts,
    IReadOnlyList<DiagnosticCoverageProjection> CoverageRows, IReadOnlyList<string> CoverageLimitations)
{
    public IReadOnlyDictionary<Guid, DumpPresentation> Dumps { get; init; } = new Dictionary<Guid, DumpPresentation>();
    public bool HasFacts => EssentialFacts.Count > 0 || TechnicalFacts.Count > 0;
    public bool HasNoCoverage => CoverageRows.Count == 0;
}

public sealed record IncidentFindingProjection(string Observed, string Interpretation, string Limitation);
public sealed record IncidentEvidenceProjection(Evidence Source, string Description);
public sealed record IncidentEvidenceGroupProjection(EvidenceKind Kind, string Heading, string EmptyText,
    IReadOnlyList<IncidentEvidenceProjection> Items)
{
    public bool HasNoItems => Items.Count == 0;
    public bool IsPositive => Kind == EvidenceKind.Positive;
    public bool IsNegative => Kind == EvidenceKind.Negative;
    public bool IsUnknown => Kind == EvidenceKind.Unknown;
}
public sealed record IncidentSourceProjection(NormalizedEvent Source, string Heading, string Details);
public sealed record DiagnosticCoverageProjection(SourceCoverage Source, string Name, string State, string Help, string Interval)
{
    public bool IsComplete => Source.State == CoverageState.Complete;
    public bool IsLimited => !IsComplete;
}
public sealed record DiagnosticFactProjection(string Label, string Value, string Meaning,
    IReadOnlyList<IncidentSourceProjection> Sources, string ProvenanceLabel, string ObservedStatus,
    string InterpretationStatus, bool IsEssential)
{
    public string Summary => Label + ": " + Value;
    public bool HasMeaning => !string.IsNullOrWhiteSpace(Meaning);
    public bool HasSources => Sources.Count > 0;
    public string AccessibleName => ObservedStatus + " · " + Summary + (HasMeaning ? " · " + Meaning : string.Empty);
}
