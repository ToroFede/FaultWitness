namespace FaultWitness.Core;

public interface IDiagnosticRule
{
    string RuleId { get; }
    string Version { get; }
    bool AppliesTo(NormalizedEvent diagnosticEvent);
    Finding Evaluate(NormalizedEvent anchor, IReadOnlyList<NormalizedEvent> nearbyEvents);
    string BuildSignature(NormalizedEvent diagnosticEvent);
    // Pattern rules annotate consolidated incidents. They cannot create their own anchors.
    bool RequiresRecurringPattern => false;
    TimeSpan CorrelationWindow => TimeSpan.FromMinutes(5);
    IncidentCategory Category => IncidentCategory.ApplicationCrash;
    bool RequirementsMet(NormalizedEvent anchor, RuleContext context) => true;
    bool IsRelated(NormalizedEvent anchor, NormalizedEvent other) => anchor.Id == other.Id;
    bool SameOccurrence(NormalizedEvent left, NormalizedEvent right) => left.Id == right.Id;
    bool SameOccurrence(NormalizedEvent left, NormalizedEvent right, IReadOnlyList<NormalizedEvent> nearby) =>
        SameOccurrence(left, right);
    Guid? CorrelationReportIdentity(NormalizedEvent diagnosticEvent) => null;
    bool IsRelatedByReportIdentity(NormalizedEvent anchor, NormalizedEvent other, IReadOnlyList<NormalizedEvent> candidates) => false;
    bool IsUnassignedReport(NormalizedEvent anchor, NormalizedEvent other, IReadOnlyList<NormalizedEvent> nearby) => false;
    bool IsArtifactCandidate(NormalizedEvent anchor, NormalizedEvent other) => false;
    IEnumerable<Evidence> CoverageEvidence(NormalizedEvent anchor, RuleContext context) => [];
}

public sealed record RuleContext(IReadOnlyList<NormalizedEvent> Nearby,
    IReadOnlyList<NormalizedEvent> History, IReadOnlyList<SourceCoverage> Coverage)
{
    public IReadOnlyList<NormalizedEvent> ReportCandidates { get; init; } = [];
    public IReadOnlyList<NormalizedEvent> OccurrenceCandidates { get; init; } = Nearby;
}

// Earlier Windows builds kept the optional 0X in the exception field. Recover only that
// spelling for exact lookups against retained signatures and hashed follow-up identities.
internal static class LegacyCrashSignature
{
    public static string? WithPrefix(IncidentCategory category, string signature)
    {
        var kind = category switch
        {
            IncidentCategory.ApplicationCrash => "APPLICATION",
            IncidentCategory.ApplicationHang => "HANG",
            IncidentCategory.Audio => "AUDIO",
            _ => null
        };
        if (kind is null) return null;
        var fields = signature.Split('|', 8);
        if (fields.Length != 7 || fields[0] != kind || fields[5].Length != 8 || !fields[5].All(Uri.IsHexDigit))
            return null;
        fields[5] = "0X" + fields[5];
        return string.Join('|', fields);
    }
}

/// <summary>Occurrence identity is separate from recurrence. Windows are closed and anchored, never chained.</summary>
public sealed class IncidentAnalyzer(IEnumerable<IDiagnosticRule> rules)
{
    private readonly IReadOnlyList<IDiagnosticRule> rules = rules.ToList();

    public ScanResult Analyze(EventBatch batch, DateTimeOffset startedUtc, DateTimeOffset finishedUtc,
        CancellationToken cancellationToken = default)
    {
        // Partition before building the report index, context windows and recurrence counts.
        // An imported record retains its original source type in JSON and support bundles.
        if (!batch.Coverage.Any(c => c.SourceType == SourceType.Imported))
            return AnalyzeScope(batch, startedUtc, finishedUtc, cancellationToken);
        var scopes = batch.Events.ToLookup(item =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return item.MachineScope();
        }, StringComparer.OrdinalIgnoreCase);
        if (scopes.Count < 2) return AnalyzeScope(batch, startedUtc, finishedUtc, cancellationToken);
        var incidents = new List<Incident>();
        var patterns = new List<RecurringPattern>();
        foreach (var scope in scopes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scan = AnalyzeScope(new EventBatch(scope, batch.Coverage), startedUtc, finishedUtc, cancellationToken);
            incidents.AddRange(scan.Incidents);
            patterns.AddRange(scan.Patterns);
        }
        return new ScanResult(incidents.OrderByDescending(i => i.StartTimeUtc).ToArray(), batch.Coverage, startedUtc, finishedUtc)
        {
            Patterns = patterns
        };
    }

    private ScanResult AnalyzeScope(EventBatch batch, DateTimeOffset startedUtc, DateTimeOffset finishedUtc,
        CancellationToken cancellationToken)
    {
        var drafts = new List<Draft>();
        var events = batch.Events.OrderBy(static item => item.TimestampUtc).ToArray();
        var reports = IndexReports(events, cancellationToken);
        foreach (var anchor in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var rule in rules)
            {
                if (rule.RequiresRecurringPattern || !rule.AppliesTo(anchor)) continue;
                var nearby = Window(events, anchor.TimestampUtc, rule.CorrelationWindow);
                var matchingReports = ReportsFor(reports[rule], rule, anchor);
                var candidates = OccurrenceCandidates(nearby, matchingReports);
                var context = new RuleContext(nearby, events, batch.Coverage)
                {
                    ReportCandidates = matchingReports,
                    OccurrenceCandidates = candidates
                };
                if (!rule.RequirementsMet(anchor, context)) continue;
                var related = nearby.Where(item => rule.IsRelated(anchor, item) && (!rule.SameOccurrence(anchor, item) ||
                        rule.SameOccurrence(anchor, item, candidates)))
                    .Concat(matchingReports.Where(item => rule.IsRelatedByReportIdentity(anchor, item, candidates)))
                    .Append(anchor)
                    .DistinctBy(static item => item.Id).ToList();
                var finding = rule.Evaluate(anchor, related);
                var draft = drafts.Find(item => item.Rule.Category == rule.Category &&
                    rule.SameOccurrence(item.Anchor, anchor, candidates));
                if (draft is null)
                {
                    draft = new Draft(rule, anchor);
                    drafts.Add(draft);
                }
                draft.Findings.Add(finding);
                draft.Events.AddRange(related);
                foreach (var item in nearby.Where(item => rule.IsArtifactCandidate(anchor, item)))
                    draft.ArtifactCandidates.TryAdd(item.SourceReference, item);
                foreach (var item in candidates.Where(item => rule.IsUnassignedReport(anchor, item, candidates)))
                    draft.UnassignedReports.Add(item.Id);
                draft.ExtraEvidence.AddRange(rule.CoverageEvidence(anchor, context));
            }
        }
        var incidents = drafts.Select(draft => BuildIncident(draft, OccurrenceCandidates(
                Window(events, draft.Anchor.TimestampUtc, draft.Rule.CorrelationWindow),
                ReportsFor(reports[draft.Rule], draft.Rule, draft.Anchor))))
            .OrderByDescending(static incident => incident.StartTimeUtc).ToList();
        var patterns = FindPatterns(incidents, drafts);
        var recurring = patterns.SelectMany(pattern => pattern.IncidentIds).ToHashSet();
        var patternRules = rules.Where(rule => rule.RequiresRecurringPattern).ToLookup(rule => rule.Category);
        var external = batch.Coverage.Any(c => c.SourceType == SourceType.Imported);
        var shared = incidents.SelectMany(incident => incident.DumpArtifacts)
            .GroupBy(artifact => artifact.Path, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < incidents.Count; index++)
        {
            var incident = incidents[index];
            if (recurring.Contains(incident.Id))
            {
                foreach (var rule in patternRules[incident.Category])
                {
                    if (!rule.AppliesTo(incident.AnchorEvent)) continue;
                    var finding = rule.Evaluate(incident.AnchorEvent, incident.SourceEvents);
                    incidents[index] = incident = incident with
                    {
                        Findings = [.. incident.Findings, finding],
                        Severity = finding.Severity > incident.Severity ? finding.Severity : incident.Severity
                    };
                }
            }
            if (external) incidents[index] = incident = incident with { FromImportedReport = true };
            if (incident.DumpArtifacts.Any(artifact => shared.Contains(artifact.Path)))
                incidents[index] = incident with
                {
                    DumpArtifacts = incident.DumpArtifacts.Select(artifact => artifact with { IsShared = shared.Contains(artifact.Path) }).ToArray()
                };
        }
        return new ScanResult(incidents, batch.Coverage, startedUtc, finishedUtc)
        {
            Patterns = patterns,
            DisplayResetTimesUtc = TrialSignal.DisplayResetTimes(batch)
        };
    }

    private static RecurringPattern[] FindPatterns(List<Incident> incidents, List<Draft> drafts)
    {
        // A WER or Reliability record may have a different signature from its anchor.
        // Only consolidated episodes count. An identity still shared by several anchors
        // after correlation is ambiguous, not evidence for separate occurrences.
        var ambiguous = drafts.Where(d => d.Rule.Category == IncidentCategory.ApplicationCrash)
            .GroupBy(d => (Host: d.Anchor.MachineScope().ToUpperInvariant(), Report: d.Rule.CorrelationReportIdentity(d.Anchor)))
            .Where(g => g.Key.Report.HasValue && g.Count() > 1)
            .SelectMany(g => g.Select(d => d.Anchor.Id)).ToHashSet();
        return incidents.Where(static incident => incident.Findings.Any(finding =>
                finding.Disposition is not FindingDisposition.Expected and not FindingDisposition.Suppressed))
            .Where(i => i.Category != IncidentCategory.ApplicationCrash || !ambiguous.Contains(i.AnchorEvent.Id) &&
                !i.AnchorEvent.Field("TimestampBasis").Equals("FileWriteTime", StringComparison.OrdinalIgnoreCase))
            .GroupBy(static i => (i.Category, i.Signature,
                Host: i.Category == IncidentCategory.ApplicationCrash ? i.AnchorEvent.MachineScope().ToUpperInvariant() : ""))
            .Where(static group => group.Count() > 1)
            .Select(static group => new RecurringPattern(group.Key.Signature, group.Key.Category,
                group.Select(static incident => incident.Id).ToArray())).ToArray();
    }

    private Dictionary<IDiagnosticRule, Dictionary<Guid, NormalizedEvent[]>> IndexReports(NormalizedEvent[] events, CancellationToken token)
    {
        var indices = new Dictionary<IDiagnosticRule, Dictionary<Guid, NormalizedEvent[]>>();
        foreach (var rule in rules.Distinct())
        {
            token.ThrowIfCancellationRequested();
            var groups = events.Select(item =>
                {
                    token.ThrowIfCancellationRequested();
                    return (Event: item, Identity: rule.CorrelationReportIdentity(item));
                })
                .Where(item => item.Identity.HasValue).GroupBy(item => item.Identity!.Value);
            indices.Add(rule, groups.Where(group => group.Skip(1).Any()).ToDictionary(group => group.Key,
                group => group.Select(item => item.Event).ToArray()));
        }
        return indices;
    }

    private static NormalizedEvent[] ReportsFor(Dictionary<Guid, NormalizedEvent[]> index, IDiagnosticRule rule, NormalizedEvent anchor) =>
        rule.CorrelationReportIdentity(anchor) is { } key && index.TryGetValue(key, out var matches) ? matches : [];

    private static IReadOnlyList<NormalizedEvent> OccurrenceCandidates(IReadOnlyList<NormalizedEvent> nearby, NormalizedEvent[] reports) =>
        reports.Length == 0 ? nearby : nearby.Concat(reports).DistinctBy(item => item.Id).ToArray();

    private static List<NormalizedEvent> Window(NormalizedEvent[] events, DateTimeOffset anchor, TimeSpan size)
    {
        var from = anchor - size;
        var to = anchor + size;
        var low = 0;
        var high = events.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (events[middle].TimestampUtc < from) low = middle + 1;
            else high = middle;
        }
        var result = new List<NormalizedEvent>();
        for (var index = low; index < events.Length && events[index].TimestampUtc <= to; index++) result.Add(events[index]);
        return result;
    }

    private static Incident BuildIncident(Draft draft, IReadOnlyList<NormalizedEvent> nearby)
    {
        var events = draft.Events.DistinctBy(static item => item.Id).OrderBy(static item => item.TimestampUtc).ToList();
        var relations = new List<EventRelation>();
        var evidence = events.Select(source =>
        {
            var same = draft.Rule.SameOccurrence(draft.Anchor, source, nearby);
            if (source.Id != draft.Anchor.Id)
            {
                if (same) relations.Add(new EventRelation(source.Id, draft.Anchor.Id,
                    source.SourceType == SourceType.Reliability ? RelationKind.DerivedFrom :
                    (draft.Rule.CorrelationReportIdentity(source) is { } identity && identity == draft.Rule.CorrelationReportIdentity(draft.Anchor) ||
                     source.Field("ReportId").Length > 0 && string.Equals(source.Field("ReportId"), draft.Anchor.Field("ReportId"), StringComparison.OrdinalIgnoreCase))
                        ? RelationKind.SameReport : RelationKind.SameSignature));
                else if (source.TimestampUtc < draft.Anchor.TimestampUtc)
                    relations.Add(new EventRelation(source.Id, draft.Anchor.Id, RelationKind.Precedes));
            }
            return new Evidence(EvidenceKind.Positive, $"{source.SourceType}.{source.Channel}", "evidence.recorded",
                source.SourceReference, source, same ? draft.Anchor.Id.ToString() : source.Id.ToString());
        }).Concat(draft.ExtraEvidence).DistinctBy(static item => (item.Kind, item.Provenance, item.LocalizationKey)).ToList();
        var findings = draft.Findings.GroupBy(static item => item.RuleId)
            .Select(static group => group.MinBy(static item => item.Strength)!).ToList();
        var artifacts = events.Where(item => item.SourceType == SourceType.CrashArtifact)
            .Concat(draft.ArtifactCandidates.Values).DistinctBy(item => item.SourceReference, StringComparer.OrdinalIgnoreCase)
            .Select(item => new DumpArtifact(item.Id, item.SourceReference,
                Enum.TryParse<DumpOrigin>(item.Field("DumpOrigin"), out var origin) ? origin : DumpOrigin.Application))
            .ToArray();
        return new Incident(Guid.NewGuid(), draft.Anchor.TimestampUtc, draft.Anchor.TimestampUtc,
            draft.Rule.Category, findings.Max(static item => item.Severity), draft.Anchor, evidence, findings,
            events, [], draft.Rule.BuildSignature(draft.Anchor)) { Relations = relations, ArtifactCandidateCount = draft.ArtifactCandidates.Count, DumpArtifacts = artifacts, UnassignedReportCount = draft.UnassignedReports.Count };
    }

    private sealed class Draft(IDiagnosticRule rule, NormalizedEvent anchor)
    {
        public IDiagnosticRule Rule { get; } = rule;
        public NormalizedEvent Anchor { get; } = anchor;
        public List<NormalizedEvent> Events { get; } = [];
        public List<Finding> Findings { get; } = [];
        public HashSet<Guid> UnassignedReports { get; } = [];
        public Dictionary<string, NormalizedEvent> ArtifactCandidates { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<Evidence> ExtraEvidence { get; } = [];
    }
}
