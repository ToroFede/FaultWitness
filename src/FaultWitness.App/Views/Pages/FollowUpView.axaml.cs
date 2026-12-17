using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FaultWitness.App.Presentation;
using FaultWitness.Core;
using FaultWitness.Platform;

namespace FaultWitness.App.Views.Pages;

public sealed partial class FollowUpView : UserControl
{
    private MainViewModel model = null!;
    private FollowUpWorkflow Workflow => model.FollowUp;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private CancellationTokenSource? observation;
    private CancellationTokenSource? reading;
    private TrialSession[] windows = [];
    private bool preparing;
    private DateTimeOffset? partiallyRead;
    internal Task Reading { get; private set; } = Task.CompletedTask;
    private readonly Stopwatch stopwatch = new();
    private TrialSession? draft;
    private DateTimeOffset started;
    private Incident? candidate;
    private int page;
    private bool saving;
    private bool active;
    public event Action? ReturnRequested;
    private string T(string key) => model.Text.Get(key);
    private string F(string key, params object[] args) => model.Text.Format(key, args);
    private static readonly TrialDeclaration[] Answers = [TrialDeclaration.Unknown, TrialDeclaration.Closed, TrialDeclaration.Hung, TrialDeclaration.Restarted];
    private static readonly TrialChangeKind[] Kinds = [TrialChangeKind.Settings, TrialChangeKind.Version, TrialChangeKind.Other];

    public FollowUpView()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Tick();
        DetachedFromVisualTree += (_, _) => Leave();
    }

    private void Resize(object? sender, SizeChangedEventArgs args)
    {
        TrialColumns.Columns = args.NewSize.Width >= 800 ? 2 : 1;
        if (active) UpdateShortcuts();
    }

    private void UpdateShortcuts()
    {
        var needsRead = !model.IsImported && DataContext is FollowUpPresentation { NeedsRead: true };
        JumpToTrial.IsVisible = TrialColumns.Columns == 1 && TrialOptions.IsVisible && !needsRead;
        Investigate.Classes.Set("primary-action", needsRead);
        Investigate.Classes.Set("secondary-action", !needsRead);
        StartGuided.Classes.Set("primary-action", !needsRead);
        StartGuided.Classes.Set("secondary-action", needsRead);
        CheckLocal.IsVisible = TrialOptions.IsVisible && !model.IsImported && Workflow.Current is not null && windows.Length > 0;
        Investigate.IsVisible = !ConsentPanel.IsVisible;
    }

    private void PrepareTrial(object? sender, RoutedEventArgs args)
    {
        Scenario.Focus();
        ActionsCard.BringIntoView();
    }

    public void Open(MainViewModel vm, Incident? incident)
    {
        model = vm;
        active = true;
        candidate = vm.IsImported ? null : incident;
        page = 0;
        Scenario.ItemsSource = Enum.GetNames<TrialScenario>().Select(s => T("Track" + s)).ToArray();
        Scenario.SelectedIndex = (int)(Workflow.Current is { Sessions.Count: > 0 } saved ? saved.Sessions[^1].Scenario : TrialScenario.Usual);
        Outcome.ItemsSource = Enum.GetNames<TrialDeclaration>().Select(d => T("Track" + d)).ToArray();
        Recollection.ItemsSource = Answers.Select(d => T("Track" + d)).ToArray();
        ChangeKind.ItemsSource = Kinds.Select(k => T("Track" + k)).ToArray();
        ChangeKind.SelectedIndex = 0;
        Refresh();
    }

    private void Refresh()
    {
        if (!active) return;
        var current = Workflow.Current;
        var pending = candidate is null ? null : FollowUpCase.Start(candidate, model.IsImported, DateTimeOffset.UtcNow);
        var item = current ?? pending;
        var presentation = new FollowUpPresentation(model.Text, current, page);
        DataContext = presentation;
        CaseName.Text = item?.AppName ?? T("TrackTitle");
        CaseOrigin.Text = item is null ? "" : T("Category" + item.Category) + " · " + presentation.Stamp(item.OriginUtc);
        Privacy.Text = Workflow.Persistent ? F("TrackPrivacy", model.Settings.RetentionDays) : T("TrackEphemeral");
        Offer.IsVisible = current is null;
        PlanCard.IsVisible = WatchCase.IsVisible = current is null && pending is not null && !Workflow.Error;
        windows = current?.Sessions.Where(s => !s.LaunchUnverified).Reverse().ToArray() ?? [];
        BeginCase.IsVisible = PlanCard.IsVisible;
        ReadScope.Text = T(DesktopServices.TrialSourceKey);
        Assessment.IsVisible = ActionsCard.IsVisible = Controls.IsVisible = current is not null;
        ObserveConsent.IsVisible = !model.IsImported;
        UpdateShortcuts();
        LogCard.IsVisible = current is not null && (presentation.Count > 0 || current.Declaration != TrialDeclaration.Unknown);
        CaseNotice.IsVisible = Workflow.Error || current is not null && pending is not null &&
            (current.SignatureKey != pending.SignatureKey || current.AppName != pending.AppName);
        CaseNotice.Text = T(Workflow.Error ? "TrackSaveError" : "TrackBusy");
        Removal.IsVisible = current is not null || Workflow.Error;
        if (current is null)
        {
            // A damaged or unreadable local case may still be removed explicitly.
            Controls.IsVisible = Workflow.Error;
            ChangeDetails.IsVisible = RecallDetails.IsVisible = CheckLocal.IsVisible = false;
            BeginCase.IsVisible &= !Workflow.Error;
            return;
        }
        ChangeDetails.IsVisible = RecallDetails.IsVisible = true;
        ModuleLimit.IsVisible = model.DashboardMode != DashboardMode.Essential &&
            !current.Sessions.Any(s => s.Signals.Any(x => x.Kind == TrialSignalKind.Module));
        var result = presentation.Assessment!;
        CaseStatus.Text = result.Reason == FollowUpReason.NoSession && current.Changes.Count == 0
            ? T("CheckReady") : T("Track" + result.Status);
        CaseStatus.Classes.Set("caution", result.Status is FollowUpStatus.Recurs or FollowUpStatus.Unreliable);
        CaseReason.Text = preparing && current.Sessions.Count == 0 ? T("CheckFirst") : presentation.Reason;
        PlanAdvice.IsVisible = current.Changes.Count == 0 && (preparing ||
            current.Sessions.Any(s => s.HasTechnicalCoverage && result.Diary[s] == TrialInclusion.Affected));
        Rates.IsVisible = RateTitle.IsVisible = current.Sessions.Count > 0;
        if (result.Reason == FollowUpReason.NoBaseline && presentation.NeedsRead)
        {
            if (partiallyRead == presentation.LatestTrial!.StartUtc) CaseReason.Text = T("CheckPartial");
            else CaseStatus.Text = T("CheckNotRead");
        }
        ReportLine.IsVisible = presentation.LatestReport.Length != 0;
        CoverageGap.IsVisible = presentation.NeedsRead && result.Reason != FollowUpReason.NoBaseline;
        var shortTrials = result.Diary.Where(d => d.Value == TrialInclusion.TooShort).Select(d => d.Key).ToArray();
        Exposure.Text = result.MinimumExposure is { } minimum && result.LongestAfter is { } longest
            ? F("TrackImpact", presentation.Duration(minimum), presentation.Duration(longest)) : "";
        if (shortTrials.Length > 0)
            Exposure.Text += Environment.NewLine + T("TrialOut") + " · " + T("TrackTooBrief") + " · " +
                (shortTrials.Length == 1 ? presentation.Duration(shortTrials[0].EndUtc - shortTrials[0].StartUtc) :
                    shortTrials.Length.ToString(model.Text.Culture));
        Exposure.IsVisible = Exposure.Text.Length > 0;
        var changed = current.Changes.Count > 0;
        Baseline.IsVisible = changed;
        Grid.SetColumn(CurrentScore, changed ? 1 : 0);
        Grid.SetColumnSpan(CurrentScore, changed ? 1 : 2);
        Boundary.Text = F("TrackBoundary", presentation.Stamp(current.BoundaryUtc),
            T(changed ? "Track" + current.Changes[^1].Kind : "TrackSince"));
        PeriodLabel.Text = T(changed ? "TrackAfter" : "TrackSince");
        BeforeCount.Text = Ratio(result.BeforeMatches, result.BeforeCount);
        AfterCount.Text = result.Reason == FollowUpReason.ShortExposure
            ? T("TrackTooBrief") : Ratio(result.AfterMatches, result.AfterCount);
        AfterCount.Classes.Set("caution", result.AfterMatches > 0 || result.Reason == FollowUpReason.ShortExposure);
        ObservationTerms.Text = F("TrackConsent", current.AppName);
        Recollection.SelectedIndex = Math.Max(0, Array.IndexOf(Answers, current.Declaration));
        Declaration.Text = T("TrackReported") + " · " + T("Track" + current.Declaration);
        Declaration.IsVisible = current.Declaration != TrialDeclaration.Unknown;
        Paging.IsVisible = presentation.Count > FollowUpPresentation.PageSize;
        var pages = (presentation.Count + FollowUpPresentation.PageSize - 1) / FollowUpPresentation.PageSize;
        Position.Text = Ratio(page + 1, pages);
        Newer.IsEnabled = page > 0;
        Older.IsEnabled = page + 1 < pages;
        string Ratio(int count, int total) => total == 0 ? "—" : string.Create(model.Text.Culture, $"{count} / {total}");
    }

    private void Tick() => Elapsed.Text = stopwatch.Elapsed.ToString(@"hh\:mm\:ss", model.Text.Culture);

    private void SetTrial(bool timing, bool receipt)
    {
        if (DataContext is FollowUpPresentation { Assessment: { } result })
        {
            var status = result.Reason == FollowUpReason.NoSession && Workflow.Current?.Changes.Count == 0
                ? T("CheckReady") : T("Track" + result.Status);
            CaseStatus.Text = timing ? T("TrialLive") : receipt ? T("CheckFinished") : status;
            var display = (FollowUpPresentation)DataContext;
            CaseReason.Text = receipt ? T("CheckSaveNext") : !timing ? display.Reason :
                Workflow.Current?.Sessions.Count > 0 ? F("TrialLast", status) : T("CheckInProgress");
            ReportLine.IsVisible = !timing && !receipt && display.LatestReport.Length != 0;
            CoverageGap.IsVisible = !timing && !receipt && display.NeedsRead && result.Reason != FollowUpReason.NoBaseline;
            Exposure.IsVisible = !timing && !receipt && Exposure.Text?.Length > 0;
            CaseStatus.Classes.Set("caution", !timing && !receipt && result.Status is FollowUpStatus.Recurs or FollowUpStatus.Unreliable);
            ActionTitle.IsVisible = !timing && !receipt;
        }
        ActiveTrial.IsVisible = timing;
        TrialReceipt.IsVisible = receipt;
        TrialOptions.IsVisible = Controls.IsVisible = !timing && !receipt;
        UpdateShortcuts();
        if (!timing) { timer.Stop(); stopwatch.Stop(); }
    }

    private void Leave()
    {
        active = false;
        timer.Stop();
        observation?.Cancel();
        observation = null;
        reading?.Cancel();
        draft = null;
    }

    private async Task CommitAsync(Func<Task> action)
    {
        if (saving || !active || reading is not null) return;
        ConsentPanel.IsVisible = ReadFeedback.IsVisible = ReadDetails.IsVisible = false;
        saving = true;
        TrialColumns.IsEnabled = false;
        try
        {
            await action().ConfigureAwait(true);
            if (!active) return;
            if (!Workflow.Error)
            {
                page = 0;
                SetTrial(false, false);
                draft = null;
                ChangeDetails.IsExpanded = RecallDetails.IsExpanded = ObserveConsent.IsExpanded = false;
                CaseScroll.Offset = default;
            }
            Refresh();
            if (Workflow.Error) CaseScroll.Offset = default;
        }
        finally { TrialColumns.IsEnabled = true; saving = false; }
    }

    private async void Begin(object? sender, RoutedEventArgs args)
    {
        if (Workflow.Current is null && candidate is { } incident && !model.IsImported && model.Result.Incidents.Any(i => ReferenceEquals(i, incident)))
        {
            preparing = sender == BeginCase;
            await CommitAsync(() => Workflow.BeginAsync(incident, model.IsImported, model.Result)).ConfigureAwait(true);
            if (active && !Workflow.Error && Workflow.Current is not null)
                (JumpToTrial.IsVisible ? JumpToTrial : StartGuided).Focus();
        }
    }

    private TrialScenario Activity => (TrialScenario)Math.Max(0, Scenario.SelectedIndex);
    private void Start(bool auto)
    {
        if (reading is not null || !active || saving || Workflow.Current is null) return;
        ConsentPanel.IsVisible = ReadFeedback.IsVisible = ReadDetails.IsVisible = false;
        started = DateTimeOffset.UtcNow;
        stopwatch.Restart();
        Tick();
        timer.Start();
        SetTrial(true, false);
        EndGuided.IsVisible = !auto;
        StopTrial.Content = T(auto ? "TrackStop" : "Cancel");
        TrialStatus.Text = auto ? F("TrackWaiting", Workflow.Current!.AppName) : T("TrackManual");
        var focus = auto ? StopTrial : EndGuided;
        focus.Focus();
        focus.BringIntoView();
    }

    private void StartGuidedTrial(object? sender, RoutedEventArgs args) => Start(false);

    private async void StartObservation(object? sender, RoutedEventArgs args)
    {
        if (!active || saving || model.IsImported || observation is not null || Workflow.Current is not { } current) return;
        using var cancel = new CancellationTokenSource();
        observation = cancel;
        Start(true);
        var progress = new Progress<ObservationStage>(stage =>
        {
            if (observation == cancel && stage == ObservationStage.Running)
                TrialStatus.Text = F("TrackRunning", current.AppName);
        });
        try
        {
            var trial = await SelectedAppObserver.ObserveAsync(current.AppName, Activity,
                SelectedAppObserver.MaximumDuration, cancel.Token, progress).ConfigureAwait(true);
            if (active && observation == cancel) FinishTrial(trial);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            if (!active || observation != cancel) return;
            SetTrial(false, false);
            CaseNotice.Text = T("TrackTimedOut");
            CaseNotice.IsVisible = true;
            CaseScroll.Offset = default;
        }
        finally { if (observation == cancel) observation = null; }
    }

    private void Finish(object? sender, RoutedEventArgs args)
    {
        if (observation is null && stopwatch.IsRunning)
            FinishTrial(TrialSession.Guided(started, started + stopwatch.Elapsed, Activity, TrialDeclaration.Unknown));
    }

    private void FinishTrial(TrialSession sample)
    {
        draft = sample;
        SetTrial(false, true);
        Outcome.SelectedIndex = 0;
        TrialObserved.IsVisible = sample.Mode == TrialMode.Process;
        TrialObserved.Text = T(sample.Observation == TrialObservation.Incomplete ? "TrackTimedOut" : "Track" + sample.Observation);
        var p = (FollowUpPresentation)DataContext!;
        TrialTiming.Text = p.Stamp(sample.StartUtc) + " · " + p.Duration(sample.LaunchUnverified ? TimeSpan.Zero : sample.EndUtc - sample.StartUtc);
        Outcome.Focus();
        Outcome.BringIntoView();
    }

    private void Stop(object? sender, RoutedEventArgs args)
    {
        observation?.Cancel();
        observation = null;
        draft = null;
        SetTrial(false, false);
        ObserveConsent.IsExpanded = false;
        Refresh();
        StartGuided.Focus();
    }

    private async void SaveTrial(object? sender, RoutedEventArgs args)
    {
        if (draft is { } sample && Outcome.SelectedIndex >= 0)
            await CommitAsync(() => Workflow.RecordAsync(sample with { Declaration = (TrialDeclaration)Outcome.SelectedIndex })).ConfigureAwait(true);
    }

    private async void SaveNoteClick(object? sender, RoutedEventArgs args)
    {
        if (Recollection.SelectedIndex >= 0)
            await CommitAsync(() => Workflow.NoteAsync(Answers[Recollection.SelectedIndex])).ConfigureAwait(true);
    }

    private async void MarkChange(object? sender, RoutedEventArgs args)
    {
        if (ChangeKind.SelectedIndex < 0) return;
        await CommitAsync(() => Workflow.MarkAsync(Kinds[ChangeKind.SelectedIndex], Several.IsChecked == true)).ConfigureAwait(true);
        Several.IsChecked = false;
    }

    private void CheckRecords(object? sender, RoutedEventArgs args)
    {
        if (model.IsImported || Workflow.Current is null || reading is not null || !active) return;
        if (windows.Length == 0) return;
        var p = (FollowUpPresentation)DataContext!;
        TrialWindow.ItemsSource = windows.Select(w => p.Interval(w)).ToArray();
        TrialWindow.SelectedIndex = 0;
        ConsentPanel.IsVisible = true;
        Investigate.IsVisible = ReadFeedback.IsVisible = ReadDetails.IsVisible = false;
        TrialWindow.Focus();
        Dispatcher.UIThread.Post(() => ConsentPanel.BringIntoView(), DispatcherPriority.Loaded);
    }

    private void CancelReading(object? sender, RoutedEventArgs args)
    {
        if (reading is not null) { reading.Cancel(); return; }
        ConsentPanel.IsVisible = false;
        Investigate.IsVisible = true;
        Investigate.Focus();
    }

    private void AllowReading(object? sender, RoutedEventArgs args)
    {
        if (model.IsImported || reading is not null || saving || !active || !ConsentPanel.IsVisible ||
            Workflow.Current is not { } item || TrialWindow.SelectedIndex < 0 || TrialWindow.SelectedIndex >= windows.Length) return;
        Reading = ReadAsync(item, windows[TrialWindow.SelectedIndex]);
    }

    private async Task ReadAsync(FollowUpCase item, TrialSession session)
    {
        using var cancel = new CancellationTokenSource();
        reading = cancel;
        TrialWindow.IsEnabled = AllowRead.IsEnabled = ActionsCard.IsEnabled = Controls.IsEnabled = LogCard.IsEnabled = false;
        JumpToTrial.IsVisible = false;
        ReadFeedback.Text = T("ReadingSources");
        ReadFeedback.IsVisible = true;
        CancelRead.Focus();
        var message = T("CheckFailed");
        try
        {
            IReadOnlyList<SourceCoverage> coverage = [];
            if (await model.ReadTrialAsync(item, session, cancel.Token, sources => coverage = sources).ConfigureAwait(true))
            {
                var p = (FollowUpPresentation)DataContext!;
                var primary = coverage.Where(c => c.SourceType == item.TechnicalSource &&
                    (c.Channel == null ? null : TrialSignal.Key(c.Channel.ToUpperInvariant())) == item.ChannelKey).ToArray();
                var complete = primary.Any(c => CoveragePolicy.IsComplete(primary, c.SourceType, c.Channel, session.StartUtc, session.EndUtc));
                message = T(complete ? "CheckDone" : "CheckPartial");
                partiallyRead = complete ? null : session.StartUtc;
                var period = p.Duration(session.EndUtc - session.StartUtc);
                var segments = primary.Where(c => c.State == CoverageState.Complete &&
                    c.ExaminedFromUtc < session.EndUtc && c.ExaminedToUtc > session.StartUtc).Select(c =>
                    p.Duration((c.ExaminedToUtc < session.EndUtc ? c.ExaminedToUtc.Value : session.EndUtc) -
                        (c.ExaminedFromUtc > session.StartUtc ? c.ExaminedFromUtc.Value : session.StartUtc))).ToArray();
                var length = complete ? period : segments.Length == 1 && primary.Length == 1 ? segments[0] : "—";
                ReadDetails.Text = F("CheckTimes", period, length) + " · " + T(session.Mode == TrialMode.Guided ? "CheckUsage" : "CheckProcess");
                ReadDetails.IsVisible = true;
            }
        }
        catch (OperationCanceledException) { message = T("AnalysisCancelled"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            NotSupportedException or ArgumentException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
        { message = T("CheckFailed"); }
        finally
        {
            reading = null;
            if (active)
            {
                ConsentPanel.IsVisible = false;
                TrialWindow.IsEnabled = AllowRead.IsEnabled = ActionsCard.IsEnabled = Controls.IsEnabled = LogCard.IsEnabled = true;
                Refresh();
                ReadFeedback.Text = message;
                ReadFeedback.IsVisible = true;
                Investigate.Focus();
                CaseScroll.Offset = default;
            }
        }
    }

    private async void Remove(object? sender, RoutedEventArgs args)
    {
        await CommitAsync(Workflow.RemoveAsync).ConfigureAwait(true);
        if (active && Workflow.Current is null && !Workflow.Error) ReturnRequested?.Invoke();
    }

    private void Back(object? sender, RoutedEventArgs args) => ReturnRequested?.Invoke();
    private void Previous(object? sender, RoutedEventArgs args) { if (page > 0) { page--; Refresh(); } }
    private void Next(object? sender, RoutedEventArgs args) { if (Older.IsEnabled) { page++; Refresh(); } }
}
