using FaultWitness.Core;
using FaultWitness.Export;
using System.ComponentModel;

namespace FaultWitness.App.Presentation;

public sealed class HealthPresentation(MainViewModel viewModel) : PagePresentation
{
    private string? selectedKey;
    private string? expandedKey;
    private bool expansionUpdateInProgress;
    private bool compactLayout;
    private bool expansionInitialized;
    private int? selectedTrendBucketIndex;
    public LocalizedLabels Text { get; private set; } = new(viewModel.Text);
    public IReadOnlyList<HealthGroupPresentation> Groups { get; private set; } = [];
    public IReadOnlyList<CoverageDetailPresentation> CoverageRows { get; private set; } = [];
    public IReadOnlyList<HealthCoverageLanePresentation> CoverageLanes { get; private set; } = [];
    public IReadOnlyList<HealthTrendBucketPresentation> TrendBuckets { get; private set; } = [];
    public IReadOnlyList<TrendBucketPresentation> PlotBuckets => TrendBuckets.Select(bucket => bucket.PlotBucket).ToArray();
    public IReadOnlyList<Guid> SelectedTrendIncidentIds => SelectedTrendBucket?.IncidentIds ?? [];
    public bool HasSelectedTrendIncidents => SelectedTrendIncidentIds.Count > 0;
    public HealthTrendBucketPresentation? SelectedTrendBucket => selectedTrendBucketIndex is { } index && index >= 0 && index < TrendBuckets.Count
        ? TrendBuckets[index] : null;
    public bool HasSelectedTrendBucket => SelectedTrendBucket is not null;
    public string SelectedTrendSummary => SelectedTrendBucket is not { } bucket ? string.Empty :
        bucket.Count == 0 ? Text["DashboardNoIncidentsObserved"] : bucket.SeverityAndMaximumDisplay;
    public HealthTimelineWindow? TimelineWindow { get; private set; }
    public string AnalysisWindowLabel { get; private set; } = string.Empty;
    public string AnalysisWindowSummary { get; private set; } = string.Empty;
    public bool HasAnalysisWindowDifference { get; private set; }
    public string CoverageWindowLabel { get; private set; } = string.Empty;
    public string CoverageHeader { get; private set; } = string.Empty;
    public string TrendWindow { get; private set; } = string.Empty;
    public string WindowNotice { get; private set; } = string.Empty;
    public bool HasWindowNotice => WindowNotice.Length > 0;
    public TimelineCaption TrendCaption { get; private set; } = TimelineCaption.Empty;
    public string TrendDescription { get; private set; } = string.Empty;
    public bool HasTrend => TrendBuckets.Count > 0;
    public bool HasTrendOccurrences => TrendBuckets.Any(bucket => bucket.Count > 0);
    public bool HasNoTrendOccurrences => !HasTrendOccurrences;
    public HealthGroupPresentation? SelectedGroup { get; private set; }
    public string GroupCountSummary { get; private set; } = string.Empty;
    public bool HasAnalysis => viewModel.HasAnalysis;
    public bool IsNoAnalysis => !HasAnalysis;
    public bool HasGroups => Groups.Count > 0;
    public bool HasCoverage => CoverageRows.Count > 0;
    public bool IsCompactLayout => compactLayout;
    public bool HasNoGroups => HasAnalysis && Groups.Count == 0;
    public string OverallStatus { get; private set; } = string.Empty;
    public string OverallStatusKind { get; private set; } = "unknown";
    public bool OverallProblem => OverallStatusKind == "problem";
    public bool OverallAttention => OverallStatusKind == "attention";
    public bool OverallReady => OverallStatusKind == "ready";
    public bool OverallUnknown => OverallStatusKind == "unknown";
    public string CoverageSummary { get; private set; } = string.Empty;
    public string IntervalHeading => Text["DashboardSelectedInterval"] + " · " + OverviewLabels.AllFamilies(viewModel.Text.Culture);
    public string FamilyIncidentsLabel => OverviewLabels.FamilyIncidents(viewModel.Text.Culture);
    public string EvidenceHeading => SelectedGroup?.Review.Value?.HasRecordedStopCode == true
        ? OverviewLabels.CodeFound(viewModel.Text.Culture) : viewModel.Text.Get("TrackAlreadyChecked");
    public bool HasSelection => SelectedGroup is not null;
    public bool HasLimitations => SelectedGroup?.Limitations.Count > 0;

    public void Refresh()
    {
        Text = new(viewModel.Text);
        TimelineWindow = !viewModel.HasAnalysis ? null : HealthTimelinePresentation.ResolveWindow(viewModel.DisplayedAnalysisFromUtc,
            viewModel.DisplayedAnalysisToUtc, viewModel.IsImported, viewModel.Result.Coverage, viewModel.AllRows);
        var window = TimelineWindow;
        var groups = BuildGroups(viewModel, viewModel.AllRows, window);
        Groups = groups;
        GroupCountSummary = viewModel.Text.Get("DashboardIncidentUnit") + "  " + viewModel.AllRows.Count.ToString(viewModel.Text.Culture)
            + "   ·   " + viewModel.Text.Get("HealthRecordCount") + "  "
            + viewModel.AllRows.SelectMany(row => row.Incident.SourceEvents).Select(e => e.Id).Distinct().Count().ToString(viewModel.Text.Culture);
        selectedKey = viewModel.SelectedHealthGroupKey ?? selectedKey;
        SelectedGroup = (selectedKey is null ? null : Array.Find(groups, item => item.Key == selectedKey)) ??
            (groups.Length == 0 ? null : groups[0]);
        selectedKey = SelectedGroup?.Key;
        if (!expansionInitialized && groups.Length > 0)
        {
            expandedKey = SelectedGroup?.Key;
            expansionInitialized = true;
        }
        if (expandedKey is not null && groups.All(item => item.Key != expandedKey)) expandedKey = null;
        foreach (var group in groups)
        {
            group.IsCompactLayout = compactLayout;
            group.IsSelected = group.Key == selectedKey;
            group.IsExpanded = group.Key == expandedKey;
        }
        CoverageRows = viewModel.Result.Coverage.Select(source => CoverageDetailPresentation.From(source, viewModel.Text)).ToArray();
        CoverageLanes = window is null ? [] : HealthTimelinePresentation.BuildCoverageLanes(CoverageRows, window, viewModel.Text);
        var preferredBucket = selectedTrendBucketIndex;
        if (preferredBucket is null || window is null || !window.HasDisplayInterval)
            preferredBucket = viewModel.AllRows.Count == 0 || window is null || !window.HasDisplayInterval
                ? null : window.BucketIndex(viewModel.AllRows.OrderByDescending(row => row.Incident.StartTimeUtc).First().Incident.StartTimeUtc,
                    window.IsPointInterval ? 1 : 8);
        TrendBuckets = window is null ? [] : HealthTimelinePresentation.BuildTrendBuckets(viewModel.AllRows,
            window, viewModel.Result.Coverage, viewModel.Text, preferredBucket);
        selectedTrendBucketIndex = preferredBucket is { } index && index < TrendBuckets.Count ? index : null;
        if (selectedTrendBucketIndex is null && TrendBuckets.Count > 0 && viewModel.AllRows.Count > 0)
        {
            selectedTrendBucketIndex = TrendBuckets.LastOrDefault(bucket => bucket.Count > 0)?.Index;
            TrendBuckets = HealthTimelinePresentation.BuildTrendBuckets(viewModel.AllRows, window!,
                viewModel.Result.Coverage, viewModel.Text, selectedTrendBucketIndex);
        }
        AnalysisWindowLabel = window is { HasKnownAnalysisInterval: true, AnalysisStartUtc: { } rangeStart, AnalysisEndUtc: { } rangeEnd }
            ? HealthTimelinePresentation.FormatLocalInterval(rangeStart.ToLocalTime(), rangeEnd.ToLocalTime(), viewModel.Text.Culture)
            : viewModel.Text.Get("NotAvailable");
        AnalysisWindowSummary = window is { HasKnownAnalysisInterval: true, HasDisplayInterval: true,
            AnalysisStartUtc: { } sameStart, AnalysisEndUtc: { } sameEnd,
            DisplayStartUtc: { } sameDisplayStart, DisplayEndUtc: { } sameDisplayEnd } &&
            sameStart == sameDisplayStart && sameEnd == sameDisplayEnd
                ? viewModel.Text.Get("HealthWindowMatches")
                : viewModel.Text.Format("HealthAnalysisWindow", AnalysisWindowLabel);
        HasAnalysisWindowDifference = !(window is { HasKnownAnalysisInterval: true, HasDisplayInterval: true,
            AnalysisStartUtc: { } matchingStart, AnalysisEndUtc: { } matchingEnd,
            DisplayStartUtc: { } matchingDisplayStart, DisplayEndUtc: { } matchingDisplayEnd } &&
            matchingStart == matchingDisplayStart && matchingEnd == matchingDisplayEnd) &&
            window is { } currentWindow && (currentWindow.HasKnownAnalysisInterval || currentWindow.HasDisplayInterval);
        TrendWindow = window is { HasDisplayInterval: true, DisplayStartUtc: { } displayStart, DisplayEndUtc: { } displayEnd }
            ? viewModel.Text.Format("HealthWindowDisplayed", HealthTimelinePresentation.FormatLocalInterval(
                displayStart.ToLocalTime(), displayEnd.ToLocalTime(), viewModel.Text.Culture))
            : viewModel.Text.Format("HealthWindowDisplayed", viewModel.Text.Get("NotAvailable"));
        CoverageWindowLabel = window is { HasDisplayInterval: true }
            ? viewModel.Text.Get("TimelineCoverageScale")
            : viewModel.Text.Get("IntervalUnknown");
        CoverageHeader = viewModel.Text.Get("SourceCoverage") + (window is { HasDisplayInterval: true }
            ? " · " + CoverageWindowLabel : string.Empty);
        WindowNotice = window is { IncludesIncidentsOutsideAnalysisInterval: true }
            ? viewModel.Text.Format("HealthWindowExtended", window.OutsideIncidentCount.ToString(viewModel.Text.Culture))
            : window is { HasKnownAnalysisInterval: false, HasDisplayInterval: true }
                ? viewModel.Text.Get("HealthWindowFromOccurrences") : string.Empty;
        TrendCaption = TimelineCaption.Create(viewModel.Text, TrendBuckets.Select(bucket => bucket.Count).ToArray(),
            window?.SpanTicks ?? 0, calendar: false, filtered: false);
        TrendDescription = viewModel.Text.Get("TimelineBarGuide");
        if (!HasAnalysis) { OverallStatus = viewModel.Text.Get("HealthNotExamined"); OverallStatusKind = "unknown"; }
        else if (Groups.Any(item => item.StatusKind == "problem")) { OverallStatus = viewModel.Text.Get("HealthProblemsObserved"); OverallStatusKind = "problem"; }
        else if (Groups.Any(item => item.StatusKind == "attention")) { OverallStatus = viewModel.Text.Get("HealthAttentionObserved"); OverallStatusKind = "attention"; }
        else if (viewModel.Result.Coverage.Count == 0 || viewModel.Result.Coverage.Any(item => item.State != CoverageState.Complete)) { OverallStatus = viewModel.Text.Get("HealthInsufficient"); OverallStatusKind = "unknown"; }
        else { OverallStatus = viewModel.Text.Get("HealthCovered"); OverallStatusKind = "ready"; }
        CoverageSummary = CoverageRows.Count == 0 ? viewModel.Text.Get("CoverageNotChecked") :
            string.Join(" · ", CoverageRows.Select(item => item.Name + ": " + item.State));
        Changed();
    }

    public void Select(HealthGroupPresentation? group)
    {
        if (group is null || SelectedGroup?.Key == group.Key) return;
        selectedKey = group.Key;
        SelectedGroup = group;
        foreach (var item in Groups) item.IsSelected = item.Key == group.Key;
        Changed();
        viewModel.SelectHealthGroup(group.Key);
    }

    public void SetCompactLayout(bool compact)
    {
        if (compactLayout == compact) return;
        compactLayout = compact;
        foreach (var group in Groups) group.IsCompactLayout = compact;
        Changed();
    }

    public void SetExpanded(string? key)
    {
        if (expansionUpdateInProgress) return;
        if (key is not null && Groups.All(item => item.Key != key)) return;
        if (expandedKey == key) return;
        expansionUpdateInProgress = true;
        try
        {
            expandedKey = key;
            foreach (var group in Groups) group.IsExpanded = group.Key == key;
        }
        finally { expansionUpdateInProgress = false; }
        Changed();
    }

    public static HealthGroupPresentation[] BuildGroups(MainViewModel viewModel, IReadOnlyList<IncidentRow> rows)
        => BuildGroups(viewModel, rows, null);

    public static HealthGroupPresentation[] BuildGroups(MainViewModel viewModel, IReadOnlyList<IncidentRow> rows,
        HealthTimelineWindow? window)
    {
        var text = viewModel.Text;
        var groups = new List<HealthGroupPresentation>();
        foreach (var family in IncidentFamilyGrouping.Build(viewModel.Result, rows))
        {
            var title = family.IsCategoryFamily
                ? text.Format("HealthCategoryFamily", text.Get("Category" + family.Category))
                : family.IsRecurringPattern ? text.Format("HealthRecurringPattern", text.Get("Category" + family.Category)) : family.Rows[0].Title;
            groups.Add(HealthGroupPresentation.Create(family.Key, title, family.Rows.ToArray(), viewModel, text,
                family.IsCategoryFamily, window));
        }
        return groups.OrderBy(item => item.StatusKind switch { "problem" => 0, "attention" => 1, "ready" => 2, _ => 3 })
            .ThenByDescending(item => item.SortTimeUtc).ToArray();
    }

    public void SelectTrendBucket(int index)
    {
        if (index < 0 || index >= TrendBuckets.Count || selectedTrendBucketIndex == index) return;
        selectedTrendBucketIndex = index;
        TrendBuckets = TrendBuckets.Select(bucket => bucket.IsSelected == (bucket.Index == index)
            ? bucket : bucket with { IsSelected = bucket.Index == index }).ToArray();
        Changed(nameof(TrendBuckets));
        Changed(nameof(PlotBuckets));
        Changed(nameof(SelectedTrendBucket));
        Changed(nameof(SelectedTrendIncidentIds));
        Changed(nameof(HasSelectedTrendIncidents));
        Changed(nameof(HasSelectedTrendBucket));
        Changed(nameof(SelectedTrendSummary));
    }
}

public sealed record IncidentFamilyGroup(string Key, IncidentCategory Category, bool IsRecurringPattern,
    bool IsCategoryFamily, IReadOnlyList<IncidentRow> Rows);

public static class IncidentFamilyGrouping
{
    public static IncidentFamilyGroup[] Build(ScanResult result, IReadOnlyList<IncidentRow> rows)
    {
        var byId = rows.ToDictionary(row => row.Incident.Id);
        var assigned = new HashSet<Guid>();
        var groups = new List<IncidentFamilyGroup>();
        foreach (var pattern in result.Patterns.OrderBy(item => item.Category).ThenBy(item => item.Signature, StringComparer.Ordinal))
        {
            var members = pattern.IncidentIds.Distinct().Where(id => byId.ContainsKey(id) && !assigned.Contains(id))
                .Select(id => byId[id]).ToArray();
            if (members.Length < 2) continue;
            var key = result.Coverage.Any(source => source.SourceType == SourceType.Imported)
                ? "pattern:" + pattern.IncidentIds[0].ToString("N") : "pattern:" + pattern.Signature;
            groups.Add(new IncidentFamilyGroup(key, pattern.Category, true, false, members));
            assigned.UnionWith(members.Select(row => row.Incident.Id));
        }
        foreach (var family in rows.Where(row => !assigned.Contains(row.Incident.Id)).GroupBy(row => row.Incident.Category).OrderBy(group => group.Key))
        {
            var members = family.OrderByDescending(row => row.Incident.StartTimeUtc).ToArray();
            groups.Add(members.Length == 1
                ? new IncidentFamilyGroup("incident:" + members[0].Incident.Id.ToString("N"), family.Key, false, false, members)
                : new IncidentFamilyGroup("category:" + family.Key, family.Key, false, true, members));
        }
        return groups.OrderByDescending(group => group.Rows.Max(row => row.Incident.StartTimeUtc)).ToArray();
    }
}

public sealed record HealthGroupPresentation(string Key, string Title, int IncidentCount, int AssociatedRecords,
    string LastOccurrence, string Status, string StatusKind, string SeveritySummary, string ObservedSeverity,
    string Summary, Lazy<EpisodeAssessment?> Review, string Unavailable, string SourceSummary, IReadOnlyList<string> Limitations, IReadOnlyList<IncidentRow> Occurrences,
    IReadOnlyList<HealthTimelineMarkerPresentation> TimelineMarkers, string TimelineAccessibleName,
    string FactsLabel, string LimitationsLabel, string ExpandLabel, string CollapseLabel, string SelectedLabel,
    string CompactSummary, bool IsCategoryFamily, DateTimeOffset? SortTimeUtc) : INotifyPropertyChanged
{
    public string NextCheck => Review.Value?.PriorityCheck ?? Unavailable;
    public string CheckedEvidence => Review.Value?.CheckResult ?? string.Empty;
    public bool HasCheckedEvidence => CheckedEvidence.Length > 0;
    private bool isExpanded;
    private bool isSelected;
    private bool isCompactLayout;
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsCompactLayout
    {
        get => isCompactLayout;
        set
        {
            if (isCompactLayout == value) return;
            isCompactLayout = value;
            PropertyChanged?.Invoke(this, new(nameof(IsCompactLayout)));
        }
    }
    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (isExpanded == value) return;
            isExpanded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
            PropertyChanged?.Invoke(this, new(nameof(ExpansionAccessibleName)));
        }
    }
    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (isSelected == value) return;
            isSelected = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
            PropertyChanged?.Invoke(this, new(nameof(SelectedAccessibleHint)));
        }
    }
    public string ExpansionAccessibleName => (IsExpanded ? CollapseLabel : ExpandLabel) + " · " + Title;
    public string SelectedAccessibleHint => IsSelected ? SelectedLabel : string.Empty;
    public string RecurrenceLabel { get; init; } = string.Empty;
    public string ObservedSeverityLabel { get; init; } = string.Empty;
    public bool HasLimitations => Limitations.Count > 0;
    public bool IsProblem => StatusKind == "problem";
    public bool IsAttention => StatusKind == "attention";
    public bool IsReady => StatusKind == "ready";
    public bool IsUnknown => StatusKind == "unknown";
    public IncidentRow? Latest => Occurrences.Count == 0 ? null : Occurrences[0];
    public string AccessibleName => Title + " · " + IncidentCount + " · " + Status + " · " + SeveritySummary + " · " + LastOccurrence + " · " + TimelineAccessibleName;

    public static HealthGroupPresentation Create(string key, string title, IReadOnlyList<IncidentRow> rows,
        MainViewModel viewModel, FaultWitness.Localization.LocalizationService text, bool categoryFamily = false,
        HealthTimelineWindow? sharedWindow = null)
    {
        var distinct = rows.DistinctBy(row => row.Incident.Id).OrderByDescending(row => row.Incident.StartTimeUtc).ToArray();
        var latest = distinct.Length == 0 ? null : distinct[0];
        if (latest?.Incident.Category is IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang)
        {
            var names = distinct.Select(r => (r.Incident.AnchorEvent.Process ?? "").Replace('\\', '/').Split('/')[^1])
                .Distinct(latest.Incident.AnchorEvent.Platform == "Windows" ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
                .Take(2).ToArray();
            if (names.Length == 1 && FollowUpCase.ValidAppName(names[0]) &&
                !title.Contains(names[0], StringComparison.OrdinalIgnoreCase)) title = names[0] + " · " + title;
        }
        var complete = viewModel.Result.Coverage.Count > 0 && viewModel.Result.Coverage.All(item => item.State == CoverageState.Complete);
        var priority = distinct.Min(row => row.Priority);
        var (statusKey, kind) = priority switch
        {
            AttentionLevel.Attention => ("HealthSignificant", "problem"),
            AttentionLevel.Knowing => ("HealthAttention", "attention"),
            _ when complete => ("HealthCovered", "ready"),
            _ => ("HealthInsufficient", "unknown")
        };
        var diagnostic = latest is null ? null : IncidentDiagnosticSummary.Build(latest.Incident,
            viewModel.Result.Coverage, text, EvidencePresentation.FriendlyEvent);
        var snapshot = viewModel.Result;
        // The dashboard also builds these groups. Evaluate only the family that is opened.
        var review = new Lazy<EpisodeAssessment?>(() => latest is null ? null :
            IncidentDifferential.Evaluate(latest.Incident, snapshot, text));
        var sourceNames = distinct.SelectMany(row => row.Incident.SourceEvents.Select(source => text.Get("SourceType" + source.SourceType)))
            .Distinct(StringComparer.CurrentCulture).ToArray();
        var limitation = diagnostic?.CoverageLimitations ?? [];
        var timelineWindow = sharedWindow ?? HealthTimelinePresentation.ResolveWindow(null, null, false, [], distinct);
        var timeline = HealthTimelinePresentation.BuildMarkers(distinct, timelineWindow, text.Culture);
        var summary = categoryFamily ? text.Format("HealthFamilySummary", distinct.Length) : latest?.Assessment ?? text.Get("NoAnalysis");
        var highestSeverity = distinct.Max(row => row.Incident.Severity);
        var lastOccurrence = latest?.Incident.StartTimeUtc.ToLocalTime().ToString("g", text.Culture) ?? text.Get("NotAvailable");
        var compactSummary = text.Get("HealthOccurrenceCount") + ": " + distinct.Length + " · " +
            text.Get("HealthLastOccurrence") + ": " + lastOccurrence;
        return new HealthGroupPresentation(key, title, distinct.Select(row => row.Incident.Id).Distinct().Count(),
            distinct.Sum(row => row.Incident.SourceEvents.Count), lastOccurrence,
            text.Get(statusKey), kind, text.Format("HealthHighestSeverity", text.Get("Severity" + highestSeverity)), text.Get("Severity" + highestSeverity), summary,
            review, text.Get("NoActionAvailable"),
            sourceNames.Length == 0 ? text.Get("CoverageNotChecked") : string.Join(" · ", sourceNames),
            limitation, distinct, timeline, timeline.Length == 0 ? string.Empty :
                text.Format("HealthTimelineSummary", distinct.Length, timeline.Length),
            text.Get("DetailDiagnosticFacts"), text.Get("DiagnosticLimitations"), text.Get("HealthExpandGroup"),
            text.Get("HealthCollapseGroup"), text.Get("HealthSelectedFamily"), compactSummary, categoryFamily, latest?.Incident.StartTimeUtc)
        { RecurrenceLabel = text.Get("HealthRecurrence"), ObservedSeverityLabel = text.Get("HealthObservedSeverity") };
    }

}
