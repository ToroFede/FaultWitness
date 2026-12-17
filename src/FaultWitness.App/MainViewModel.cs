using System.Diagnostics;
using FaultWitness.Core;
using FaultWitness.Localization;
using FaultWitness.Storage;

namespace FaultWitness.App;

public enum ViewChange { Page, State, Results, Filter, Presentation, TimelineSelection, Language, Theme, HistorySelection, Dump }

public sealed class MainViewModel : IDisposable
{
    private readonly IAppServices services;
    private CancellationTokenSource? operation;
    private CancellationTokenSource? dumpRead;
    public bool DumpReading => dumpRead is not null;
    public bool CanInspectDumps => !IsImported && services.DumpInspector is not null;
    private AppPage operationPage;
    private AppPage statusPage;
    private AppPage detailReturnPage = AppPage.Incidents;
    private AnalysisMode operationMode;
    private AnalysisMode statusMode;
    internal long FeedbackRevision { get; private set; }
    private bool captureAttempted;
    private Task? inventoryRefreshTask;
    private IReadOnlyList<IncidentRow> rows = [];
    public MainViewModel(IAppServices services, LocalizationService? text = null)
    {
        this.services = services;
        Text = text ?? new LocalizationService();
        Settings = services.LoadSettings();
        Text.SetCulture(Settings.Language);
        Period = Settings.Period;
        FollowUp = new(services.DataDirectory, Settings.RetentionDays);
        Capture = services.CreateCaptureWorkflow();
        if (Capture is not null) Capture.Changed += OnCaptureChanged;
    }
    private void OnCaptureChanged() => Changed?.Invoke(ViewChange.State);
    public event Action<ViewChange>? Changed;
    public LocalizationService Text { get; }
    public CaptureWorkflow? Capture { get; }
    public FollowUpWorkflow FollowUp { get; }
    public UserSettings Settings { get; private set; }
    private bool systemReducedMotion;
    public bool MotionReduced => Settings.ReduceMotion || systemReducedMotion;

    public void ReadMotionPreference() => systemReducedMotion = services.PreferReducedMotion;
    public AppPage Page { get; private set; } = AppPage.Home;
    public AppPage AnalyzeDestination { get; private set; } = AppPage.Analyze;
    public AppPage DetailReturnPage => detailReturnPage;
    public AnalysisMode AnalysisMode { get; private set; } = AnalysisMode.Recent;
    public DashboardMode DashboardMode { get; private set; } = DashboardMode.Essential;
    public int DashboardRangeDays { get; private set; } = 7;
    public int? SelectedDashboardBucketIndex { get; private set; }
    public string? SelectedHealthGroupKey { get; private set; }
    public AnalysisPeriod Period { get; set; } = AnalysisPeriod.Week;
    public DateTimeOffset CustomFrom { get; set; } = DateTimeOffset.Now.AddDays(-7);
    public DateTimeOffset CustomTo { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset AroundTime { get; set; } = DateTimeOffset.Now.AddMinutes(-10);
    public int WindowMinutes { get; set; } = 5;
    public bool IsBusy { get; private set; }
    public bool HasAnalysis { get; private set; }
    public bool IsImported { get; private set; }
    public GuidedIncidentSearch? GuidedSearch { get; private set; }
    public bool IsAround { get; private set; }
    public string StatusKey { get; private set; } = "Ready";
    public string TechnicalError { get; private set; } = string.Empty;
    public double LastDurationSeconds { get; private set; }
    public DateTimeOffset? LastRun { get; private set; }
    public DateTimeOffset? LastRequestedFromUtc { get; private set; }
    public DateTimeOffset? LastRequestedToUtc { get; private set; }
    public ScanResult Result { get; private set; } = ScanResult.Empty(DateTimeOffset.UtcNow);
    public DateTimeOffset DisplayedAnalysisFromUtc => IsImported
        ? Result.Coverage.Where(item => item.ExaminedFromUtc.HasValue).Select(item => item.ExaminedFromUtc!.Value).DefaultIfEmpty(Result.Incidents.Count > 0 ? Result.Incidents.Min(item => item.StartTimeUtc) : Result.StartedUtc).Min()
        : LastRequestedFromUtc ?? Result.StartedUtc;
    public DateTimeOffset DisplayedAnalysisToUtc => IsImported
        ? Result.Coverage.Where(item => item.ExaminedToUtc.HasValue).Select(item => item.ExaminedToUtc!.Value).DefaultIfEmpty(Result.Incidents.Count > 0 ? Result.Incidents.Max(item => item.StartTimeUtc) : Result.FinishedUtc).Max()
        : LastRequestedToUtc ?? Result.FinishedUtc;
    public IncidentRow? Selected { get; private set; }
    public IncidentFilter Filter { get; private set; } = new();
    public IReadOnlyList<IncidentRow> AllRows => rows;
    public IReadOnlyList<IncidentRow> FilteredRows { get; private set; } = [];
    public IReadOnlyList<IncidentRow> RecentSignificant => rows.Where(row => row.Priority != AttentionLevel.Background)
        .OrderBy(row => row.Priority).ThenByDescending(row => row.Incident.StartTimeUtc)
        .DistinctBy(row => row.Incident.Signature).Take(6).ToArray();
    public int AttentionCount => rows.Count(row => row.Priority == AttentionLevel.Attention);
    public int KnowingCount => rows.Count(row => row.Priority == AttentionLevel.Knowing);
    public int BackgroundCount => rows.Count(row => row.Priority == AttentionLevel.Background);
    public List<ImportRow> Imports { get; } = [];
    public IReadOnlyList<DiagnosticReadinessItem> Readiness { get; private set; } = [];
    public IReadOnlyDictionary<string, string> Inventory { get; private set; } = new Dictionary<string, string>();
    public SystemInventorySnapshot SystemInventory { get; private set; } = new([]);
    public IReadOnlyList<HistoryRow> History { get; private set; } = [];
    public HistoryRow? SelectedHistory { get; private set; }
    public string StatusText => StatusKey == "AnalysisComplete" ? Text.Format(StatusKey, AttentionCount, KnowingCount) : Text.Get(StatusKey);
    public bool HasVisibleStatus => StatusKey != "Ready" && (IsBusy || statusPage == Page);
    // Location is derived from the existing status owner, never a second error state.
    public bool HasLocalFeedback => HasVisibleStatus && statusPage == Page &&
        (Page is AppPage.Export or AppPage.History || Page == AppPage.Analyze && statusMode == AnalysisMode);
    public string? DataDirectory => services.DataDirectory;
    public string Origin => Text.Get(IsImported ? "ImportedData" : "LocalSystem");

    public void Navigate(AppPage page) => Navigate(page, ViewChange.Page);

    private void Navigate(AppPage page, ViewChange change)
    {
        if (Page == AppPage.Detail && page != AppPage.Detail) dumpRead?.Cancel();
        if (change == ViewChange.Page && Page != page && !IsBusy) { StatusKey = "Ready"; TechnicalError = string.Empty; }
        Page = page;
        if (page is AppPage.Analyze or AppPage.Capture) AnalyzeDestination = page;
        Changed?.Invoke(change);
        // Initialize the relocated page once; tab revisits keep target/Preview edits intact.
        if (page == AppPage.Capture && !IsBusy && !captureAttempted && Capture is not null)
        {
            captureAttempted = true;
            _ = Capture.RefreshAsync();
        }
    }
    public void OpenAnalyze(AnalysisMode mode)
    {
        if (AnalysisMode != mode && Page == AppPage.Analyze) ClearFeedback();
        AnalysisMode = mode;
        Navigate(AppPage.Analyze);
    }
    public void ClearFeedback()
    {
        if (IsBusy) return;
        FeedbackRevision++;
        StatusKey = "Ready";
        TechnicalError = string.Empty;
        Changed?.Invoke(ViewChange.State);
    }
    public void ClearValidationFeedback()
    {
        if (Page == AppPage.Analyze && StatusKey == "InvalidTimeRange") ClearFeedback();
    }
    public void SelectHistory(HistoryRow row)
    {
        if (ReferenceEquals(SelectedHistory, row)) return;
        SelectedHistory = row;
        Changed?.Invoke(ViewChange.HistorySelection);
    }
    public void Select(IncidentRow row)
    {
        if (Selected?.Incident.Id != row.Incident.Id) dumpRead?.Cancel();
        if (Page != AppPage.Detail) detailReturnPage = Page is AppPage.Home or AppPage.Health or AppPage.Analyze ? Page : AppPage.Incidents;
        Selected = row;
        Navigate(AppPage.Detail);
    }

    public void BackFromDetail() => Navigate(detailReturnPage);

    public void SetDashboardMode(DashboardMode mode)
    {
        if (DashboardMode == mode) return;
        DashboardMode = mode;
        Changed?.Invoke(ViewChange.Presentation);
    }

    public void SetDashboardRange(int days)
    {
        if (days is not (1 or 7 or 30 or 90) || DashboardRangeDays == days) return;
        DashboardRangeDays = days;
        Changed?.Invoke(ViewChange.Presentation);
    }

    public void SelectDashboardBucket(int? index)
    {
        if (index is < 0 or >= 8 || SelectedDashboardBucketIndex == index) return;
        SelectedDashboardBucketIndex = index;
        Changed?.Invoke(ViewChange.TimelineSelection);
    }

    public void SelectHealthGroup(string? key)
    {
        if (SelectedHealthGroupKey == key) return;
        SelectedHealthGroupKey = key;
        Changed?.Invoke(ViewChange.Presentation);
    }

    public async Task InspectDumpAsync(DumpArtifact artifact)
    {
        if (DumpReading || IsImported || services.DumpInspector is not { } inspector ||
            Selected?.Incident is not { } incident || !incident.DumpArtifacts.Contains(artifact)) return;
        var scan = Result;
        using var cancellation = new CancellationTokenSource();
        dumpRead = cancellation;
        Changed?.Invoke(ViewChange.Dump);
        try
        {
            DumpInspection inspected;
            try { inspected = await inspector.InspectAsync(incident, artifact, cancellation.Token).ConfigureAwait(true); }
            catch (OperationCanceledException) { inspected = new(artifact.Id, DumpFormat.Unknown, DumpReadStatus.Cancelled); }
            if (cancellation.IsCancellationRequested)
                inspected = new(artifact.Id, DumpFormat.Unknown, DumpReadStatus.Cancelled,
                    artifact.IsShared ? DumpAssociation.SharedCandidate : DumpAssociation.Candidate);
            if (!ReferenceEquals(scan, Result)) return;
            var updated = incident with
            {
                DumpInspections = incident.DumpInspections.Where(item => item.ArtifactId != artifact.Id).Append(inspected).ToArray()
            };
            Result = scan with { Incidents = scan.Incidents.Select(item => item.Id == incident.Id ? updated : item).ToArray() };
            RebuildRows();
        }
        finally
        {
            dumpRead = null;
            Changed?.Invoke(ViewChange.Dump);
        }
    }

    public void CancelDumpRead() => dumpRead?.Cancel();
    public void SetFilter(IncidentFilter filter)
    {
        Filter = filter;
        FilteredRows = rows.Where(filter.Matches).ToArray();
        Changed?.Invoke(ViewChange.Filter);
    }
    public void ViewOccurrences()
    {
        if (Selected is null) return;
        var pattern = Result.Patterns.FirstOrDefault(item => item.IncidentIds.Contains(Selected.Incident.Id));
        SetFilter(new IncidentFilter(Occurrences: pattern?.IncidentIds.ToHashSet() ?? [Selected.Incident.Id]));
        Navigate(AppPage.Incidents);
    }
    public void ShowPriority(AttentionLevel? priority) { SetFilter(new(Priority: priority)); Navigate(AppPage.Incidents); }
    public void ShowDashboardIncidents(AttentionLevel? priority = null)
    {
        var to = DisplayedAnalysisToUtc;
        // The range chooser describes the next local run. These links always
        // refer to the displayed analysis, even for an imported report.
        SetFilter(new IncidentFilter(Priority: priority, From: DisplayedAnalysisFromUtc, To: to));
        Navigate(AppPage.Incidents);
    }
    public void SetResult(ScanResult result, bool imported = false, bool around = false)
    {
        ReplaceResult(result, imported, around);
        Changed?.Invoke(ViewChange.Results);
    }

    private void ReplaceResult(ScanResult result, bool imported, bool around)
    {
        dumpRead?.Cancel();
        Result = result;
        GuidedSearch = null;
        IsImported = imported;
        IsAround = around;
        HasAnalysis = true;
        SelectedDashboardBucketIndex = null;
        Selected = null;
        Filter = new();
        RebuildRows();
    }
    private void RebuildRows()
    {
        var selectedId = Selected?.Incident.Id;
        var counts = OccurrenceCounts(Result);
        var reportCounts = Result.Incidents.Select(item => (Key: PresentationPolicy.ReportReferenceKey(item), item.Id))
            .Where(item => item.Key is not null).GroupBy(item => item.Key!).ToDictionary(group => group.Key, group => group.Select(item => item.Id).Distinct().Count());
        rows = Result.Incidents.OrderByDescending(item => item.StartTimeUtc).Select(item => new IncidentRow(item, Text,
            counts.GetValueOrDefault(item.Id, 1), reportCounts.GetValueOrDefault(PresentationPolicy.ReportReferenceKey(item) ?? "", 1))).ToArray();
        Selected = rows.FirstOrDefault(item => item.Incident.Id == selectedId);
        FilteredRows = rows.Where(Filter.Matches).ToArray();
    }
    public async Task AnalyzeDashboardAsync()
    {
        if (IsBusy) return;
        var now = DateTimeOffset.Now;
        Period = DashboardRangeDays switch
        {
            1 => AnalysisPeriod.Day,
            30 => AnalysisPeriod.Month,
            90 => AnalysisPeriod.Custom,
            _ => AnalysisPeriod.Week
        };
        if (DashboardRangeDays == 90)
        {
            CustomFrom = now.AddDays(-90);
            CustomTo = now;
        }
        await AnalyzeAsync(returnPage: AppPage.Home).ConfigureAwait(true);
    }

    public void SearchCurrentReport(GuidedIncidentSearch search)
    {
        if (!IsImported || !HasAnalysis || IsBusy) return;
        GuidedSearch = search;
        Changed?.Invoke(ViewChange.Page);
    }

    public async Task AnalyzeAsync(bool around = false, GuidedIncidentSearch? guided = null, AppPage? returnPage = null)
    {
        if (IsBusy) return;
        ClearFeedback();
        var now = DateTimeOffset.UtcNow;
        var to = around ? AroundTime.ToUniversalTime().AddMinutes(WindowMinutes) : Period == AnalysisPeriod.Custom ? CustomTo.ToUniversalTime() : now;
        var from = around ? AroundTime.ToUniversalTime().AddMinutes(-WindowMinutes) : Period switch
        {
            AnalysisPeriod.Day => now.AddDays(-1), AnalysisPeriod.Month => now.AddDays(-30),
            AnalysisPeriod.Custom => CustomFrom.ToUniversalTime(), _ => now.AddDays(-7)
        };
        if (around && to > now && AroundTime.ToUniversalTime() <= now) to = now;
        if (to < from || from > now || to - from > TimeSpan.FromDays(90) || WindowMinutes is < 1 or > 60)
        { Notify("InvalidTimeRange"); return; }
        using var cancellation = BeginOperation("ReadingSources");
        var watch = Stopwatch.StartNew();
        AppPage? destination = null;
        try
        {
            // Progress<T> posts callbacks. A queued read can otherwise overwrite
            // the save, cancellation or error message after collection has ended.
            var gate = new Lock();
            var reading = true;
            var progress = new Progress<string>(key =>
            {
                lock (gate)
                    if (reading && !cancellation.IsCancellationRequested && operation == cancellation) Notify(key);
            });
            ScanResult result;
            try { result = await services.AnalyzeAsync(from, to, progress, cancellation.Token).ConfigureAwait(true); }
            finally { lock (gate) reading = false; }
            cancellation.Token.ThrowIfCancellationRequested();
            Notify("SavingHistory");
            try { await services.SaveAsync(result, Settings.RetentionDays, Metadata(result, around ? "around" : "recent", from, to, watch.Elapsed), cancellation.Token).ConfigureAwait(true); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            { TechnicalError = exception.GetType().Name; Notify("HistoryError"); }
            LastRun = DateTimeOffset.UtcNow;
            LastRequestedFromUtc = from; LastRequestedToUtc = to;
            await FollowUp.ReassessAsync(result, imported: false).ConfigureAwait(true);
            ReplaceResult(result, imported: false, around);
            GuidedSearch = guided;
            if (StatusKey != "HistoryError") Notify("AnalysisComplete");
            destination = statusPage = returnPage ?? (guided is null ? AppPage.Home : AppPage.Analyze);
        }
        catch (OperationCanceledException) { Notify("AnalysisCancelled"); }
        catch (Exception exception) { Fail("AnalysisError", exception); }
        finally
        {
            if (destination.HasValue) LastDurationSeconds = watch.Elapsed.TotalSeconds;
            FinishAnalysis(destination);
        }
    }
    internal async Task<bool> ReadTrialAsync(FollowUpCase item, TrialSession session, CancellationToken token,
        Action<IReadOnlyList<SourceCoverage>>? receipt = null)
    {
        bool StillSelected() => !IsImported && !IsBusy && Page == AppPage.FollowUp && ReferenceEquals(FollowUp.Current, item);
        if (!StillSelected() || session.LaunchUnverified || !item.Sessions.Any(s => ReferenceEquals(s, session)) ||
            session.StartUtc >= session.EndUtc || session.EndUtc > DateTimeOffset.UtcNow) return false;
        token.ThrowIfCancellationRequested();
        var result = await services.ReadTrialAsync(session.StartUtc, session.EndUtc, token).ConfigureAwait(true);
        token.ThrowIfCancellationRequested();
        if (!StillSelected() || result.Coverage.Any(c => c.SourceType == SourceType.Imported) ||
            result.StartedUtc != session.StartUtc || result.FinishedUtc != session.EndUtc ||
            result.Incidents.Any(i => i.FromImportedReport || i.StartTimeUtc <= session.StartUtc || i.StartTimeUtc > session.EndUtc))
            return false;
        await FollowUp.ReassessAsync(result, false).ConfigureAwait(true);
        if (FollowUp.Error || FollowUp.Current is null) return false;
        receipt?.Invoke(result.Coverage);
        return true;
    }

    public void Cancel() { operation?.Cancel(); if (IsBusy) Notify("Cancelling"); }
    public void AddImports(IEnumerable<string> paths)
    {
        if (IsBusy) return;
        foreach (var path in paths.Take(21))
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 32767 || path.Contains('\0')) continue;
            if (Imports.Any(row => string.Equals(row.Path, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))) continue;
            if (Imports.Count >= 20) { Notify("ImportLimit"); break; }
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var supported = extension is ".zip" or ".json" or ".ips" or ".jsonl" ||
                OperatingSystem.IsWindows() && extension is ".evtx" or ".wer";
            Imports.Add(new(path, supported ? "ImportReady" : "ImportUnsupported"));
        }
        Changed?.Invoke(ViewChange.Page);
    }
    public void RemoveImport(int index)
    {
        if (IsBusy || index < 0 || index >= Imports.Count) return;
        Imports.RemoveAt(index);
        ClearFeedback();
        Changed?.Invoke(ViewChange.Page);
    }

    public async Task AnalyzeImportsAsync()
    {
        if (IsBusy || Imports.Count == 0) return;
        using var cancellation = BeginOperation("ReadingSources");
        AppPage? destination = null;
        try
        {
            // A standalone report may not contain a host identity after redaction. Never
            // pool it with records from another selection, even if the app and times agree.
            var readable = Imports.Where(r => r.StatusKey != "ImportUnsupported").ToArray();
            if (readable.Length > 1 && readable.Any(r => Path.GetExtension(r.Path).ToLowerInvariant() is ".zip" or ".json"))
            {
                Notify("TrackSeparate");
                return;
            }
            var received = 0;
            var observations = new Dictionary<Guid, NormalizedEvent>();
            var events = new List<NormalizedEvent>();
            var coverage = new List<SourceCoverage>();
            for (var index = 0; index < Imports.Count; index++)
            {
                var row = Imports[index];
                if (row.StatusKey == "ImportUnsupported") continue;
                var imported = await services.ImportAsync(row.Path, cancellation.Token).ConfigureAwait(true);
                // Count every input record against the budget, even duplicate or conflicting observations.
                received += imported.Batch.Events.Count;
                var additions = new Dictionary<Guid, NormalizedEvent>();
                var conflict = imported.Errors.Count != 0 || received > 20_000 || coverage.Count + imported.Batch.Coverage.Count > 4096;
                if (!conflict)
                {
                    foreach (var item in imported.Batch.Events)
                    {
                        if (!observations.TryGetValue(item.Id, out var previous) && !additions.TryGetValue(item.Id, out previous))
                        {
                            additions.Add(item.Id, item);
                            continue;
                        }
                        if (previous with { Fields = item.Fields, SourceReference = item.SourceReference } != item ||
                            previous.Fields.Count != item.Fields.Count || previous.Fields.Any(pair =>
                                !item.Fields.TryGetValue(pair.Key, out var value) || pair.Value != value))
                        {
                            conflict = true;
                            break;
                        }
                    }
                }
                if (conflict)
                {
                    Imports[index] = row with { StatusKey = "ImportRejected" };
                    continue;
                }
                Imports[index] = row with { StatusKey = "ImportAccepted" };
                foreach (var item in additions.Values)
                    if (observations.TryAdd(item.Id, item)) events.Add(item);
                coverage.AddRange(imported.Batch.Coverage);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            if (!Imports.Any(row => row.StatusKey == "ImportAccepted")) { Notify("ImportRejected"); return; }
            var result = await services.AnalyzeImportedAsync(new EventBatch(events, coverage), cancellation.Token).ConfigureAwait(true);
            cancellation.Token.ThrowIfCancellationRequested();
            try
            {
                var metadata = await Task.Run(() => ImportedMetadata(result, events, Settings.RetentionDays > 0), cancellation.Token).ConfigureAwait(true);
                await services.SaveAsync(result, Settings.RetentionDays, metadata, cancellation.Token).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is not OperationCanceledException) { TechnicalError = exception.GetType().Name; Notify("HistoryError"); }
            LastRun = DateTimeOffset.UtcNow;
            ReplaceResult(result, imported: true, around: false);
            LastRequestedFromUtc = result.StartedUtc; LastRequestedToUtc = result.FinishedUtc;
            if (StatusKey != "HistoryError") Notify("ImportedAnalysis");
            destination = statusPage = AppPage.Home;
        }
        catch (OperationCanceledException) { Notify("AnalysisCancelled"); }
        catch (Exception exception) { Fail("ImportRejected", exception); }
        finally { FinishAnalysis(destination); }
    }

    // Present one coherent snapshot after the last asynchronous step. A cancelled
    // save leaves the caller's previous scope, results and selection intact.
    private void FinishAnalysis(AppPage? destination)
    {
        EndOperation();
        if (destination is { } page) Navigate(page, ViewChange.Results);
        else Changed?.Invoke(ViewChange.Page);
    }

    public async Task RefreshReadinessAsync()
    {
        if (IsBusy) return;
        using var cancellation = BeginOperation("CheckingSources");
        try { Readiness = await services.ReadinessAsync(cancellation.Token).ConfigureAwait(true); Notify("ReadinessComplete"); }
        catch (OperationCanceledException) { Notify("AnalysisCancelled"); }
        catch (Exception exception) { Fail("SourceUnavailable", exception); }
        finally { EndOperation(); Changed?.Invoke(ViewChange.Page); }
    }
    public Task RefreshInventoryAsync()
    {
        if (IsBusy) return inventoryRefreshTask ?? Task.CompletedTask;
        return inventoryRefreshTask = RefreshInventoryCoreAsync();
    }
    private async Task RefreshInventoryCoreAsync()
    {
        using var cancellation = BeginOperation("ReadingSources");
        try
        {
            SystemInventory = await services.SystemInventoryAsync(cancellation.Token).ConfigureAwait(true);
            Inventory = SystemInventory.ToSummary();
            Notify("Ready");
        }
        catch (OperationCanceledException) { Notify("AnalysisCancelled"); }
        catch (Exception exception) { Fail("SourceUnavailable", exception); }
        finally { EndOperation(); Changed?.Invoke(ViewChange.Page); }
    }
    public async Task RefreshHistoryAsync()
    {
        if (IsBusy) return;
        using var cancellation = BeginOperation("LoadingHistory");
        try
        {
            var selectedId = SelectedHistory?.Scan.Id;
            History = (await services.LoadHistoryAsync(cancellation.Token).ConfigureAwait(true)).Select(item => new HistoryRow(item, Text)).ToArray();
            SelectedHistory = History.FirstOrDefault(row => row.Scan.Id == selectedId) ?? (History.Count > 0 ? History[0] : null);
            Notify("Ready");
        }
        catch (Exception exception) { Fail("HistoryError", exception); }
        finally { EndOperation(); Changed?.Invoke(ViewChange.Page); }
    }
    public void ChangeSettings(UserSettings settings)
    {
        try { services.SaveSettings(settings); }
        catch (Exception exception) { Fail("SettingsError", exception); Changed?.Invoke(ViewChange.Theme); return; }
        var languageChanged = Settings.Language != settings.Language;
        Settings = settings;
        Period = settings.Period;
        if (languageChanged) { Text.SetCulture(settings.Language); RebuildRows(); }
        _ = FollowUp.RetainAsync(settings.RetentionDays);
        Changed?.Invoke(languageChanged ? ViewChange.Language : ViewChange.Theme);
    }
    public async Task ClearDataAsync()
    {
        if (IsBusy) return;
        using var cancellation = BeginOperation("ClearingData");
        try
        {
            await services.ClearAsync(cancellation.Token).ConfigureAwait(true);
            await FollowUp.RemoveAsync().ConfigureAwait(true);
            SetResult(ScanResult.Empty(DateTimeOffset.UtcNow));
            HasAnalysis = false;
            LastRun = null;
            LastRequestedFromUtc = null; LastRequestedToUtc = null;
            Imports.Clear();
            History = []; SelectedHistory = null;
            Notify(FollowUp.Error ? "HistoryError" : "DataCleared");
        }
        catch (Exception exception) { Fail("HistoryError", exception); }
        finally { EndOperation(); Changed?.Invoke(ViewChange.Page); }
    }
    public void Notify(string key, AppPage? origin = null, long? revision = null)
    {
        if (revision is { } expected && expected != FeedbackRevision) return;
        StatusKey = key;
        statusPage = origin ?? (operation is null ? Page : operationPage);
        statusMode = operation is null ? AnalysisMode : operationMode;
        Changed?.Invoke(ViewChange.State);
    }
    public void Fail(string key, Exception exception, AppPage? origin = null, long? revision = null)
    {
        if (revision is { } expected && expected != FeedbackRevision) return;
        TechnicalError = exception.GetType().Name;
        Notify(key, origin, revision);
    }
    private CancellationTokenSource BeginOperation(string status)
    {
        FeedbackRevision++;
        operation = new CancellationTokenSource();
        operationPage = Page;
        operationMode = AnalysisMode;
        IsBusy = true;
        TechnicalError = string.Empty;
        Notify(status);
        return operation;
    }
    private void EndOperation() { operation = null; IsBusy = false; Changed?.Invoke(ViewChange.State); }
    private static Dictionary<Guid, int> OccurrenceCounts(ScanResult result) =>
        result.Patterns.SelectMany(pattern => pattern.IncidentIds.Select(id => (id, pattern.IncidentIds.Count)))
            .GroupBy(item => item.id).ToDictionary(group => group.Key, group => group.Max(item => item.Count));

    private static ScanHistoryMetadata ImportedMetadata(ScanResult result, IReadOnlyList<NormalizedEvent> events, bool retain) =>
        Metadata(result, "imported", result.StartedUtc, result.FinishedUtc, TimeSpan.Zero) with
        { ImportFingerprint = retain ? FaultWitnessStore.ImportFingerprint(events) : null };

    private static ScanHistoryMetadata Metadata(ScanResult result, string type, DateTimeOffset from, DateTimeOffset to, TimeSpan duration)
    {
        var counts = OccurrenceCounts(result);
        var priorities = result.Incidents.CountBy(item => PresentationPolicy.Classify(item, counts.GetValueOrDefault(item.Id, 1))).ToDictionary();
        return new ScanHistoryMetadata(type, from, to, (long)duration.TotalMilliseconds,
            priorities.GetValueOrDefault(AttentionLevel.Attention), priorities.GetValueOrDefault(AttentionLevel.Knowing),
            priorities.GetValueOrDefault(AttentionLevel.Background),
            string.Join("; ", result.Coverage.Select(item => $"{PresentationPolicy.SourceKey(item)}={item.State}")));
    }
    public void Dispose() { dumpRead?.Cancel(); if (Capture is not null) Capture.Changed -= OnCaptureChanged; operation?.Cancel(); operation?.Dispose(); }
}
