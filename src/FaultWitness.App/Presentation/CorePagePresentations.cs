using System.ComponentModel;
using System.Text.Json;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;
using FaultWitness.Storage;

namespace FaultWitness.App.Presentation;

public abstract class PagePresentation : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed(string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

internal static class ActiveFilters
{
    internal static string Describe(MainViewModel vm)
    {
        var scope = vm.Filter;
        var text = vm.Text;
        var labels = new List<string>();
        if (scope.Occurrences is not null) labels.Add(text.Get("SelectedOccurrencesFilter"));
        if (scope.Priority is { } priority) labels.Add(text.Get("Priority" + priority));
        if (scope.Category is { } category) labels.Add(text.Get("Category" + category));
        if (scope.Strength is { } strength) labels.Add(text.Get("Strength" + strength));
        if (scope.From is { } from) labels.Add(text.Get("FromDate") + " " + from.ToLocalTime().ToString("G", text.Culture));
        if (scope.To is { } to) labels.Add(text.Get("ToDate") + " " + to.ToLocalTime().ToString("G", text.Culture));
        if (!string.IsNullOrWhiteSpace(scope.Search)) labels.Add(text.Get("Search") + " “" + scope.Search.Trim() + "”");
        return string.Join("  ·  ", labels);
    }
}

public sealed partial class HomePresentation : PagePresentation
{
    private readonly MainViewModel viewModel;
    public HomePresentation(MainViewModel viewModel) => this.viewModel = viewModel;
    public LocalizedLabels Text { get; private set; } = null!;
    public string PrimaryAction { get; private set; } = string.Empty;
    public string RangeAndOrigin { get; private set; } = string.Empty;
    public string QuietTitle { get; private set; } = string.Empty;
    public string QuietBackgroundCount { get; private set; } = string.Empty;
    public string QuietCaution { get; private set; } = string.Empty;
    public string QuietCoverage { get; private set; } = string.Empty;
    public string AnalysisTitle { get; private set; } = string.Empty;
    public string Duration { get; private set; } = string.Empty;
    public bool HasAnalysis => viewModel.HasAnalysis;
    public bool IsNoAnalysis => !HasAnalysis;
    public bool HasDuration { get; private set; }
    public bool HasSignificantIncidents => DashboardIncidents.Count > 0;
    public string FilterSummary => ActiveFilters.Describe(viewModel);
    public bool HasFilters => HasAnalysis && FilterSummary.Length > 0;
    public bool ShowQuietResult => IsEssential && HasAnalysis && !HasPriorityReason && !HasSignificantIncidents && !HasFilters;
    public bool IsBackgroundOnly => viewModel.AllRows.Count > 0 && viewModel.BackgroundCount > 0 && !HasSignificantIncidents;
    public bool HasLimitedCoverage => QuietCoverage.Length > 0;
    public IReadOnlyList<IncidentRow> RecentIncidents => viewModel.RecentSignificant;
    public IReadOnlyList<SummaryMetricPresentation> SummaryMetrics { get; private set; } = [];
    public IReadOnlyList<CoverageDetailPresentation> CoverageRows { get; private set; } = [];

    public void Refresh()
    {
        Text = new(viewModel.Text);
        PrimaryAction = viewModel.DashboardRangeDays switch
        {
            1 => viewModel.Text.Get("AnalyzeLastDay"),
            30 => viewModel.Text.Get("AnalyzeLastMonth"),
            90 => viewModel.Text.Get("AnalyzeSelectedPeriod"),
            _ => viewModel.Text.Get("AnalyzeLastWeek")
        };
        AnalysisTitle = viewModel.Text.Get(viewModel.IsImported ? "ImportedAnalysis" : "LastAnalysis");
        var shownFrom = viewModel.DisplayedAnalysisFromUtc;
        var shownTo = viewModel.DisplayedAnalysisToUtc;
        RangeAndOrigin = viewModel.Origin + " · " + shownFrom.ToLocalTime().ToString("g", viewModel.Text.Culture) + " — " + shownTo.ToLocalTime().ToString("g", viewModel.Text.Culture);
        HasDuration = !viewModel.IsImported && viewModel.LastDurationSeconds > 0;
        Duration = viewModel.Text.Format("AnalysisDuration", viewModel.LastDurationSeconds);
        SummaryMetrics = new[]
        {
            new SummaryMetricPresentation(AttentionLevel.Attention, viewModel.AttentionCount, viewModel.Text.Get("PriorityAttention"), viewModel.AttentionCount.ToString(viewModel.Text.Culture)),
            new SummaryMetricPresentation(AttentionLevel.Knowing, viewModel.KnowingCount, viewModel.Text.Get("PriorityKnowing"), viewModel.KnowingCount.ToString(viewModel.Text.Culture)),
            new SummaryMetricPresentation(AttentionLevel.Background, viewModel.BackgroundCount, viewModel.Text.Get("PriorityBackground"), viewModel.BackgroundCount.ToString(viewModel.Text.Culture))
        };
        var backgroundOnly = IsBackgroundOnly;
        var key = backgroundOnly ? "NoPriorityIncidents" : "NoSupportedIncidents";
        var quiet = QuietResultProjection.Create(viewModel, key, backgroundOnly);
        QuietTitle = quiet.Title;
        QuietBackgroundCount = quiet.BackgroundCount;
        QuietCaution = quiet.Caution;
        QuietCoverage = quiet.Coverage;
        CoverageRows = viewModel.Result.Coverage.Select(source => CoverageDetailPresentation.From(source, viewModel.Text)).ToArray();
        RefreshUnified();
        Changed();
    }

}

public sealed record SummaryMetricPresentation(AttentionLevel Priority, int Count, string Label, string FormattedCount)
{
    public string CountLabel => FormattedCount + "  " + Label;
    public string AccessibleName => Label + ": " + FormattedCount;
}

public sealed record CoverageDetailPresentation(SourceCoverage Source, string Name, string State, string Help, string Interval)
{
    public static CoverageDetailPresentation From(SourceCoverage source, LocalizationService text) => new(source,
        text.Get(PresentationPolicy.SourceKey(source)), text.Get("Coverage" + source.State), text.Get("CoverageHelp" + source.State),
        source.ExaminedFromUtc is null ? text.Get("IntervalUnknown") : text.Format("IntervalValue",
            source.ExaminedFromUtc.Value.ToLocalTime().ToString("g", text.Culture),
            source.ExaminedToUtc?.ToLocalTime().ToString("g", text.Culture) ?? text.Get("NotAvailable")));
}

public sealed class AnalyzePresentation(MainViewModel viewModel) : PagePresentation
{
    public bool CanConfigureCapture => viewModel.Capture is not null;
    private static readonly int[] WindowOptions = [2, 5, 10, 30, 60];
    private DateTimeOffset? customFromDate = viewModel.CustomFrom;
    private DateTimeOffset? customToDate = viewModel.CustomTo;
    private DateTimeOffset? aroundDate = viewModel.AroundTime.ToLocalTime();
    private TimeSpan? aroundClock = viewModel.AroundTime.ToLocalTime().TimeOfDay;
    private int windowIndex = Math.Max(0, Array.IndexOf(WindowOptions, viewModel.WindowMinutes));
    private AnalysisPeriod selectedPeriod = viewModel.Period;

    public LocalizedLabels Text { get; private set; } = new(viewModel.Text);
    public IReadOnlyList<string> Modes { get; private set; } = [];
    public IReadOnlyList<string> Periods { get; private set; } = [];
    private int symptomIndex;
    public int SymptomIndex { get => symptomIndex; set { if (value >= 0) symptomIndex = value; } }
    public string? Application { get; set; }
    public IReadOnlyList<string> Symptoms { get; private set; } = [];
    public IReadOnlyList<GuidedResultPresentation> GuidedResults { get; private set; } = [];
    public bool HasGuidedSearch => IsAround && viewModel.GuidedSearch is not null;
    public bool SearchReport => viewModel.IsImported && viewModel.HasAnalysis;
    public string SearchSource => viewModel.Text.Get(SearchReport ? "ImportedData" : "LocalSystem");
    public string SearchAction => viewModel.Text.Get(SearchReport ? "SearchReport" : "FindProblem");
    public bool CanWiden => HasNoGuidedResults && WindowMinutes < 60;
    private bool secondOccurrence;
    public bool SecondOccurrence
    {
        get => secondOccurrence;
        set { if (value != secondOccurrence) { secondOccurrence = value; Changed(); } }
    }
    public bool ShowLocalAroundSources => IsAround && !SearchReport;
    public bool UsesWindowsSources => OperatingSystem.IsWindows() && !IsFiles;
    public string NativeSource => viewModel.Text.Get(OperatingSystem.IsMacOS() ? "PortableReports" : "PortableJournal");
    public bool Ambiguous => AroundDate is { } date && AroundClock is { } time &&
        TimeZoneInfo.Local.IsAmbiguousTime(DateTime.SpecifyKind(date.Date + time, DateTimeKind.Unspecified));
    public string TimeZoneLabel
    {
        get
        {
            var label = viewModel.Text.Get("LocalTime");
            if (AroundDate is null || AroundClock is null) return label;
            try
            {
                var value = DateTimeInput.Combine(AroundDate, AroundClock, SecondOccurrence);
                return label + "   ·   UTC" + value.ToString("zzz", viewModel.Text.Culture);
            }
            catch (ArgumentException) { return viewModel.Text.Get("InvalidTimeRange"); }
        }
    }
    public string SearchSummary => viewModel.GuidedSearch is { } query
        ? viewModel.Text.Get("Guided" + query.Symptom) + "  ·  " + query.Time.ToString("g", viewModel.Text.Culture)
            + "  " + query.Time.ToString("zzz", viewModel.Text.Culture) + "  ·  " + viewModel.Text.Format("AroundWindowValue", query.WindowMinutes)
        : string.Empty;
    public void UseYesterdayEvening()
    {
        AroundDate = DateTimeOffset.Now.AddDays(-1);
        AroundClock = TimeSpan.FromHours(21);
        WindowIndex = Array.IndexOf(WindowOptions, 30);
        Changed();
    }
    public void Widen() => WindowIndex = WindowOptions.Length - 1;
    public bool HasNoGuidedResults => GuidedResults.Count == 0;
    public string GuidedCoverage { get; private set; } = string.Empty;

    public IReadOnlyList<string> Windows { get; private set; } = [];
    public IReadOnlyList<ImportItemPresentation> Imports { get; private set; } = [];
    public string ModeGuidance { get; private set; } = string.Empty;
    public string Scope { get; private set; } = string.Empty;
    public string Help { get; private set; } = string.Empty;
    public string Privacy { get; private set; } = string.Empty;
    public int ModeIndex => (int)viewModel.AnalysisMode;
    public int PeriodIndex => (int)selectedPeriod;
    public AnalysisPeriod SelectedPeriod => selectedPeriod;
    public int WindowMinutes => WindowOptions[windowIndex];
    public int WindowIndex { get => windowIndex; set { if (value >= 0 && value < WindowOptions.Length) { if (windowIndex != value) viewModel.ClearValidationFeedback(); windowIndex = value; viewModel.WindowMinutes = WindowOptions[value]; Changed(); } } }
    public DateTimeOffset? CustomFromDate { get => customFromDate; set { if (customFromDate != value) viewModel.ClearValidationFeedback(); customFromDate = value; if (value is { } date) viewModel.CustomFrom = date; Changed(); } }
    public DateTimeOffset? CustomToDate { get => customToDate; set { if (customToDate != value) viewModel.ClearValidationFeedback(); customToDate = value; if (value is { } date) viewModel.CustomTo = date; Changed(); } }
    public DateTimeOffset? AroundDate { get => aroundDate; set { if (aroundDate != value) viewModel.ClearValidationFeedback(); aroundDate = value; Changed(); } }
    public TimeSpan? AroundClock { get => aroundClock; set { if (aroundClock != value) viewModel.ClearValidationFeedback(); aroundClock = value; Changed(); } }
    public bool IsRecent => viewModel.AnalysisMode == AnalysisMode.Recent;
    public bool IsAround => viewModel.AnalysisMode == AnalysisMode.Around;
    public bool IsFiles => viewModel.AnalysisMode == AnalysisMode.Files;
    public bool IsCustomPeriod => selectedPeriod == AnalysisPeriod.Custom && IsRecent;
    public bool HasImports => Imports.Count > 0;
    public bool CanAnalyzeImports => IsFiles && viewModel.Imports.Any(row => row.StatusKey != "ImportUnsupported");
    public bool IsNoImports => !HasImports;
    public bool IsBusy => viewModel.IsBusy;

    public void Refresh()
    {
        Text = new(viewModel.Text);
        Modes = [viewModel.Text.Get("AnalyzeRecent"), viewModel.Text.Get("ShortTimeSearch"), viewModel.Text.Get("AnalyzeFiles")];
        Periods = [viewModel.Text.Get("PeriodDay"), viewModel.Text.Get("PeriodWeek"), viewModel.Text.Get("PeriodMonth"), viewModel.Text.Get("PeriodCustom")];
        Symptoms = Enum.GetValues<IncidentSymptom>().Select(symptom => viewModel.Text.Get("Guided" + symptom)).ToArray();
        var search = viewModel.GuidedSearch;
        GuidedResults = search is null ? [] : search.Find(viewModel.AllRows).Select(match =>
            new GuidedResultPresentation(match.Row,
                IncidentDiagnosticSummary.SelectObservedSummary(match.Row.Incident, viewModel.Text),
                viewModel.Text.Format(search.Symptom == IncidentSymptom.Unknown ? "GuidedReasonTime" : "GuidedReasonSymptom",
                    match.Timestamp.ToLocalTime().ToString("G", viewModel.Text.Culture)) +
                    (search.HasApplication ? " · " + viewModel.Text.Get("GuidedReasonApplication") : ""),
                viewModel.Text.Get("GuidedOpen"))).ToArray();
        GuidedCoverage = search is null ? string.Empty : string.Join(" · ", IncidentDiagnosticSummary.BuildCoverageRows(viewModel.Result.Coverage, viewModel.Text)
            .Where(row => !row.IsComplete).Select(row => row.Name + " — " + row.State).Distinct());
        if (search is not null && viewModel.Result.Coverage.Count == 0) GuidedCoverage = viewModel.Text.Get("CoverageNotChecked");
        Windows = WindowOptions.Select(minutes => viewModel.Text.Format("AroundWindowValue", minutes)).ToArray();
        Scope = viewModel.Text.Get(IsFiles ? "ImportScope" : "ProductScope");
        Help = viewModel.Text.Get(IsFiles ? "ImportHelp" : IsAround ? "AroundAnalysisGuide" : "RecentAnalysisGuide");
        ModeGuidance = viewModel.Text.Get("AnalysisHelp");
        Privacy = viewModel.Text.Get("PrivacyStatement");
        Imports = viewModel.Imports.Select((row, index) => new ImportItemPresentation(DiskPresentation.DisplayPath(Path.GetFileName(row.Path)),
            viewModel.Text.Get(row.StatusKey), index, viewModel.Text.Get("RemoveImport"))).ToArray();
        Changed();
    }

    public void SelectMode(int index)
    {
        if (index is >= 0 and <= 2 && index != ModeIndex) viewModel.OpenAnalyze((AnalysisMode)index);
    }

    public void SelectPeriod(int index)
    {
        if (index is >= 0 and <= 3 && index != PeriodIndex)
        {
            viewModel.ClearValidationFeedback();
            selectedPeriod = (AnalysisPeriod)index;
            viewModel.Period = selectedPeriod;
            Changed();
        }
    }

    public void SyncPeriodFromViewModel()
    {
        selectedPeriod = viewModel.Period;
        Changed();
    }

    public void SyncSelection()
    {
        windowIndex = Math.Max(0, Array.IndexOf(WindowOptions, viewModel.WindowMinutes));
        Changed();
    }
}

public sealed record ImportItemPresentation(string Name, string Status, int Index, string RemoveLabel)
{
    public string AccessibleName => RemoveLabel + " · " + Name;
}
public sealed record GuidedResultPresentation(IncidentRow Row, string Observed, string Reason, string OpenLabel);
public sealed record AnalyzeRunRequest(bool Around, DateTimeOffset? From, DateTimeOffset? To, DateTimeOffset? AroundDate, TimeSpan? AroundTime, int WindowMinutes, IncidentSymptom Symptom, string? Application, bool SecondOccurrence = false);

public sealed class IncidentListPresentation(MainViewModel viewModel) : PagePresentation
{
    private IReadOnlyList<IncidentRow>? previousFilter;
    public LocalizedLabels Text { get; private set; } = new(viewModel.Text);
    public IReadOnlyList<IncidentRow> Rows { get; private set; } = [];
    public IReadOnlyList<string> Priorities { get; private set; } = [];
    public IReadOnlyList<string> Categories { get; private set; } = [];
    public IReadOnlyList<string> Strengths { get; private set; } = [];
    public string CountText { get; private set; } = string.Empty;
    public string AnalysisPeriod { get; private set; } = string.Empty;
    public string HeadingHelp { get; private set; } = string.Empty;
    public string EmptyHeading { get; private set; } = string.Empty;
    public string EmptyHelp { get; private set; } = string.Empty;
    public string EmptyCoverage { get; private set; } = string.Empty;
    public string EmptyCaution { get; private set; } = string.Empty;
    public string EmptyBackgroundCount { get; private set; } = string.Empty;
    public int PriorityIndex => viewModel.Filter.Priority is null ? 3 : (int)viewModel.Filter.Priority.Value;
    public int CategoryIndex => viewModel.Filter.Category is null ? 0 : (int)viewModel.Filter.Category.Value + 1;
    public int StrengthIndex => viewModel.Filter.Strength is null ? 0 : (int)viewModel.Filter.Strength.Value + 1;
    public IncidentFilter Filter => viewModel.Filter;
    public string FilterSummary => ActiveFilters.Describe(viewModel);
    public bool ShowActiveFilters => FilterSummary.Length > 0 && HasAnalysis;
    public bool CanClearScope => ShowActiveFilters && HasRows;

    private string ObservedRange()
    {
        var ranges = viewModel.Result.Coverage.Where(source => source.ExaminedFromUtc is not null &&
            source.ExaminedToUtc >= source.ExaminedFromUtc).ToArray();
        if (ranges.Length == 0) return viewModel.Text.Get("HistoryPeriodUnavailable");
        return viewModel.Text.Get("DashboardCoverageLanes") + "  ·  " + viewModel.Text.Format("DashboardTrendWindow",
            ranges.Min(source => source.ExaminedFromUtc)!.Value.ToLocalTime().ToString("g", viewModel.Text.Culture),
            ranges.Max(source => source.ExaminedToUtc)!.Value.ToLocalTime().ToString("g", viewModel.Text.Culture));
    }

    public string SearchText => viewModel.Filter.Search;
    public DateTimeOffset? FromDate => viewModel.Filter.From?.ToLocalTime();
    public DateTimeOffset? ToDate => viewModel.Filter.To?.ToLocalTime();
    public bool HasAnalysis => viewModel.HasAnalysis;
    public bool HasRows => Rows.Count > 0;
    public bool IsEmpty => !HasRows;
    public bool ShowQuietEmpty => viewModel.HasAnalysis && viewModel.AllRows.Count == 0;
    public bool ShowResetFilters { get; private set; }

    public void Refresh()
    {
        Text = new(viewModel.Text);
        if (!ReferenceEquals(previousFilter, viewModel.FilteredRows))
        {
            previousFilter = viewModel.FilteredRows;
            // Keep chronological order within each priority and reuse the list when returning from detail.
            Rows = previousFilter.OrderBy(row => row.Priority).ToArray();
        }
        Priorities = [viewModel.Text.Get("PriorityAttention"), viewModel.Text.Get("PriorityKnowing"), viewModel.Text.Get("PriorityBackground"), viewModel.Text.Get("All")];
        Categories = [viewModel.Text.Get("AllCategories"), .. Enum.GetValues<IncidentCategory>().Select(value => viewModel.Text.Get("Category" + value))];
        Strengths = [viewModel.Text.Get("AllEvidence"), .. Enum.GetValues<EvidenceStrength>().Select(value => viewModel.Text.Get("Strength" + value))];
        CountText = viewModel.Text.Format("ItemsShown", viewModel.FilteredRows.Count, viewModel.AllRows.Count);
        AnalysisPeriod = viewModel.IsImported ? viewModel.Text.Get("ImportedData") :
            viewModel.LastRequestedFromUtc.HasValue && viewModel.LastRequestedToUtc.HasValue
                ? viewModel.Text.Get("AnalysisPeriod") + ": " + QuietResultProjection.Range(viewModel)
                : ObservedRange();
        HeadingHelp = viewModel.Text.Get(viewModel.IsImported ? "ImportedData" : "IncidentHelp");
        ShowResetFilters = viewModel.HasAnalysis && viewModel.AllRows.Count > 0 && viewModel.FilteredRows.Count == 0;
        if (!viewModel.HasAnalysis)
        {
            EmptyHeading = viewModel.Text.Get("NoAnalysis");
            EmptyHelp = viewModel.Text.Get("NoHistory");
            EmptyCoverage = EmptyCaution = EmptyBackgroundCount = string.Empty;
        }
        else if (viewModel.AllRows.Count == 0)
        {
            var quiet = QuietResultProjection.Create(viewModel, "NoSupportedIncidents", false);
            EmptyHeading = quiet.Title; EmptyHelp = quiet.Caution; EmptyCoverage = quiet.Coverage;
            EmptyCaution = EmptyBackgroundCount = string.Empty;
        }
        else if (ShowResetFilters)
        {
            EmptyHeading = viewModel.Text.Get("NoFilterMatches");
            EmptyHelp = viewModel.Text.Get("ResetFilterHelp");
            EmptyCoverage = EmptyCaution = EmptyBackgroundCount = string.Empty;
        }
        else
        {
            EmptyHeading = viewModel.Text.Get("NoSignificant");
            EmptyHelp = viewModel.Text.Get("CheckCoverage");
            EmptyCoverage = EmptyCaution = EmptyBackgroundCount = string.Empty;
        }
        Changed();
    }
}

public sealed record QuietResultProjection(string Title, string BackgroundCount, string Caution, string Coverage)
{
    public static QuietResultProjection Create(MainViewModel viewModel, string key, bool backgroundOnly)
    {
        var title = viewModel.IsImported ? viewModel.Text.Get(key + "Imported") : viewModel.Text.Format(key, Range(viewModel));
        var background = backgroundOnly
            ? viewModel.Text.Format("BackgroundEntriesCount", viewModel.Text.Get("PriorityBackground"), viewModel.BackgroundCount.ToString(viewModel.Text.Culture))
            : string.Empty;
        var limited = viewModel.Result.Coverage.Where(source => source.State != CoverageState.Complete)
            .Select(source => viewModel.Text.Get(PresentationPolicy.SourceKey(source)) + ": " + viewModel.Text.Get("Coverage" + source.State)).ToArray();
        var coverage = viewModel.Result.Coverage.Count == 0 ? viewModel.Text.Get("CoverageNotChecked") :
            limited.Length == 0 ? string.Empty : viewModel.Text.Get("CoverageLimitSummary") + " " + string.Join(" · ", limited);
        title = viewModel.Text.Get(coverage.Length > 0 ? "AnalysisCompleteLimited" : "QuietAnalysisComplete") + ". " + title;
        var caution = (backgroundOnly ? viewModel.Text.Get("BackgroundOnlyExplanation") + " " : string.Empty) + viewModel.Text.Get("QuietResultCaution");
        return new(title, background, caution, coverage);
    }

    public static string Range(MainViewModel viewModel) =>
        (viewModel.IsImported
            ? viewModel.Result.Coverage.Any(source => source.ExaminedFromUtc.HasValue || source.ExaminedToUtc.HasValue) || viewModel.Result.Incidents.Count > 0
            : viewModel.LastRequestedFromUtc.HasValue && viewModel.LastRequestedToUtc.HasValue)
            ? viewModel.DisplayedAnalysisFromUtc.ToLocalTime().ToString("g", viewModel.Text.Culture) + " — " + viewModel.DisplayedAnalysisToUtc.ToLocalTime().ToString("g", viewModel.Text.Culture)
            : viewModel.Text.Get("HistoryPeriodUnavailable");
}

public static class DateTimeInput
{
    public static DateTimeOffset Combine(DateTimeOffset? date, TimeSpan? time, bool secondOccurrence = false, TimeZoneInfo? zone = null)
    {
        var local = DateTime.SpecifyKind((date ?? DateTimeOffset.Now).Date + (time ?? TimeSpan.Zero), DateTimeKind.Unspecified);
        zone ??= TimeZoneInfo.Local;
        if (zone.IsInvalidTime(local)) throw new ArgumentException("Invalid local time.");
        var offset = zone.GetUtcOffset(local);
        if (zone.IsAmbiguousTime(local))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(local);
            offset = secondOccurrence ? offsets.Min() : offsets.Max();
        }
        return new DateTimeOffset(local, offset);
    }
}

public sealed class HistoryPresentation(MainViewModel viewModel) : PagePresentation
{
    private List<HistoryItemPresentation> items = [];
    private Dictionary<string, HistoryItemPresentation> byId = new(StringComparer.Ordinal);
    public LocalizedLabels Text { get; private set; } = new(viewModel.Text);
    public IReadOnlyList<HistoryItemPresentation> Items => items;
    public HistoryItemPresentation? Selected { get; private set; }
    public bool HasItems => items.Count > 0;
    public bool IsEmpty => !HasItems && !viewModel.IsBusy && !(viewModel.HasLocalFeedback && viewModel.StatusKey == "HistoryError");
    public void RefreshFeedback() => Changed();
    public bool HasSelection => Selected is not null;
    public bool HasDuration => Selected?.HasDuration ?? false;
    public bool HasCoverageSummary => Selected?.HasCoverageSummary ?? false;
    public string EmptyTitle { get; private set; } = string.Empty;
    public string EmptyHelp { get; private set; } = string.Empty;
    public string Duration => Selected?.Duration ?? string.Empty;
    public string CoverageSummary => Selected?.CoverageSummary ?? string.Empty;
    public string SavedSummaryLabel { get; private set; } = string.Empty;
    public string CopyLabel { get; private set; } = string.Empty;
    public string SaveLabel { get; private set; } = string.Empty;
    public string MoreIncidents { get; private set; } = string.Empty;
    public bool HasMoreIncidents => Selected?.HasMoreIncidents ?? false;
    public IReadOnlyList<HistoryIncidentPresentation> Incidents => Selected?.Incidents ?? [];

    public void Refresh(MainViewModel source, bool refreshItems)
    {
        Text = new(source.Text);
        EmptyTitle = source.Text.Get("HistoryEmptyTitle");
        EmptyHelp = source.Text.Get("NoHistory");
        SavedSummaryLabel = source.Text.Get("SavedSummary");
        CopyLabel = source.Text.Get("CopySavedSummary");
        SaveLabel = source.Text.Get("SaveExport");
        if (refreshItems)
        {
            var old = byId;
            items = source.History.Select(row =>
            {
                var item = old.GetValueOrDefault(row.Scan.Id) ?? new HistoryItemPresentation();
                item.Refresh(row, source.Text);
                return item;
            }).ToList();
            byId = items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        }
        Selected = source.SelectedHistory is { } selected ? byId.GetValueOrDefault(selected.Scan.Id) : null;
        Selected?.RefreshDetail(source.Text);
        MoreIncidents = Selected?.MoreIncidents ?? string.Empty;
        Changed();
    }
}

public sealed class HistoryItemPresentation : PagePresentation
{
    private HistoryRow? row;
    public string Id => row?.Scan.Id ?? string.Empty;
    public HistoryRow SourceRow => row ?? throw new InvalidOperationException("History row is not initialized.");
    public string Title { get; private set; } = string.Empty;
    public string Timestamp { get; private set; } = string.Empty;
    public string Period { get; private set; } = string.Empty;
    public string Counts { get; private set; } = string.Empty;
    public string AccessibleSummary => Title + " · " + Timestamp + " · " + Counts;
    public bool HasDuration { get; private set; }
    public bool HasCoverageSummary { get; private set; }
    public string CoverageSummary { get; private set; } = string.Empty;
    public string Duration { get; private set; } = string.Empty;
    public string MoreIncidents { get; private set; } = string.Empty;
    public bool HasMoreIncidents => row?.Scan.Incidents.Count > 20;
    public IReadOnlyList<HistoryIncidentPresentation> Incidents { get; private set; } = [];
    public override string ToString() => AccessibleSummary;

    public void Refresh(HistoryRow updated, LocalizationService text)
    {
        row = updated;
        Title = updated.Title; Timestamp = updated.Timestamp; Period = updated.Period; Counts = updated.Counts;
        HasDuration = updated.Scan.Metadata?.DurationMilliseconds is long;
        Duration = HasDuration ? text.Format("HistoryDuration", updated.Scan.Metadata!.DurationMilliseconds!.Value / 1000d) : string.Empty;
        HasCoverageSummary = !string.IsNullOrWhiteSpace(updated.Scan.Metadata?.CoverageSummary);
        CoverageSummary = updated.Scan.Metadata?.CoverageSummary ?? string.Empty;
        Incidents = updated.Scan.Incidents.Take(20).Select(incident => HistoryIncidentPresentation.From(incident, text)).ToArray();
        MoreIncidents = updated.Scan.Incidents.Count > 20 ? text.Format("MoreHistoryIncidents", updated.Scan.Incidents.Count - 20) : string.Empty;
        Changed();
    }

    public void RefreshDetail(LocalizationService text) => Refresh(row ?? throw new InvalidOperationException("History row is not initialized."), text);
}

public sealed record HistoryIncidentPresentation(string Category, string TimestampSeverity, string ChangeSummary)
{
    public string Assessment { get; init; } = string.Empty;
    public bool HasAssessment => Assessment.Length != 0;
    public static HistoryIncidentPresentation From(StoredIncident incident, LocalizationService text)
    {
        var severity = Enum.TryParse<IncidentSeverity>(incident.Severity, ignoreCase: true, out var parsedSeverity) && Enum.IsDefined(parsedSeverity)
            ? text.Get("Severity" + parsedSeverity)
            : incident.Severity;
        var summary = string.Empty;
        var assessment = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(incident.SummaryJson);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(nameof(Assessment), out var entry) &&
                entry.ValueKind == JsonValueKind.Object && entry.Deserialize<StoredAssessment>() is
                    { Version: IncidentDifferential.RuleVersion, ConclusionKey: { Length: > 0 and < 120 } key } &&
                (key.StartsWith("Dx", StringComparison.Ordinal) || key.StartsWith("Compare", StringComparison.Ordinal) ||
                 key.StartsWith("finding.", StringComparison.Ordinal)) && text.Get(key) is { } label && label != key && !label.Contains('{'))
                assessment = label;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ChangeContext", out var context) && context.ValueKind != JsonValueKind.Null)
            {
                var savedContext = context.Deserialize<ChangeHistoryContext>();
                var changes = root.TryGetProperty("RelatedChanges", out var related) && related.ValueKind == JsonValueKind.Array
                    ? related.Deserialize<RelatedSystemChange[]>() ?? [] : [];
                if (savedContext is not null) summary = ChangePresentation.ToMarkdown(savedContext, changes, text, new ExportPrivacyOptions());
            }
        }
        catch (JsonException) { }
        return new(text.Get("Category" + incident.Category), incident.OccurredUtc.ToLocalTime().ToString("G", text.Culture) + " · " + severity, summary) { Assessment = assessment };
    }
}
