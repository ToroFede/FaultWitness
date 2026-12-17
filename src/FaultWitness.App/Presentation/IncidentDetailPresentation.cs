using System.ComponentModel;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;

namespace FaultWitness.App.Presentation;

/// <summary>Lossless presentation of an existing incident. Never evaluates rules or ranks evidence/actions.</summary>
public sealed partial class IncidentDetailPresentation : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public Incident Incident { get; private set; } = null!;
    public LocalizedLabels Text { get; private set; } = new(new LocalizationService());
    public string Title { get; private set; } = string.Empty;
    public string ObservedSummary { get; private set; } = string.Empty;
    public string Metadata { get; private set; } = string.Empty;
    public string Subject { get; private set; } = string.Empty;
    public string Source { get; private set; } = string.Empty;
    public string RecordedAt { get; private set; } = string.Empty;
    public string Recurrence { get; private set; } = string.Empty;
    public string BestNextStep { get; private set; } = string.Empty;
    public IReadOnlyList<string> ActionKeys { get; private set; } = [];
    public IReadOnlyList<DiagnosticFactProjection> EssentialFacts { get; private set; } = [];
    public IReadOnlyList<DiagnosticFactProjection> TechnicalFacts { get; private set; } = [];
    public IReadOnlyList<IncidentSourceProjection> DiagnosticSources { get; private set; } = [];
    public string DiagnosticSourcesTitle { get; private set; } = string.Empty;
    public IReadOnlyList<string> Interpretations { get; private set; } = [];
    public IReadOnlyList<string> Limitations { get; private set; } = [];
    public IReadOnlyList<string> Hypotheses { get; private set; } = [];
    public IReadOnlyList<string> OtherActions { get; private set; } = [];
    public IReadOnlyList<IncidentEvidenceGroupProjection> EvidenceGroups { get; private set; } = [];
    private EventRecordPresentation[]? timelineRows;
    private EventRecordPresentation[]? technicalRows;
    public IReadOnlyList<EventRecordPresentation> TimelineRows => timelineRows ??= Incident is null ? [] :
        Incident.SourceEvents.OrderBy(item => item.TimestampUtc).Select(item => Record(item, labels!, true)).ToArray();
    public IReadOnlyList<EventRecordPresentation> TechnicalRows => technicalRows ??= Incident is null ? [] :
        Incident.SourceEvents.Select(item => Record(item, labels!, false)).ToArray();
    public IReadOnlyList<DiagnosticCoverageProjection> CoverageRows { get; private set; } = [];
    public IReadOnlyList<string> CoverageLimitations { get; private set; } = [];
    public string TimelineTitle { get; private set; } = string.Empty;
    public string ChangeSummary { get; private set; } = string.Empty;
    public IReadOnlyList<string> ChangeNotes { get; private set; } = [];
    public IReadOnlyList<ChangeRowPresentation> RelevantChanges { get; private set; } = [];
    public IReadOnlyList<ChangeRowPresentation> LowChanges { get; private set; } = [];
    public IReadOnlyList<string> ChangeCoverage { get; private set; } = [];
    public string FirstLatest { get; private set; } = string.Empty;
    public string ReportContext { get; private set; } = string.Empty;
    public string TechnicalContext { get; private set; } = string.Empty;
    public CrashComparison? Comparison { get; private set; }
    public bool HasComparison => Comparison is not null;
    public bool HasPattern { get; private set; }
    public IReadOnlyList<DumpArtifactPresentation> DumpArtifacts { get; private set; } = [];
    public bool ShowDumpPanel { get; private set; }
    public bool HasNoDumpArtifacts => DumpArtifacts.Count == 0;
    public bool DumpReading { get; private set; }
    public bool DumpIdle => !DumpReading;
    public bool AnimateDumpProgress { get; private set; }
    public void SetDumpReading(bool reading)
    {
        if (DumpReading == reading) return;
        DumpReading = reading;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DumpReading)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DumpIdle)));
    }

    public bool HasHypotheses => Hypotheses.Count > 0;
    public bool HasOtherActions => OtherActions.Count > 0;
    public bool HasLowChanges => LowChanges.Count > 0;
    public bool HasNoCoverage => CoverageRows.Count == 0;
    public bool HasCoverageLimitations => CoverageLimitations.Count > 0;
    public bool HasEssentialFacts => EssentialFacts.Count > 0;
    public bool HasTechnicalFacts => TechnicalFacts.Count > 0;
    public bool HasDiagnosticFacts => HasEssentialFacts || HasTechnicalFacts;
    public bool HasDiagnosticSources => DiagnosticSources.Count > 0;
    public string PriorityLabel { get; private set; } = string.Empty;
    public bool NeedsAttention { get; private set; }
    public bool WorthKnowing { get; private set; }
    private string? ProcessName => EssentialFacts.FirstOrDefault(item => item.Label == Text["DetailApplicationExecutable"])?.Value;
    public string Headline => ProcessName ?? Title;
    public bool ShowSubject => ProcessName is null;

    public void Refresh(IncidentRow row, ScanResult result, LocalizationService text, string origin, bool canInspectDumps = false,
        bool animateDumpProgress = true, IReadOnlySet<Guid>? searchIds = null, bool imported = false)
    {
        Incident = row.Incident;
        (guidedOrigin, guidedImport) = (origin, imported);
        Text = new(text);
        PriorityLabel = row.PriorityText;
        NeedsAttention = row.Priority == AttentionLevel.Attention;
        WorthKnowing = row.Priority == AttentionLevel.Knowing;
        Title = row.Title;
        Subject = row.Identity.Subject;
        Source = row.Identity.Source + (row.Identity.EventIdentity.Length == 0 ? string.Empty : " · " + row.Identity.EventIdentity);
        RecordedAt = text.Format("IncidentRecordedAt", Incident.AnchorEvent.TimestampUtc.ToLocalTime().ToString("G", text.Culture));
        Metadata = row.Strength + " · " + origin;
        var diagnostic = IncidentDiagnosticSummary.Build(Incident, result.Coverage, text, EvidencePresentation.FriendlyEvent);
        ObservedSummary = diagnostic.ObservedSummary;
        ActionKeys = diagnostic.ActionKeys;
        BestNextStep = ActionKeys.Count == 0 ? text.Get("NoActionAvailable") : text.Get(ActionKeys[0]);
        InitializeAssessment(result, diagnostic, text, searchIds, imported);
        if (Comparison is not null || Analysis.Hypotheses.Count > 0 || Incident.Category is IncidentCategory.ApplicationHang or IncidentCategory.Power ||
            Incident.Category == IncidentCategory.ApplicationCrash && ActionKeys.Contains(CrashComparison.Action))
            BestNextStep = imported ? IncidentDifferential.ForReport(Analysis.PriorityCheck, text) : Analysis.PriorityCheck;
        OtherActions = ActionKeys.Skip(1).Select(key =>
            key == CrashComparison.Action && Comparison is not null ? Comparison.FollowUp : text.Get(key)).ToArray();
        Interpretations = diagnostic.Interpretations;
        Limitations = diagnostic.Limitations;
        Hypotheses = diagnostic.Hypotheses;
        EssentialFacts = diagnostic.EssentialFacts;
        TechnicalFacts = diagnostic.TechnicalFacts;
        DiagnosticSources = diagnostic.Sources;
        DiagnosticSourcesTitle = text.Format("DiagnosticSourceRecords", DiagnosticSources.Count);
        EvidenceGroups = diagnostic.EvidenceGroups;
        timelineRows = technicalRows = null;
        TimelineTitle = text.Format("DetailTimelineCount", Incident.SourceEvents.Count);
        CoverageRows = diagnostic.CoverageRows;
        CoverageLimitations = diagnostic.CoverageLimitations;
        var pattern = result.Patterns.FirstOrDefault(item => item.IncidentIds.Contains(Incident.Id));
        HasPattern = pattern is not null;
        var occurrences = pattern is null ? [] : result.Incidents.Where(item => pattern.IncidentIds.Contains(item.Id)).ToArray();
        Recurrence = occurrences.Length > 1 ? text.Format("RecurringCount", occurrences.Length) : string.Empty;
        FirstLatest = occurrences.Length == 0 ? string.Empty : text.Format("FirstLatest",
            occurrences.Min(item => item.StartTimeUtc).ToLocalTime().ToString("g", text.Culture),
            occurrences.Max(item => item.StartTimeUtc).ToLocalTime().ToString("g", text.Culture));
        ReportContext = text.Get(row.SharedReportCount > 1 ? "SharedReportHelp" : "SeparateOccurrence") +
            (row.SharedReportCount > 1 ? " " + row.SharedReport : string.Empty);
        TechnicalContext = ReportContext + (row.DevelopmentContext.Length > 0 ? " " + row.DevelopmentContext : string.Empty);
        ShowDumpPanel = canInspectDumps && (Incident.DumpArtifacts.Count > 0 ||
            Incident.Category is IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang or IncidentCategory.Audio or
                IncidentCategory.BugCheck or IncidentCategory.Graphics);
        AnimateDumpProgress = animateDumpProgress;
        DumpArtifacts = Incident.DumpArtifacts.Select(artifact =>
        {
            var name = Path.GetFileName(artifact.Path);
            var inspection = diagnostic.Dumps.GetValueOrDefault(artifact.Id);
            var initial = text.Get(artifact.IsShared ? "DumpLinkSharedCandidate" : "DumpLinkCandidate");
            return new DumpArtifactPresentation(artifact, name, text.Get("DumpAnalyze"), text.Get("DumpModules"),
                text.Get("DumpAnalyze") + " · " + name, inspection?.Association ?? initial, inspection);
        }).ToArray();
        ProjectChanges(text);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private EventRecordPresentation Record(NormalizedEvent item, LocalizationService text, bool timeline)
    {
        var relation = item.Id == Incident.AnchorEvent.Id ? text.Get("Anchor") :
            Incident.Relations.FirstOrDefault(link => link.From == item.Id || link.To == item.Id) is { } link
                ? text.Get("Relation" + link.Kind) : text.Get("Context");
        var technical = string.Join(Environment.NewLine, new[]
        {
            text.Get("DetailProvider") + ": " + item.Provider, text.Get("DetailChannel") + ": " + item.Channel,
            text.Get("DetailEventId") + ": " + item.EventId, text.Get("DetailRecordId") + ": " + item.Field("OriginalRecordId"),
            text.Get("SourceRecord") + ": " + item.SourceReference,
            "UTC: " + item.TimestampUtc.ToString("O"), text.Get("LocalTime") + ": " + item.TimestampUtc.ToLocalTime().ToString("O")
        }.Concat(item.Fields.Select(pair => pair.Key + ": " + pair.Value)));
        return new(item, timeline ? item.TimestampUtc.ToLocalTime().ToString("T", text.Culture) + " · " +
            EvidencePresentation.FriendlyEvent(item, text) : item.Provider + " / " + item.EventId,
            relation + " · " + text.Get("SourceType" + item.SourceType), technical, item.RawData ?? text.Get("RawUnavailable"), text.Get("RawXml"));
    }

    private void ProjectChanges(LocalizationService text)
    {
        var changes = Incident.RelatedChanges.OrderBy(item => item.Relevance).ThenBy(item => item.OffsetFromFirstObservation.Duration()).ToArray();
        ChangeRowPresentation Project(RelatedSystemChange item) => new(item, ChangePresentation.RowText(item, text),
            ChangePresentation.Details(item, text), text.Get("TechnicalDetails"));
        RelevantChanges = changes.Where(item => item.Relevance != ContextualRelevance.Low).Select(Project).ToArray();
        LowChanges = changes.Where(item => item.Relevance == ContextualRelevance.Low).Select(Project).ToArray();
        var notes = new List<string>();
        if (Incident.ChangeContext is not { } context)
        {
            ChangeSummary = text.Get("ChangesNotExamined");
            ChangeNotes = [ChangeSummary];
            ChangeCoverage = [];
            return;
        }
        var limited = context.Coverage.Count == 0 || context.Coverage.Any(item => item.State != CoverageState.Complete);
        var unavailable = context.Coverage.Count > 0 && context.Coverage.All(item => item.State is CoverageState.Unavailable or CoverageState.AccessDenied or CoverageState.NotSupported);
        ChangeSummary = RelevantChanges.Count > 0 ? text.Format("DetailRelevantChanges", RelevantChanges.Count) : text.Get("NoRelevantChanges");
        if (unavailable) ChangeSummary = (RelevantChanges.Count > 0 ? ChangeSummary + " · " : string.Empty) + text.Get("ChangesUnavailable");
        else if (limited) ChangeSummary += " · " + text.Get("ChangesCoverageIncomplete");
        notes.Add(text.Get("ChangesDisclaimer"));
        notes.Add(text.Format("FirstObservedValue", context.FirstObservedUtc.ToLocalTime().ToString("g", text.Culture), text.Get("FirstObservedBasis" + context.Basis)));
        notes.Add(text.Get(context.IsRecurring ? "ChangesRecurring" : "ChangesNotRecurring"));
        if (RelevantChanges.Count == 0) notes.Add(text.Get("NoRelevantChanges"));
        if (limited) notes.Add(text.Get("ChangesCoverageIncomplete"));
        if (context.TotalChangeCount > changes.Length) notes.Add(text.Format("ChangesSummaryLimited", changes.Length, context.TotalChangeCount));
        notes.Add(text.Get("ChangesCoverageHelp"));
        ChangeNotes = notes;
        ChangeCoverage = context.Coverage.Select(source => ChangePresentation.CoverageText(source, text)).ToArray();
    }
}

public sealed class LocalizedLabels(LocalizationService service)
{
    public string this[string key] => service.Get(key);
}
public sealed record DumpArtifactPresentation(DumpArtifact Artifact, string Name, string Analyze, string ModulesLabel,
    string AccessibleName, string Association, DumpPresentation? Inspection)
{
    public bool HasInspection => Inspection is not null;
    public bool HasModules => Inspection?.Modules.Count > 0;
}

public sealed record EventRecordPresentation(NormalizedEvent Source, string Heading, string Relation, string Technical, string Raw, string RawTitle);
public sealed record ChangeRowPresentation(RelatedSystemChange Source, string Description, string Details, string DetailsTitle);
