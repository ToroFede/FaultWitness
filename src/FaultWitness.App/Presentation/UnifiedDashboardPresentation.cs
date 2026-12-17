using System.Globalization;
using FaultWitness.Core;
using FaultWitness.Export;

namespace FaultWitness.App.Presentation;

public sealed partial class HomePresentation
{
    public DashboardMode Mode => viewModel.DashboardMode;
    public bool IsEssential => Mode == DashboardMode.Essential;
    public bool IsAdvanced => Mode == DashboardMode.Advanced;
    public string DashboardPageTitle => viewModel.Text.Get(viewModel.IsImported
        ? IsAdvanced ? "ReportAdvanced" : "ReportTitle" : IsAdvanced ? "DashboardAdvancedTitle" : "DashboardTitle");
    public bool CanScanFromDashboard => !viewModel.IsImported;
    public int RangeDays => viewModel.DashboardRangeDays;
    public string RangeLabel => viewModel.Text.Get("DashboardRange" + RangeDays);
    public string AnalyzeRangeLabel => viewModel.Text.Format("DashboardAnalyzeRange", RangeLabel);
    public IReadOnlyList<string> CategoryOptions => [viewModel.Text.Get("AllCategories"), .. Enum.GetValues<IncidentCategory>().Select(value => viewModel.Text.Get("Category" + value))];
    public int CategoryIndex => viewModel.Filter.Category is { } category ? (int)category + 1 : 0;
    public IReadOnlyList<string> PriorityOptions => [viewModel.Text.Get("All"), viewModel.Text.Get("PriorityAttention"), viewModel.Text.Get("PriorityKnowing"), viewModel.Text.Get("PriorityBackground")];
    public int PriorityIndex => viewModel.Filter.Priority is { } priority ? (int)priority + 1 : 0;
    public IReadOnlyList<IncidentRow> DashboardIncidents => IsEssential
        ? RowsInRange(viewModel.FilteredRows).Where(row => row.Priority != AttentionLevel.Background).OrderBy(row => row.Priority).ThenByDescending(row => row.Incident.StartTimeUtc).Take(6).ToArray()
        : RowsInRange(viewModel.FilteredRows);
    public IReadOnlyList<HealthGroupPresentation> DashboardGroups { get; private set; } = [];
    public bool HasDashboardGroups => DashboardGroups.Count > 0;
    public bool HasAdvancedDashboardGroups => IsAdvanced && HasDashboardGroups;
    public bool HasEssentialDashboardGroups => IsEssential && HasDashboardGroups;
    public string OtherObservations { get; private set; } = string.Empty;
    public bool HasOtherObservations => OtherObservations.Length > 0 && !ShowQuietResult;
    public IReadOnlyList<TrendBucketPresentation> TrendBuckets { get; private set; } = [];
    public IReadOnlyList<TrendCoverageLanePresentation> TrendCoverageLanes { get; private set; } = [];
    public IReadOnlyList<SeverityCountPresentation> SeverityCounts { get; private set; } = [];
    public bool HasTrend => TrendBuckets.Count > 0;
    public bool HasSeverity => SeverityCounts.Count > 0;
    public int DashboardIncidentCount { get; private set; }
    public int DashboardGroupCount { get; private set; }
    public int AssociatedRecordCount { get; private set; }
    public string ObservedSituation { get; private set; } = string.Empty;
    public IncidentRow? FirstToReview { get; private set; }
    public bool HasPriorityProcess => !SpotlightApp && !string.IsNullOrWhiteSpace(FirstToReview?.Incident.AnchorEvent.Process);
    public string PriorityProcess => HasPriorityProcess && FirstToReview is { } row
        ? row.Context + (row.Recurrence.Length > 0 ? "   ·   " + row.Recurrence : string.Empty) : string.Empty;
    public bool CanChoosePeriod => IsAdvanced && CanScanFromDashboard;
    public bool ShowTimeline => IsAdvanced && HasTrend;
    public bool ShowLimit => HasLimitedCoverage && HasPriorityReason;
    public bool HasPair { get; private set; }
    private bool SpotlightApp => FirstToReview is { Priority: AttentionLevel.Background } && FirstToReview == TrialCandidate;
    public string PriorityHeadline => HasRecordedStopCode ? Text["GuideRestart"] :
        SpotlightApp ? AppLabel + " · " + FirstToReview!.Title : FirstToReview?.Title ?? string.Empty;
    public string GuideReason => HasRecordedStopCode ? Text["GuideRestartWhy"] : HasPair ? PairReason : PriorityReason;
    private string PairReason { get; set; } = "";
    public string GuideAction => Text[HasRecordedStopCode ? "GuideRestartOpen" : HasPair ? "CompareCrashes" : "TrackCheck"];
    public string QuietGuide => Text[HasLimitedCoverage ? "GuideGap" : "GuideStop"];
    public IncidentRow? TrialCandidate { get; private set; }
    public bool CanBeginTrial => TrialCandidate != null && viewModel.FollowUp.Current is null && !viewModel.FollowUp.Error;
    public bool EmptyFiltered => IsEssential && HasFilters && !HasPriorityReason;
    public bool ShowStartActions => !HasAnalysis || (IsAdvanced && !viewModel.IsImported);
    public bool CanCheckSources => ShowQuietResult && (HasLimitedCoverage || MissingScope);
    public bool MissingScope => HasAnalysis && CoverageRows.Count == 0;
    public string GuidedLimit => MissingScope ? Text["CoverageNotChecked"] : viewModel.Text.Format("CheckLimits", CoverageRows.Count(r => r.Source.State != CoverageState.Complete));
    public bool CanBrowseResults => viewModel.AllRows.Count != 0 || !CanCheckSources;
    public bool ShowHomeScope => IsEssential && !(ShowQuietResult && viewModel.IsImported);
    public string TrialHint => HasRecordedStopCode ? Text["CheckUnlinked"] : Text["CheckHint"];
    private string AppLabel => (TrialCandidate?.Incident.AnchorEvent.Process ?? "").Replace('\\', '/').Split('/')[^1];
    public string TrialTitle => SpotlightApp ? Text["TrackTitle"] : TrialCandidate is null ? "" :
        Text[HasRecordedStopCode ? "GuideSeparate" : "TrackTitle"] + "   ·   " + AppLabel;
    public string PriorityTime => FirstToReview?.Timestamp ?? string.Empty;
    public string PriorityReason { get; private set; } = string.Empty;
    public string PriorityLabel { get; private set; } = string.Empty;
    public bool PriorityIsSignificant { get; private set; }
    public bool PriorityIsAttention => FirstToReview?.Priority == AttentionLevel.Knowing;
    public bool PriorityIsContext => FirstToReview?.Priority == AttentionLevel.Background;
    public string CoverageBrief { get; private set; } = string.Empty;
    public bool HasPriorityReason => PriorityReason.Length > 0;
    public bool EmphasizeOpenIncident => IsEssential && HasPriorityReason;
    public bool HasRecordedStopCode { get; private set; }
    public string EvidenceHeading => HasRecordedStopCode
        ? OverviewLabels.CodeFound(viewModel.Text.Culture) : viewModel.Text.Get("TrackAlreadyChecked");
    public bool ShowNoPriority => viewModel.HasAnalysis && !HasPriorityReason;
    public string CheckedEvidence { get; private set; } = string.Empty;
    public bool HasCheckedEvidence => CheckedEvidence.Length > 0;
    public string CheckExplanation { get; private set; } = string.Empty;
    public string NextCheck { get; private set; } = string.Empty;
    public string RangeCoverageNote { get; private set; } = string.Empty;
    public bool HasRangeCoverageNote => RangeCoverageNote.Length > 0;
    public bool HasAdvancedSignificantIncidents => IsAdvanced && HasSignificantIncidents;
    public bool ShowAdvancedNoMatches => IsAdvanced && HasFilters && DashboardIncidents.Count == 0;
    public TrendBucketPresentation? SelectedTrendBucket => viewModel.SelectedDashboardBucketIndex is { } index && index < TrendBuckets.Count ? TrendBuckets[index] : null;
    public bool HasSelectedTrendBucket => SelectedTrendBucket is not null;
    public IReadOnlyList<IncidentRow> SelectedTrendIncidentRows { get; private set; } = [];
    public bool HasSelectedTrendIncidents => SelectedTrendBucket is { Count: > 0 };

    private void ReadSelectedRows()
    {
        if (SelectedTrendBucket is not { Count: > 0 } bucket)
        {
            SelectedTrendIncidentRows = [];
            return;
        }
        // AllRows is already in reverse timestamp order. Do not sort again on every binding read.
        var ids = bucket.IncidentIds.ToHashSet();
        SelectedTrendIncidentRows = viewModel.AllRows.Where(row => ids.Contains(row.Incident.Id)).ToArray();
    }

    internal void UpdateInterval()
    {
        foreach (var bucket in TrendBuckets) bucket.SetSelected(bucket == SelectedTrendBucket);
        ReadSelectedRows();
        Changed(nameof(SelectedTrendBucket));
        Changed(nameof(SelectedTrendInterval));
        Changed(nameof(SelectedTrendCount));
        Changed(nameof(SelectedTrendCoverage));
        Changed(nameof(SelectedTrendIncidentRows));
        Changed(nameof(HasSelectedTrendIncidents));
        Changed(nameof(HasSelectedTrendBucket));
    }

    public IReadOnlyList<Guid> SelectedTrendIncidentIds => SelectedTrendBucket?.IncidentIds ?? [];
    public string SelectedTrendInterval => SelectedTrendBucket?.Interval ?? string.Empty;
    public string SelectedTrendCount => SelectedTrendBucket?.Count.ToString(viewModel.Text.Culture) ?? string.Empty;
    public string SelectedTrendCoverage => SelectedTrendBucket is not { } bucket ? string.Empty : string.Join(" · ", TrendCoverageLanes
        .Where(lane => bucket.Index < lane.Cells.Count).Select(lane => lane.Name + ": " + lane.Cells[bucket.Index].State));
    public string AdvancedScope { get; private set; } = string.Empty;
    public TimelineCaption TrendCaption { get; private set; } = TimelineCaption.Empty;
    public string TrendDescription { get; private set; } = string.Empty;
    public string TrendWindow { get; private set; } = string.Empty;

    private void RefreshUnified()
    {
        var text = viewModel.Text;
        var rows = RowsInRange(viewModel.FilteredRows);
        DashboardIncidentCount = rows.Select(row => row.Incident.Id).Distinct().Count();
        DashboardGroupCount = IncidentFamilyGrouping.Build(viewModel.Result, rows).Length;
        AssociatedRecordCount = rows.SelectMany(row => row.Incident.SourceEvents).Select(e => e.Id).Distinct().Count();
        var effectiveRows = IsAdvanced ? rows : rows.Where(row => row.Priority != AttentionLevel.Background).ToArray();
        DashboardGroups = HealthPresentation.BuildGroups(viewModel, effectiveRows).OrderBy(group => group.Occurrences.Min(row => row.Priority)).ThenByDescending(group => group.SortTimeUtc).ToArray();
        TrialCandidate = !viewModel.IsImported && IsEssential
            ? rows.Where(row => row.Incident.Category is IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang)
                .OrderBy(row => row.Priority).ThenByDescending(row => row.Incident.StartTimeUtc)
                .FirstOrDefault(row => FollowUpCase.Start(row.Incident, false, DateTimeOffset.UtcNow) is not null)
            : null;
        var background = rows.Count(row => row.Priority == AttentionLevel.Background);
        OtherObservations = background > 0 ? text.Format("BackgroundEntriesCount", text.Get("PriorityBackground"), background.ToString(text.Culture)) : string.Empty;
        ObservedSituation = !viewModel.HasAnalysis ? text.Get("NoAnalysis") : rows.Length == 0
            ? text.Get(HasFilters ? "NoFilterMatches" : "DashboardNoIncidentsObserved")
            : text.Format("DashboardObservedIncidents", DashboardIncidentCount);
        var priority = rows.Where(row => row.Priority != AttentionLevel.Background).OrderBy(row => row.Priority).ThenByDescending(row => row.Incident.StartTimeUtc).FirstOrDefault();
        // A report may consist of separate crash signatures that are useful to
        // compare. Offer the latest pair without promoting either incident.
        CrashComparison? contextualPair = null;
        IncidentDiagnosticProjection? projection = null;
        if (priority is null && viewModel.IsImported && !HasFilters &&
            rows.Where(r => r.Incident.Category == IncidentCategory.ApplicationCrash)
                .MaxBy(r => r.Incident.AnchorEvent.TimestampUtc) is { } recent)
        {
            projection = IncidentDiagnosticSummary.Build(recent.Incident, viewModel.Result.Coverage, text);
            contextualPair = CrashComparison.Create(recent.Incident, viewModel.Result, projection, text);
            if (contextualPair is not null)
            {
                priority = recent;
                OtherObservations = string.Empty;
            }
        }
        // Offer a known local app even for an isolated, low-priority closure.
        // This is a navigation choice. Its diagnostic classification stays unchanged.
        if (priority is null && TrialCandidate is { } isolated)
        {
            priority = isolated;
            OtherObservations = background <= 1 ? "" :
                text.Format("BackgroundEntriesCount", text.Get("PriorityBackground"), (background - 1).ToString(text.Culture));
        }
        FirstToReview = priority;
        PriorityReason = priority?.Assessment ?? string.Empty;
        PriorityLabel = SpotlightApp ? text.Get("LocalSystem") : priority?.PriorityText ?? string.Empty;
        PriorityIsSignificant = priority?.Priority == AttentionLevel.Attention;
        CoverageBrief = CoverageRows.Count == 0 ? text.Get("CoverageNotChecked") : string.Join(" · ", CoverageRows.Select(item => item.Name + ": " + item.State));
        HasRecordedStopCode = HasPair = false;
        PairReason = "";
        CheckedEvidence = CheckExplanation = string.Empty;
        if (priority is null) NextCheck = text.Get(viewModel.HasAnalysis ? "NoActionAvailable" : "NoAnalysis");
        else
        {
            var assessment = IncidentDifferential.Evaluate(priority.Incident, viewModel.Result, text);
            var pair = contextualPair ?? (priority.Incident.Category == IncidentCategory.ApplicationCrash
                ? CrashComparison.Create(priority.Incident, viewModel.Result,
                    IncidentDiagnosticSummary.Build(priority.Incident, viewModel.Result.Coverage, text), text, assessment) : null);
            HasRecordedStopCode = assessment.HasRecordedStopCode;
            HasPair = pair is not null;
            PairReason = pair?.Conclusion ?? "";
            CheckedEvidence = assessment.CheckResult;
            CheckExplanation = assessment.CheckRationale;
            NextCheck = (pair is null ? string.Empty : pair.Conclusion + " ") + assessment.PriorityCheck;
        }
        var from = viewModel.DisplayedAnalysisFromUtc;
        var to = viewModel.DisplayedAnalysisToUtc;
        var selectedFrom = to.AddDays(-RangeDays);
        RangeCoverageNote = CanScanFromDashboard && viewModel.HasAnalysis && selectedFrom < from
            ? text.Format("DashboardRangeExceedsAnalysis", from.ToLocalTime().ToString("g", text.Culture), to.ToLocalTime().ToString("g", text.Culture))
            : string.Empty;
        AdvancedScope = text.Format("DashboardCountsSummary", DashboardIncidentCount, DashboardGroupCount, AssociatedRecordCount);
        var severityTotal = effectiveRows.Length;
        SeverityCounts = Enum.GetValues<IncidentSeverity>().Select(severity => new SeverityCountPresentation(severity,
            text.Get("Severity" + severity), effectiveRows.Count(row => row.Incident.Severity == severity),
            text.Get("Severity" + severity) + ": " + effectiveRows.Count(row => row.Incident.Severity == severity).ToString(text.Culture),
            severityTotal == 0 ? 0 : 240d * effectiveRows.Count(row => row.Incident.Severity == severity) / severityTotal))
            .Where(item => item.Count > 0).ToArray();
        var calendar = viewModel.HasAnalysis && to > from ? CalendarBoundaries(from, to) : null;
        TrendBuckets = viewModel.HasAnalysis ? BuildTrend(text, DashboardIncidentCount, calendar) : [];
        TrendCaption = TimelineCaption.Create(text, TrendBuckets.Select(bucket => bucket.Count).ToArray(),
            (to - from).Ticks, calendar is not null, HasFilters);
        TrendCoverageLanes = viewModel.HasAnalysis ? BuildCoverageLanes(text) : [];
        ReadSelectedRows();
        TrendDescription = text.Get("TimelineBarGuide");
        var end = viewModel.DisplayedAnalysisToUtc;
        TrendWindow = text.Format("DashboardTrendWindow", (TrendBuckets.Count == 0 ? from : TrendBuckets[0].StartUtc).ToLocalTime().ToString("g", text.Culture), end.ToLocalTime().ToString("g", text.Culture));
    }

    private IReadOnlyList<IncidentRow> EffectiveRows => RowsInRange(viewModel.FilteredRows);

    private IncidentRow[] RowsInRange(IEnumerable<IncidentRow> source)
    {
        var to = viewModel.DisplayedAnalysisToUtc;
        var from = viewModel.DisplayedAnalysisFromUtc;
        return source.Where(row => row.Incident.StartTimeUtc >= from && row.Incident.StartTimeUtc <= to).ToArray();
    }

    private List<TrendBucketPresentation> BuildTrend(FaultWitness.Localization.LocalizationService text, int maximum,
        DateTimeOffset[]? boundaries)
    {
        var endUtc = viewModel.DisplayedAnalysisToUtc;
        var startUtc = viewModel.DisplayedAnalysisFromUtc;
        if (endUtc <= startUtc) return [];
        const int bucketCount = 8;
        var durationTicks = endUtc.UtcTicks - startUtc.UtcTicks;
        var rows = EffectiveRows;
        var result = new List<TrendBucketPresentation>(bucketCount);
        for (var index = 0; index < bucketCount; index++)
        {
            var bucketStart = boundaries is null ? new DateTimeOffset(startUtc.UtcTicks + durationTicks * index / bucketCount, TimeSpan.Zero) : boundaries[index];
            var bucketEnd = boundaries is null ? (index == bucketCount - 1 ? endUtc : new DateTimeOffset(startUtc.UtcTicks + durationTicks * (index + 1) / bucketCount, TimeSpan.Zero)) : boundaries[index + 1];
            var incidents = rows.Where(row => row.Incident.StartTimeUtc >= bucketStart &&
                (index == bucketCount - 1 ? row.Incident.StartTimeUtc <= bucketEnd : row.Incident.StartTimeUtc < bucketEnd))
                .DistinctBy(row => row.Incident.Id).ToArray();
            var coverage = viewModel.Result.Coverage.Select(source => CoverageForInterval(source, bucketStart, bucketEnd, index == bucketCount - 1)).ToArray();
            var state = coverage.Length > 0 && coverage.All(source => source == "Complete") ? "Complete" :
                coverage.Any(source => source is "Complete" or "Partial") ? "Partial" :
                coverage.Contains("UnknownInterval") ? "UnknownInterval" : "Unavailable";
            var stateLabel = text.Get(state == "UnknownInterval" ? "IntervalUnknown" : "Coverage" + state);
            var startLocal = bucketStart.ToLocalTime();
            var endLocal = bucketEnd.ToLocalTime();
            var formatted = startLocal.ToString("g", text.Culture) + " UTC" + startLocal.ToString("zzz", CultureInfo.InvariantCulture) +
                " – " + endLocal.ToString("g", text.Culture) + " UTC" + endLocal.ToString("zzz", CultureInfo.InvariantCulture);
            var visibleInterval = startLocal.Date == endLocal.Date && startLocal.Offset == endLocal.Offset
                ? startLocal.ToString("g", text.Culture) + " – " + endLocal.ToString("t", text.Culture) + " UTC" + endLocal.ToString("zzz", CultureInfo.InvariantCulture)
                : formatted;
            var count = incidents.Length;
            var representative = incidents.MinBy(row => (row.Priority, -row.Incident.StartTimeUtc.UtcTicks));
            var bucketPriority = representative?.Priority;
            var tick = (representative?.Incident.StartTimeUtc ?? bucketStart).ToLocalTime();
            var axisLabel = tick.ToString(endUtc - startUtc <= TimeSpan.FromDays(1) ? "t" : "d MMM", text.Culture);
            var incidentTime = representative is null ? string.Empty : " · " +
                text.Format("PolishUiBarIncident", tick.ToString("g", text.Culture) + " UTC" + tick.ToString("zzz", CultureInfo.InvariantCulture));
            var barHeight = count == 0 ? 4 : 14 + 68d * count / Math.Max(1, maximum);
            result.Add(new TrendBucketPresentation(index, bucketStart, bucketEnd, incidents.Select(row => row.Incident.Id).ToArray(),
                count, state, stateLabel, visibleInterval, axisLabel, barHeight, viewModel.SelectedDashboardBucketIndex == index,
                text.Format("DashboardBucketAccessible", formatted, count, stateLabel) +
                    (bucketPriority is null ? string.Empty : " · " + text.Get("DashboardBucketPriority") + ": " + text.Get("Priority" + bucketPriority)) + incidentTime, bucketPriority, text.Get("DashboardSelectionCurrent"))
            {
                RangeAxisLabel = index == bucketCount - 1 && durationTicks > TimeSpan.TicksPerDay
                    ? TrendBucketPresentation.TwoDayLabel(startLocal, endLocal, text.Culture) : null
            });
        }
        return result;
    }

    private DateTimeOffset[]? CalendarBoundaries(DateTimeOffset start, DateTimeOffset end)
    {
        if (RangeDays != 7) return null;
        var zone = TimeZoneInfo.Local;
        var day = TimeZoneInfo.ConvertTime(start, zone).Date.AddDays(1);
        var result = new List<DateTimeOffset> { start };
        while (true)
        {
            var midnight = DateTime.SpecifyKind(day, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(midnight) || zone.IsAmbiguousTime(midnight)) return null;
            var boundary = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, zone));
            if (boundary >= end) break;
            if (boundary <= start || result.Count > 8) return null;
            result.Add(boundary);
            day = day.AddDays(1);
        }
        result.Add(end);
        return result.Count == 9 ? result.ToArray() : null;
    }

    private static string CoverageForInterval(SourceCoverage source, DateTimeOffset start, DateTimeOffset end, bool last)
    {
        if (source.ExaminedFromUtc is not { } from || source.ExaminedToUtc is not { } to || from > to)
            return source.State is CoverageState.Complete or CoverageState.Partial ? "UnknownInterval" : source.State.ToString();
        // Single-record files have a point observation. Use the same boundaries as incident counts.
        if (from == to && source.State == CoverageState.Partial)
            return from >= start && (last ? from <= end : from < end) ? "Partial" : "Unavailable";
        if (from >= end || to <= start) return "Unavailable";
        if (source.State != CoverageState.Complete || (from <= start && to >= end)) return source.State.ToString();
        return "Partial";
    }

    private TrendCoverageLanePresentation[] BuildCoverageLanes(FaultWitness.Localization.LocalizationService text)
    {
        return viewModel.Result.Coverage.Select(source =>
        {
            var name = text.Get(PresentationPolicy.SourceKey(source)) +
                (string.IsNullOrWhiteSpace(source.Channel) ? string.Empty : " · " + source.Channel);
            var cells = TrendBuckets.Select(bucket =>
            {
                var state = CoverageForInterval(source, bucket.StartUtc, bucket.EndUtc, bucket.Index == TrendBuckets.Count - 1);
                var label = text.Get(state == "UnknownInterval" ? "IntervalUnknown" : "Coverage" + state);
                return new TrendCoverageCellPresentation(state, label,
                    text.Format("DashboardSourceBucketAccessible", name, bucket.Interval, label));
            }).ToArray();
            var accessible = name + ": " + string.Join("; ", cells.Select(cell => cell.AccessibleName));
            return new TrendCoverageLanePresentation(name, cells, accessible);
        }).ToArray();
    }
}

public sealed class TrendBucketPresentation(int index, DateTimeOffset startUtc, DateTimeOffset endUtc, IReadOnlyList<Guid> incidentIds,
    int count, string stateKey, string state, string interval, string axisLabel, double barHeight, bool selected,
    string description, AttentionLevel? highestPriority, string selectedLabel) : PagePresentation
{
    public int Index { get; } = index;
    public DateTimeOffset StartUtc { get; } = startUtc;
    public DateTimeOffset EndUtc { get; } = endUtc;
    public IReadOnlyList<Guid> IncidentIds { get; } = incidentIds;
    public int Count { get; } = count;
    public string StateKey { get; } = stateKey;
    public string State { get; } = state;
    public string Interval { get; } = interval;
    public string AxisLabel { get; } = axisLabel;
    public string? RangeAxisLabel { get; init; }
    internal static string? TwoDayLabel(DateTimeOffset first, DateTimeOffset last, CultureInfo culture)
    {
        if ((last.Date - first.Date).Days != 1) return null;
        var firstPattern = first.Month == last.Month ? "%d" : "d MMM";
        return first.ToString(firstPattern, culture) + "-" + last.ToString("d MMM", culture);
    }
    public AttentionLevel? AxisPriority { get; init; } = highestPriority;
    public double BarHeight { get; } = barHeight;
    public AttentionLevel? HighestPriority { get; } = highestPriority;
    public bool IsSelected { get; private set; } = selected;
    public string AccessibleName => IsSelected ? description + " · " + selectedLabel : description;

    internal void SetSelected(bool value)
    {
        if (IsSelected == value) return;
        IsSelected = value;
        Changed(nameof(IsSelected));
        Changed(nameof(AccessibleName));
    }
}

public sealed record SeverityCountPresentation(IncidentSeverity Severity, string Label, int Count, string AccessibleName, double BarWidth)
{
    public bool IsHigh => Severity == IncidentSeverity.High;
    public bool IsMedium => Severity == IncidentSeverity.Medium;
    public bool IsLow => Severity == IncidentSeverity.Low;
    public bool IsInformational => Severity == IncidentSeverity.Informational;
}
public sealed record TrendCoverageLanePresentation(string Name, IReadOnlyList<TrendCoverageCellPresentation> Cells, string AccessibleName);
public sealed record TrendCoverageCellPresentation(string StateKey, string State, string AccessibleName)
{
    public bool IsComplete => StateKey == "Complete";
    public bool IsPartial => StateKey == "Partial";
    public bool IsUnknown => !IsComplete && !IsPartial;
}

/// <summary>Describe the boundaries actually used and reconcile the visible bars with the incident total.</summary>
public sealed record TimelineCaption(string Scale, string Unit, string Addition, string Total)
{
    public bool HasAddition => Addition.Length > 0;
    internal static TimelineCaption Empty { get; } = new("", "", "", "");

    internal static TimelineCaption Create(FaultWitness.Localization.LocalizationService text,
        int[] counts, long spanTicks, bool calendar, bool filtered)
    {
        if (counts.Length == 0) return Empty;
        var scale = counts.Length == 1 ? text.Get("TimelinePoint")
            : calendar ? text.Get("TimelineCalendar")
            : spanTicks > 0 && spanTicks % (counts.Length * TimeSpan.TicksPerHour) == 0
                ? text.Format("TimelineFixedHours", counts.Length, spanTicks / counts.Length / TimeSpan.TicksPerHour)
                : text.Format("TimelineFixed", counts.Length);

        // A short sum reads left to right in chart order. Keep dense charts compact.
        var bars = counts.Where(count => count > 0).ToArray();
        var sum = string.Join(" + ", bars.Select(count => count.ToString(text.Culture)));
        return new(scale, text.Get(filtered ? "TimelineFiltered" : "DashboardIncidentUnit"),
            bars.Length > 1 && sum.Length <= 13 ? sum + " =" : string.Empty,
            counts.Sum().ToString(text.Culture));
    }
}
