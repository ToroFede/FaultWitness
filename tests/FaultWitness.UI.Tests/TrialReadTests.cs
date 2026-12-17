using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;
using FaultWitness.Rules;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

public sealed class TrialReadTests
{
    [AvaloniaTheory]
    [InlineData("success")]
    [InlineData("partial")]
    [InlineData("cancel")]
    [InlineData("leave")]
    [InlineData("error")]
    public async Task ConsentAppliesOnlyToTheChosenWindow(string outcome)
    {
        var dir = Directory.CreateTempSubdirectory("fw-read-");
        try
        {
            var store = new FollowUpStore(dir.FullName);
            var fixture = Scenario();
            if (outcome == "partial") fixture = fixture with { Sessions = [fixture.Sessions[1]] };
            await store.SaveAsync(fixture, 30, CancellationToken.None);
            var service = new DelayedReader(dir.FullName);
            using var vm = new MainViewModel(service);
            await vm.FollowUp.Ready;
            var original = Assert.IsType<FollowUpCase>(vm.FollowUp.Current);
            var selected = original.Sessions[0];
            var dashboard = vm.Result;
            var window = new MainWindow(vm);
            try
            {
                VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
                vm.Navigate(AppPage.FollowUp);
                Render();
                var view = Assert.Single(window.GetVisualDescendants().OfType<FollowUpView>());
                Click("Investigate");
                Click("CancelRead");
                Assert.Equal(0, service.Calls);
                Click("Investigate");
                var choice = view.FindControl<ComboBox>("TrialWindow")!;
                Assert.Equal(0, choice.SelectedIndex);
                choice.SelectedIndex = outcome == "partial" ? 0 : 1;
                Assert.Equal(0, service.Calls);
                Click("AllowRead");
                Assert.False(choice.IsEffectivelyEnabled);
                Assert.False(view.FindControl<Button>("AllowRead")!.IsEffectivelyEnabled);
                Assert.False(view.Reading.IsCompleted);
                Assert.Equal(1, service.Calls);
                Assert.Equal((selected.StartUtc, selected.EndUtc), service.Request);

                if (outcome == "cancel") Click("CancelRead");
                if (outcome == "leave")
                {
                    vm.Navigate(AppPage.Home);
                    Render();
                }
                Assert.Equal(outcome is "cancel" or "leave", service.Token.IsCancellationRequested);
                // Simulate a collector that finishes even after cancellation.
                if (outcome == "error") service.Response.SetException(new UnauthorizedAccessException("private detail"));
                else if (outcome == "partial")
                    service.Response.SetResult(new ScanResult([], [new(original.TechnicalSource, CoverageState.Complete,
                        selected.StartUtc, selected.StartUtc.AddMinutes(20), "coverage.event_log_complete", "Application")],
                        selected.StartUtc, selected.EndUtc));
                else service.Response.SetResult(Result(original, selected));
                await view.Reading;
                Render();

                Assert.Same(dashboard, vm.Result);
                if (outcome == "leave") Assert.Equal(AppPage.Home, vm.Page);
                else
                {
                    var feedback = outcome switch { "cancel" => "AnalysisCancelled", "error" => "CheckFailed", "partial" => "CheckPartial", _ => "CheckDone" };
                    Assert.Equal(vm.Text.Get(feedback), view.FindControl<TextBlock>("ReadFeedback")!.Text);
                    Assert.True(view.FindControl<Button>("Investigate")!.IsEffectivelyEnabled);
                    Assert.False(view.FindControl<Control>("ConsentPanel")!.IsVisible);
                }
                if (outcome == "partial")
                {
                    var details = view.FindControl<TextBlock>("ReadDetails")!.Text;
                    Assert.Contains("00:30:00", details);
                    Assert.Contains("00:20:00", details);
                    Assert.Contains(vm.Text.Get("CheckUsage"), details);
                    Assert.Equal(0, FollowUpEvaluator.Evaluate(vm.FollowUp.Current!).AfterCount);
                    Assert.Equal(vm.Text.Get("CheckPartial"), view.FindControl<TextBlock>("CaseReason")!.Text);
                }
                var saved = Assert.IsType<FollowUpCase>(await store.LoadAsync(30, CancellationToken.None));
                if (outcome == "success")
                {
                    Assert.True(saved.Sessions[0].HasTechnicalCoverage);
                    Assert.False(saved.Sessions[1].HasTechnicalCoverage);
                    Assert.Single(saved.Occurrences, o => o.AtUtc == selected.EndUtc);
                    var current = Assert.IsType<FollowUpCase>(vm.FollowUp.Current);
                    Assert.True(await vm.ReadTrialAsync(current, current.Sessions[0], CancellationToken.None));
                    Assert.Equal(2, service.Calls);
                    Assert.Same(current, vm.FollowUp.Current);
                    Assert.Equal(saved.Occurrences, current.Occurrences);
                }
                else
                {
                    Assert.Same(original, vm.FollowUp.Current);
                    Assert.All(saved.Sessions, s => Assert.False(s.HasTechnicalCoverage));
                    Assert.Equal(original.Occurrences, saved.Occurrences);
                }

                void Click(string name)
                {
                    var button = view.FindControl<Button>(name)!;
                    Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render();
                }
                void Render()
                {
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task RejectsForeignSessionImportedDataAndOutOfWindowResults()
    {
        var dir = Directory.CreateTempSubdirectory("fw-scope-");
        try
        {
            await new FollowUpStore(dir.FullName).SaveAsync(Scenario(), 30, CancellationToken.None);
            var service = new TestServices { DataDirectory = dir.FullName };
            using var vm = new MainViewModel(service);
            await vm.FollowUp.Ready;
            vm.Navigate(AppPage.FollowUp);
            var item = Assert.IsType<FollowUpCase>(vm.FollowUp.Current);
            var session = item.Sessions[0];
            var scan = Result(item, session);
            Assert.False(await vm.ReadTrialAsync(item, session with { }, CancellationToken.None));
            vm.SetResult(scan, imported: true);
            Assert.False(await vm.ReadTrialAsync(item, session, CancellationToken.None));
            Assert.Equal(0, service.AnalysisCalls);
            vm.SetResult(scan);
            vm.Navigate(AppPage.FollowUp);
            var incident = Assert.Single(scan.Incidents);
            await Reject(scan with { StartedUtc = session.StartUtc.AddTicks(-1) });
            await Reject(scan with { FinishedUtc = session.EndUtc.AddTicks(1) });
            await Reject(scan with { Incidents = [incident with { StartTimeUtc = session.StartUtc }] });
            await Reject(scan with { Incidents = [incident with { StartTimeUtc = session.EndUtc.AddTicks(1) }] });
            await Reject(scan with { Coverage = [.. scan.Coverage, new(SourceType.Imported, CoverageState.Partial, null, null, "synthetic")] });
            var report = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(
                new EventBatch([incident.AnchorEvent with { TimestampUtc = session.StartUtc.AddMinutes(1) }],
                    [new(SourceType.Imported, CoverageState.Partial, null, null, "synthetic")]),
                session.StartUtc, session.EndUtc);
            Assert.True(Assert.Single(report.Incidents).FromImportedReport);
            await Reject(scan with { Incidents = report.Incidents });
            Assert.Equal(6, service.AnalysisCalls);
            Assert.Equal(0, service.Saved);

            async Task Reject(ScanResult invalid)
            {
                service.Result = invalid;
                Assert.False(await vm.ReadTrialAsync(item, session, CancellationToken.None));
                Assert.Same(item, vm.FollowUp.Current);
            }
        }
        finally { dir.Delete(true); }
    }

    private static Incident Crash(DateTimeOffset at)
    {
        var crash = UnifiedEvidenceTests.Create().Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash);
        var anchor = crash.AnchorEvent with
        {
            Id = Guid.NewGuid(), TimestampUtc = at,
            Fields = new Dictionary<string, string>(crash.AnchorEvent.Fields) { ["ReportId"] = Guid.NewGuid().ToString() }
        };
        return crash with { StartTimeUtc = at, EndTimeUtc = at, AnchorEvent = anchor, SourceEvents = [anchor] };
    }

    private static FollowUpCase Scenario()
    {
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        return FollowUpCase.Start(Crash(start), false, start.AddMinutes(10))!
            .AddSession(TrialSession.Guided(start.AddHours(1), start.AddHours(1.5), TrialScenario.Usual, TrialDeclaration.Closed))
            .AddSession(TrialSession.Guided(start.AddHours(2), start.AddHours(2.5), TrialScenario.Usual, TrialDeclaration.Completed));
    }

    private static ScanResult Result(FollowUpCase item, TrialSession session) =>
        new([Crash(session.EndUtc)], [new(item.TechnicalSource, CoverageState.Complete, session.StartUtc, session.EndUtc,
            "coverage.event_log_complete", "Application")], session.StartUtc, session.EndUtc);

    private sealed class DelayedReader(string directory) : IAppServices
    {
        public string DataDirectory => directory;
        public TaskCompletionSource<ScanResult> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }
        public CancellationToken Token { get; private set; }
        public (DateTimeOffset, DateTimeOffset) Request { get; private set; }
        public Task<ScanResult> ReadTrialAsync(DateTimeOffset start, DateTimeOffset endUtc, CancellationToken token)
        {
            Calls++;
            Token = token;
            Request = (start, endUtc);
            return Response.Task;
        }
        public UserSettings LoadSettings() => new("en", ReduceMotion: true);
        public void SaveSettings(UserSettings settings) { }
        public Task<ScanResult> AnalyzeAsync(DateTimeOffset from, DateTimeOffset endUtc, IProgress<string> progress, CancellationToken token) => throw new NotSupportedException();
        public Task<ImportResult> ImportAsync(string path, CancellationToken token) => throw new NotSupportedException();
        public Task<ScanResult> AnalyzeImportedAsync(EventBatch batch, CancellationToken token) => throw new NotSupportedException();
        public Task<IReadOnlyList<DiagnosticReadinessItem>> ReadinessAsync(CancellationToken token) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, string>> InventoryAsync(CancellationToken token) => throw new NotSupportedException();
        public Task SaveAsync(ScanResult result, int retentionDays, ScanHistoryMetadata metadata, CancellationToken token) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredScan>> LoadHistoryAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<StoredScan>>([]);
        public Task ClearAsync(CancellationToken token) => throw new NotSupportedException();
    }
}
