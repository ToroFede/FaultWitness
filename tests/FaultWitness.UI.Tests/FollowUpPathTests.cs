using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using FaultWitness.Export;
using FaultWitness.Platform;
using System.IO.Compression;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.Core;
using FaultWitness.Rules;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

public sealed class FollowUpPathTests
{
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(30)]
    public async Task GuidedTrialRequiresConfirmationAndCanBeForgotten(int days)
    {
        var dir = Directory.CreateTempSubdirectory("fw-trial-");
        try
        {
            var service = new TestServices { DataDirectory = dir.FullName, Settings = new("it", AppTheme.Dark, ReduceMotion: true, RetentionDays: days) };
            using var vm = new MainViewModel(service);
            var window = new MainWindow(vm);
            try
            {
                VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
                var result = UnifiedEvidenceTests.Create();
                if (days == 0) vm.SetDashboardMode(DashboardMode.Advanced);
                vm.SetResult(result);
                vm.Select(vm.AllRows.First(row => row.Incident.Category == IncidentCategory.ApplicationCrash));
                Render(window);
                Click(window, days == 0 ? "FollowIssue" : "GuideCommand");
                Assert.Equal(AppPage.FollowUp, vm.Page);
                Assert.Null(vm.FollowUp.Current);
                Render(window, days > 0 ? "offer" : null);
                await Commit("BeginCase");
                Click(window, "StartGuided");
                Render(window, days > 0 ? "active" : null);
                Assert.Equal("Prova in corso", Find<TextBlock>(window, "CaseStatus").Text);
                Assert.DoesNotContain("Manca una nuova prova", Find<TextBlock>(window, "CaseReason").Text);
                Click(window, "StopTrial");
                Assert.Empty(vm.FollowUp.Current!.Sessions);
                Click(window, "StartGuided");
                Click(window, "EndGuided");
                Find<ComboBox>(window, "Outcome").SelectedIndex = (int)TrialDeclaration.Completed;
                await Commit("CommitTrial");
                Assert.Equal(TrialDeclaration.Completed, Assert.Single(vm.FollowUp.Current.Sessions).Declaration);
                Assert.Contains(vm.Text.Get("TrackCompleted"), Find<TextBlock>(window, "ReportLine").Text);
                Assert.Contains("primary-action", Find<Button>(window, "Investigate").Classes);
                Render(window, days > 0 ? "reported" : null);
                Find<Expander>(window, "ChangeDetails").IsExpanded = true;
                await Commit("SaveChange");
                Assert.Single(vm.FollowUp.Current.Changes);
                Assert.False(Find<TextBlock>(window, "ReportLine").IsEffectivelyVisible);
                Assert.Equal(days > 0, File.Exists(Path.Combine(dir.FullName, "follow-up.json")));
                Click(window, "CaseBack");
                Assert.Equal(AppPage.Detail, vm.Page);
                vm.Navigate(AppPage.History);
                Click(window, "ResumeFollowUp");
                Assert.Equal(AppPage.FollowUp, vm.Page);
                Find<Expander>(window, "Removal").IsExpanded = true;
                await Commit("Forget");
                Assert.Null(vm.FollowUp.Current);
                Assert.False(File.Exists(Path.Combine(dir.FullName, "follow-up.json")));
                Assert.Equal(AppPage.History, vm.Page);

                async Task Commit(string button)
                {
                    Click(window, button);
                    await vm.FollowUp.Ready;
                    Render(window);
                    Assert.False(vm.FollowUp.Error);
                }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(0, "none", FollowUpStatus.Insufficient, 1280, "it")]
    [InlineData(1, "short", FollowUpStatus.Insufficient, 1280, "it")]
    [InlineData(2, "covered", FollowUpStatus.NotObserved, 1280, "it")]
    [InlineData(3, "recurs", FollowUpStatus.Recurs, 1280, "it")]
    [InlineData(1, "compact", FollowUpStatus.Insufficient, 560, "de")]
    [InlineData(2, "light", FollowUpStatus.NotObserved, 1280, "it")]
    [InlineData(1, "compact-en", FollowUpStatus.Insufficient, 560, "en")]
    [InlineData(1, "compact-es", FollowUpStatus.Insufficient, 560, "es")]
    [InlineData(1, "compact-fr", FollowUpStatus.Insufficient, 560, "fr")]
    [InlineData(1, "compact-pl", FollowUpStatus.Insufficient, 560, "pl")]
    [InlineData(1, "compact-pt", FollowUpStatus.Insufficient, 560, "pt")]
    [InlineData(1, "compact-ru", FollowUpStatus.Insufficient, 560, "ru")]
    public async Task ReloadAndReviewEvidence(int step, string tag, FollowUpStatus expected, int width, string language)
    {
        var dir = Directory.CreateTempSubdirectory("fw-synthetic-");
        try
        {
            var scenario = Scenario(step);
            await new FollowUpStore(dir.FullName).SaveAsync(scenario, 30, CancellationToken.None);
            var service = new TestServices { DataDirectory = dir.FullName, Settings = new(language, tag == "light" ? AppTheme.Light : AppTheme.Dark,
                RetentionDays: 30, ReduceMotion: true) };
            using var vm = new MainViewModel(service);
            await vm.FollowUp.Ready;
            var assessment = FollowUpEvaluator.Evaluate(Assert.IsType<FollowUpCase>(vm.FollowUp.Current));
            Assert.Equal(expected, assessment.Status);
            Assert.Equal(3, assessment.BeforeMatches);
            Assert.Equal(8, assessment.BeforeCount);
            if (step == 3) Assert.Equal((1, 2), (assessment.AfterMatches, assessment.AfterCount));
            var window = new MainWindow(vm);
            try
            {
                VisualRenderGeometry.ShowAtRequestedGeometry(window, width, width == 560 ? 600 : 800);
                vm.Navigate(AppPage.History);
                Click(window, "ResumeFollowUp");
                Assert.Equal(AppPage.FollowUp, vm.Page);
                Render(window, tag);
                var action = Find<Button>(window, width == 560 ? "JumpToTrial" : "StartGuided");
                Assert.InRange(action.TranslatePoint(default, window)!.Value.Y, 0, window.Height - action.Bounds.Height);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t =>
                    t.Text == vm.Text.Format("TrialTarget", "00:30:00"));
                if (width == 560)
                {
                    Click(window, "JumpToTrial");
                    Assert.True(Find<ComboBox>(window, "Scenario").IsFocused);
                }
                if (step > 0 && language == "it")
                    Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Esclusa · Troppo breve", StringComparison.Ordinal) == true);
                if (step == 2)
                {
                    Assert.Equal(vm.Text.Get("CheckOnlyOne"), Find<TextBlock>(window, "CaseReason").Text);
                    Assert.Equal((0, 1), (assessment.AfterMatches, assessment.AfterCount));
                }
                if (step == 3)
                {
                    Assert.Contains("caution", Find<TextBlock>(window, "AfterCount").Classes);
                    Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("#1000", StringComparison.Ordinal) == true);
                }
                Click(window, "Older");
                Assert.True(Find<Button>(window, "Newer").IsEnabled);
                Click(window, "Newer");
                if (Environment.GetEnvironmentVariable("FW_RENDER") is { Length: > 0 } output)
                {
                    var path = Directory.CreateDirectory(Path.Combine(output, "trials", tag));
                    File.Copy(Path.Combine(dir.FullName, "follow-up.json"), Path.Combine(path.FullName, "follow-up.json"), true);
                }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task PrivateTrialNeverEntersCopyOrReportAndScopedImportLosesPeer()
    {
        var dir = Directory.CreateTempSubdirectory("fw-transfer-");
        var token = TestContext.Current.CancellationToken;
        try
        {
            var state = Scenario(3) with { AppName = "SecretProbe418.exe" };
            var key = TrialSignal.Key("private-probe-418");
            state = state with { Sessions = [state.Sessions[0] with { AppVersion = "97.36.541.88",
                Signals = [new(TrialSignalKind.Module, key, TrialSignalSource.SessionInventory, true)] }] };
            await new FollowUpStore(dir.FullName).SaveAsync(state, 30, token);
            using var vm = new MainViewModel(new TestServices { DataDirectory = dir.FullName,
                Settings = new("it", AppTheme.Light, ReduceMotion: true) });
            await vm.FollowUp.Ready;
            Assert.Equal(key, vm.FollowUp.Current!.Sessions[0].Signals[0].IdentityKey);
            var scan = UnifiedEvidenceTests.Create();
            var incident = scan.Incidents.Where(i => i.Category == IncidentCategory.ApplicationCrash).MaxBy(i => i.StartTimeUtc)!;
            var dx = IncidentDifferential.Evaluate(incident, scan, vm.Text);
            Assert.NotNull(dx.ComparisonPeer);
            var scoped = new ScanResult([incident], scan.Coverage, scan.StartedUtc, scan.FinishedUtc);
            void Check(string payload, bool detailed = false)
            {
                Assert.DoesNotContain(key, payload, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("97.36.541.88", payload, StringComparison.Ordinal);
                Assert.DoesNotContain(state.AppName, payload, StringComparison.Ordinal);
                Assert.DoesNotContain("TrialDeclaration", payload, StringComparison.Ordinal);
                if (detailed) Assert.Contains("RenderBench.exe", payload, StringComparison.Ordinal);
                else
                {
                    Assert.DoesNotContain("RenderBench.exe", payload, StringComparison.Ordinal);
                    Assert.Contains("0xC0000005", payload, StringComparison.Ordinal);
                }
            }
            Check(ReportExporter.ToHtml(scoped, new()));
            var details = new ExportPrivacyOptions(Detailed: true);
            var bundle = ReportExporter.PrepareBundle(scoped, details, vm.Text, false, dx);
            Assert.Contains(vm.Text.Get("TrackScopeNote"), bundle.Summary);
            Assert.True(bundle.Summary.IndexOf("RenderBench.exe", StringComparison.Ordinal) <
                bundle.Summary.IndexOf(ReleaseIdentity.Display, StringComparison.Ordinal));
            var zip = Path.Combine(dir.FullName, "support.zip");
            await ReportExporter.WriteBundleAsync(zip, bundle, token);
            using (var file = ZipFile.OpenRead(zip))
            {
                Assert.Equal(2, file.Entries.Count);
                foreach (var e in file.Entries)
                {
                    using var reader = new StreamReader(e.Open());
                    var payload = await reader.ReadToEndAsync(token);
                    Check(payload, detailed: true);
                    Assert.Equal(e.Name == "events.json" ? bundle.Events : bundle.Summary, payload);
                }
            }
            var json = Path.Combine(dir.FullName, "support.json");
            await File.WriteAllTextAsync(json, ReportExporter.ToJson(scoped, details), token);
            foreach (var path in new[] { json, zip })
            {
                var report = await ReportReader.ImportAsync(path, token);
                Assert.Empty(report.Errors);
                var imported = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(report.Batch, scan.StartedUtc, scan.FinishedUtc);
                var only = Assert.Single(imported.Incidents);
                Assert.Empty(IncidentDifferential.Evaluate(only, imported, vm.Text).Peers);
                Assert.Null(FollowUpCase.Start(only, false, DateTimeOffset.UtcNow));
            }
            var window = new MainWindow(vm);
            try
            {
                VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
                vm.SetResult(scoped, imported: true);
                vm.Navigate(AppPage.Export);
                Render(window, "support");
                foreach (var format in Enum.GetValues<ExportFormat>())
                {
                    Find<ComboBox>(window, "ExportFormat").SelectedIndex = (int)format;
                    await window.ExportReady;
                    Check(window.ExportPreview);
                    await window.CopySupportAsync();
                    Assert.Equal(window.ExportPreview, await window.Clipboard!.TryGetTextAsync());
                    if (format == ExportFormat.Bundle)
                    {
                        Find<Expander>(window, "StructuredEvents").IsExpanded = true;
                        Render(window);
                        Check(Find<TextBox>(window, "BundleRecords").Text!);
                    }
                }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

#if WINDOWS
    [AvaloniaTheory]
    [InlineData("lead", TrialSignalStatus.Comparable, 3, 0, 5, "TrialLead")]
    [InlineData("shared", TrialSignalStatus.Shared, 3, 5, 5, "SignalShared")]
    [InlineData("missing", TrialSignalStatus.Unknown, 3, 0, 0, "TrialMissing")]
    [InlineData("late", TrialSignalStatus.Comparable, 0, 0, 5, "TrialLateCount")]
    public async Task DisplayFromEventXmlToDecision(string tag, TrialSignalStatus expected, int failures,
        int regular, int measured, string message)
    {
        var day = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-2), TimeSpan.Zero);
        var end = day.AddHours(10);
        var events = new List<NormalizedEvent>();
        var xml = new List<string>();
        var coverage = new List<SourceCoverage> { new(SourceType.EventLog, CoverageState.Complete, day, end, "coverage.event_log_complete", "Application") };
        void Add(DateTimeOffset t, bool crash)
        {
            var id = events.Count + 1;
            var channel = crash ? "Application" : "System";
            var provider = crash ? "Application Error" : "Display";
            var fields = crash ? """
                <Data Name="AppName">RenderBench.exe</Data><Data Name="ModuleName">CanvasRuntime.dll</Data>
                <Data Name="ModuleVersion">2.3.4.5</Data><Data Name="AppVersion">1.1.0.0</Data>
                <Data Name="ExceptionCode">c0000005</Data>
                """ : "";
            var record = $"""
                <Event><System><Provider Name="{provider}"/><Channel>{channel}</Channel><EventID>{(crash ? 1000 : 4101)}</EventID>
                <TimeCreated SystemTime="{t:O}"/><EventRecordID>{id}</EventRecordID><Level>2</Level></System>
                <EventData>{fields}</EventData></Event>
                """;
            xml.Add(record);
            events.Add(Platform.Windows.WindowsDiagnosticsProvider.NormalizeXml(record, SourceType.EventLog, $"synthetic:{id}"));
        }
        Add(day.AddMinutes(25), true);
        for (var i = 1; i <= 8; i++)
        {
            var start = day.AddHours(i);
            if (i <= 3) Add(start.AddMinutes(25), true);
            if (i <= 3 || tag == "shared") Add(start.AddMinutes(tag == "late" ? 26 : 20), false);
            if (i <= 3 || tag != "missing")
                coverage.Add(new(SourceType.EventLog, CoverageState.Complete, start, start.AddMinutes(30), "coverage.event_log_complete", "System"));
        }
        var scan = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new EventBatch(events, coverage), day, end);
        var origin = Assert.Single(scan.Incidents, i => i.Category == IncidentCategory.ApplicationCrash && i.StartTimeUtc == day.AddMinutes(25));
        var state = FollowUpCase.Start(origin, false, day.AddMinutes(30))!;
        for (var i = 1; i <= 8; i++)
        {
            var start = day.AddHours(i);
            state = state.AddSession(TrialSession.Guided(start, start.AddMinutes(30), TrialScenario.Workload,
                i <= 3 ? TrialDeclaration.Closed : TrialDeclaration.Completed) with { AppVersion = "1.1.0.0" });
        }
        state = state.Reassess(scan);
        Assert.Same(state, state.Reassess(scan));
        var later = end.AddHours(1);
        var shorter = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(
            new EventBatch([], [new SourceCoverage(SourceType.EventLog, CoverageState.Complete, end, later,
                "coverage.event_log_complete", "Application")]), end, later);
        Assert.Same(state, state.Reassess(shorter));
        Assert.Equal(new TrialSignalComparison(expected, failures, 3, regular, measured)
                { LateFailures = tag == "late" ? 3 : 0 },
            FollowUpEvaluator.CompareSignal(state, TrialSignalKind.Graphics, TrialSignal.DisplayResetKey));
        var dir = Directory.CreateTempSubdirectory("fw-4101-");
        try
        {
            await new FollowUpStore(dir.FullName).SaveAsync(state, 30, CancellationToken.None);
            using var vm = new MainViewModel(new TestServices { DataDirectory = dir.FullName,
                Settings = new("it", AppTheme.Dark, RetentionDays: 30, ReduceMotion: true) });
            await vm.FollowUp.Ready;
            var window = new MainWindow(vm);
            try
            {
                VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
                vm.Navigate(AppPage.History);
                Click(window, "ResumeFollowUp");
                Render(window, "display-" + tag);
                var summary = Find<TextBlock>(window, "SignalEvidence");
                Assert.True(summary.IsEffectivelyVisible);
                Assert.InRange(summary.TranslatePoint(default, window)!.Value.Y, 0, window.Height - summary.Bounds.Height);
                Assert.Equal($"{failures} / 3", Find<TextBlock>(window, "SignalFailures").Text);
                Assert.Equal(measured == 0 ? "—" : $"{regular} / {measured}", Find<TextBlock>(window, "SignalRegular").Text);
                Assert.Contains(vm.Text.Format(message, 3), summary.Text);
                Assert.Equal(tag == "lead", summary.Text!.Contains(vm.Text.Get("TrialLead"), StringComparison.Ordinal));
                if (Environment.GetEnvironmentVariable("FW_RENDER") is { Length: > 0 } output)
                {
                    var path = Directory.CreateDirectory(Path.Combine(output, "trials", "display-" + tag));
                    File.Copy(Path.Combine(dir.FullName, "follow-up.json"), Path.Combine(path.FullName, "follow-up.json"), true);
                    await File.WriteAllTextAsync(Path.Combine(path.FullName, "source.json"),
                        System.Text.Json.JsonSerializer.Serialize(new { xml, coverage, summary.Text }), TestContext.Current.CancellationToken);
                }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }
#endif

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExplicitLimitsForBootRecordsAndLoadedLibraries(bool restart)
    {
        var scan = UnifiedEvidenceTests.Create();
        var incident = scan.Incidents.First(i => i.Category == (restart ? IncidentCategory.Power : IncidentCategory.ApplicationCrash));
        if (!restart)
        {
            var a = incident.AnchorEvent;
            a = a with { Module = a.Process, Fields = new Dictionary<string, string>(a.Fields)
                { ["ExceptionCode"] = "80000003", ["ModuleVersion"] = "1.0.0.0" } };
            var dump = new DumpMetadata(a.TimestampUtc, 0, null, null, null, DumpArchitecture.X64,
                new(0x80000003, 0x4010, 2), [new(a.Process!, 0x4000, 256, new Version("1.0.0.0"), 56),
                    new("Addon.dll", 0x8000, 256, null, 0)], true, false, false);
            var inspection = new DumpInspection(Guid.NewGuid(), DumpFormat.Application, DumpReadStatus.Read, DumpAssociation.Confirmed, dump);
            incident = incident with { AnchorEvent = a, SourceEvents = [a], DumpInspections = [inspection],
                Evidence = [], Relations = [], Findings = [], Signature = "breakpoint" };
            scan = scan with { Incidents = [incident], Patterns = [] };
        }
        var decision = IncidentDifferential.Evaluate(incident, scan, new());
        Assert.Equal(restart ? "DxBootGap" : "DxBreakpointApp", decision.ConclusionKey);
        if (restart)
        {
            Assert.Contains("−00:00:20", decision.CheckResult);
            Assert.Contains("0x0000007E", decision.CheckResult);
        }
        using var vm = new MainViewModel(new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true) });
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.SetDashboardMode(DashboardMode.Advanced);
            vm.SetResult(scan);
            vm.Select(vm.AllRows.Single(r => r.Incident.Id == incident.Id));
            Render(window);
            Assert.Equal(vm.Text.Get(decision.ConclusionKey), Find<TextBlock>(window, "DifferentialConclusion").Text);
            if (restart) Find<Expander>(window, "WhyStep").IsExpanded = true;
            Render(window, restart ? "restart" : "breakpoint");
            if (restart)
            {
                Click(window, "OpenTimeline");
                Assert.True(Find<Expander>(window, "EpisodeStory").IsExpanded);
                Render(window, "restart-story");
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task HomeOffersLocalTrialWithoutDetailAndResumesIt()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true) });
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.SetResult(UnifiedEvidenceTests.Create());
            vm.Navigate(AppPage.Home);
            Assert.Null(vm.Selected);
            Click(window, "CheckChange");
            Assert.Null(vm.FollowUp.Current);
            Click(window, "BeginCase");
            await vm.FollowUp.Ready;
            var active = Assert.IsType<FollowUpCase>(vm.FollowUp.Current);
            Assert.Empty(active.Sessions);
            Click(window, "CaseBack");
            Assert.Equal(AppPage.Home, vm.Page);
            Click(window, "ResumeTrial");
            Assert.Equal(AppPage.FollowUp, vm.Page);
            Assert.Equal(active.AppName, Find<TextBlock>(window, "CaseName").Text);
            Assert.Equal(vm.Text.Get("CheckReady"), Find<TextBlock>(window, "CaseStatus").Text);
            Assert.Equal(FollowUpStatus.Insufficient, FollowUpEvaluator.Evaluate(active).Status);
            Assert.False(Find<Button>(window, "Investigate").IsEffectivelyVisible);
            Assert.True(Find<Button>(window, "StartGuided").IsEffectivelyVisible);
            Assert.Equal(AppPage.FollowUp, vm.Page);
            Click(window, "CaseBack");
            Assert.False(vm.IsBusy);
            Assert.Same(active, vm.FollowUp.Current);
            var copy = UnifiedEvidenceTests.Create();
            var isolated = copy.Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash);
            vm.SetResult(copy with { Incidents = [isolated] }, imported: true);
            vm.Navigate(AppPage.Home);
            Render(window);
            Assert.Same(active, vm.FollowUp.Current);
            Click(window, "FindTool");
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b =>
                b.IsEffectivelyVisible && b.Name is "ToolGuideVerify" or "ToolGuideResume");
            Click(window, "ExitTools");
            Assert.False(Find<Button>(window, "ResumeTrial").IsEffectivelyVisible);
            Assert.False(Find<Button>(window, "CheckChange").IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void ARegularTrialAwaitingLogsHasOnePendingLabelAndIsNotExcluded()
    {
        var item = Scenario(0);
        var regular = item.Sessions[0];
        var trial = regular with { HasTechnicalCoverage = false };
        var language = new Localization.LocalizationService();
        App.Presentation.TrialRow Row(TrialSession session) => Assert.Single(new App.Presentation.FollowUpPresentation(language,
            item with { Sessions = [session], Changes = [] }, 0).Entries);
        foreach (var culture in language.SupportedCultures)
        {
            language.SetCulture(culture.Name);
            var pending = Row(trial);
            Assert.StartsWith(language.Get("TrialPendingLogs"), pending.Title, StringComparison.Ordinal);
            if (culture.Name == "it") Assert.StartsWith("In attesa del controllo dei registri", pending.Title, StringComparison.Ordinal);
            Assert.DoesNotContain(language.Get("TrialOut"), pending.Title, StringComparison.Ordinal);
            Assert.DoesNotContain(language.Get("CoverageNotChecked"), pending.Source, StringComparison.Ordinal);
            Assert.DoesNotContain(language.Get("TrialPendingLogs"), pending.Source, StringComparison.Ordinal);
            Assert.Contains(language.Get("TrackCompleted"), pending.Receipt, StringComparison.Ordinal);
            Assert.StartsWith(language.Get("TrialIn"), Row(regular).Title, StringComparison.Ordinal);
            Assert.StartsWith(language.Get("TrialOut"), Row(trial with { LaunchUnverified = true }).Title, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ShortDisplayControlsAreExplainedAndCannotCreateALead()
    {
        var item = Scenario(0);
        var signal = new TrialSignal(TrialSignalKind.Graphics, TrialSignal.DisplayResetKey, TrialSignalSource.EventWindow, true);
        var quiet = item.Sessions[0] with { Signals = [signal with { Present = false }] };
        var brief = quiet with { EndUtc = quiet.StartUtc.AddMinutes(24) };
        var failure = item.Sessions[1] with { Signals = [signal with { FirstSeenUtc = item.Sessions[1].StartUtc.AddMinutes(24) }] };
        var full = item.Sessions[2] with { Signals = quiet.Signals };
        var language = new Localization.LocalizationService();
        App.Presentation.FollowUpPresentation Show(params TrialSession[] sessions) =>
            new(language, item with { Sessions = sessions, Changes = [] }, 0);
        var shortOnly = Show(brief, failure);
        Assert.Equal("—", shortOnly.Regular);
        Assert.Contains(language.Format("TrialShortControls", 1), shortOnly.SignalSummary, StringComparison.Ordinal);
        Assert.DoesNotContain(language.Get("TrialMissing"), shortOnly.SignalSummary, StringComparison.Ordinal);
        Assert.DoesNotContain(language.Get("TrialLead"), shortOnly.SignalSummary, StringComparison.Ordinal);
        var mixed = Show(brief, failure, full);
        Assert.Equal("0 / 1", mixed.Regular);
        Assert.Contains(language.Get("TrialLead"), mixed.SignalSummary, StringComparison.Ordinal);
        var seen = brief with { Signals = [signal with { FirstSeenUtc = brief.EndUtc }] };
        Assert.DoesNotContain(language.Get("TrialLead"), Show(seen, failure, full).SignalSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void UnverifiedLaunchesDoNotStrengthenSignalEvidence()
    {
        var item = Scenario(0);
        var sessions = item.Sessions.Take(2).Select(s => s with
        {
            Signals = [new TrialSignal(TrialSignalKind.Graphics, TrialSignal.DisplayResetKey,
                TrialSignalSource.EventWindow, s.Declaration == TrialDeclaration.Closed)
                { FirstSeenUtc = s.Declaration == TrialDeclaration.Closed ? s.StartUtc.AddMinutes(1) : null }]
        }).ToArray();
        item = item with { Sessions = sessions, Changes = [],
            Occurrences = item.Occurrences.Where(o => o.AtUtc <= sessions[1].EndUtc).ToArray() };
        var language = new Localization.LocalizationService();
        var summary = new App.Presentation.FollowUpPresentation(language, item, 0).SignalSummary;
        Assert.Contains(language.Get("TrialLead"), summary);
        Assert.Contains(language.Get("TrialSample"), summary);
        var attempts = Enumerable.Range(1, 18).Select(i => sessions[0] with
        {
            StartUtc = sessions[1].EndUtc.AddHours(i), EndUtc = sessions[1].EndUtc.AddHours(i).AddMinutes(30),
            Mode = TrialMode.Process, LaunchUnverified = true, Declaration = TrialDeclaration.Unknown,
            HasTechnicalCoverage = false, Signals = []
        });
        item = item with { Sessions = [.. sessions, .. attempts] };
        Assert.Equal(summary, new App.Presentation.FollowUpPresentation(language, item, 0).SignalSummary);
    }

    [AvaloniaTheory]
    [InlineData(true, "it", 1280)]
    [InlineData(false, "it", 1280)]
    [InlineData(true, "de", 560)]
    [InlineData(true, "en", 560)]
    [InlineData(true, "fr", 560)]
    [InlineData(true, "es", 560)]
    [InlineData(true, "pt", 560)]
    [InlineData(true, "pl", 560)]
    [InlineData(true, "ru", 560)]
    public async Task SingleLocalCrashIsActionableWithoutPromotingIt(bool changed, string language, int width)
    {
        var service = new TestServices { Settings = new(language, width == 560 ? AppTheme.Dark : AppTheme.Light,
            RetentionDays: 0, ReduceMotion: true) };
        using var vm = new MainViewModel(service);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, width, width == 560 ? 600 : 800);
            var end = DateTimeOffset.UtcNow.AddMinutes(-2);
            var start = end.AddDays(-1);
            var record = UnifiedEvidenceTests.Create().Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash)
                .SourceEvents.First(e => e.EventId == 1000) with { TimestampUtc = end.AddHours(-2) };
            static SourceCoverage Coverage(DateTimeOffset from, DateTimeOffset to) =>
                new(SourceType.EventLog, CoverageState.Complete, from, to, "coverage.event_log_complete", "Application");
            var rules = new IncidentAnalyzer(RuleCatalog.CreateDefault());
            var analysis = rules.Analyze(new EventBatch([record], [Coverage(start, end)]), start, end);
            vm.SetResult(analysis);
            vm.Navigate(AppPage.Home);
            Assert.Equal(AttentionLevel.Background, Assert.Single(vm.AllRows).Priority);
            void Capture(string name) => Render(window, language == "it" ? name : name + "-" + language);
            if (changed) Capture("solo");
            if (changed && language == "en")
            {
                Click(window, "FindTool");
                Click(window, "ToolGuideVerify");
            }
            else Click(window, "CheckChange");
            Assert.Equal(AppPage.FollowUp, vm.Page);
            Assert.Null(vm.FollowUp.Current);
            if (changed) Capture("choice");
            Click(window, changed ? "WatchCase" : "BeginCase");
            await vm.FollowUp.Ready;
            var initial = Assert.IsType<FollowUpCase>(vm.FollowUp.Current);
            Assert.False(Find<Button>(window, "BeginCase").IsEffectivelyVisible);
            Assert.False(Find<Button>(window, "WatchCase").IsEffectivelyVisible);
            Assert.Empty(initial.Changes);
            Assert.Empty(initial.Sessions);
            Assert.Single(initial.Occurrences);
            var view = Assert.IsType<FaultWitness.App.Views.Pages.FollowUpView>(Find<ContentControl>(window, "PageHost").Content);
            Capture(changed ? "watch" : "plan");
            Assert.Equal(vm.Text.Get(changed ? "CheckFromNow" : "CheckFirst"), Find<TextBlock>(window, "CaseReason").Text);
            if (width == 560) Click(window, "JumpToTrial");
            Click(window, "StartGuided");
            Assert.Equal(vm.Text.Get("CheckInProgress"), Find<TextBlock>(window, "CaseReason").Text);
            Click(window, "EndGuided");
            Assert.Equal(vm.Text.Get("CheckFinished"), Find<TextBlock>(window, "CaseStatus").Text);
            Assert.Equal(vm.Text.Get("CheckSaveNext"), Find<TextBlock>(window, "CaseReason").Text);
            Assert.False(Find<TextBlock>(window, "CoverageGap").IsEffectivelyVisible);
            Assert.Empty(vm.FollowUp.Current!.Sessions);
            if (changed) Capture("finished");
            Find<ComboBox>(window, "Outcome").SelectedIndex = (int)(changed ? TrialDeclaration.Completed : TrialDeclaration.Closed);
            Click(window, "CommitTrial");
            await vm.FollowUp.Ready;
            var trial = Assert.Single(vm.FollowUp.Current!.Sessions);
            service.Result = rules.Analyze(new EventBatch(changed ? [] : [record with
            {
                Id = Guid.NewGuid(), TimestampUtc = trial.EndUtc,
                Fields = new Dictionary<string, string>(record.Fields) { ["ReportId"] = Guid.NewGuid().ToString() }
            }], [Coverage(trial.StartUtc, trial.EndUtc)]), trial.StartUtc, trial.EndUtc);
            Click(window, "Investigate");
            Assert.Equal(0, service.AnalysisCalls);
            if (changed) Capture("permission");
            Click(window, "AllowRead");
            await view.Reading;
            Assert.Equal(AppPage.FollowUp, vm.Page);
            Assert.Same(analysis, vm.Result);
            Assert.Equal(1, service.AnalysisCalls);
            var item = vm.FollowUp.Current!;
            Assert.True(Assert.Single(item.Sessions).HasTechnicalCoverage);
            var assessment = FollowUpEvaluator.Evaluate(item);
            Assert.Equal(changed ? FollowUpReason.NoBaseline : FollowUpReason.MatchingError, assessment.Reason);
            Assert.Equal(0, assessment.BeforeCount);
            Assert.Equal(1, assessment.AfterCount);
            Assert.Equal(changed ? 0 : 1, assessment.AfterMatches);
            Capture(changed ? "without-reference" : "reference-found");
            if (!changed)
            {
                Find<Expander>(window, "ChangeDetails").IsExpanded = true;
                Click(window, "SaveChange");
                await vm.FollowUp.Ready;
                var after = FollowUpEvaluator.Evaluate(vm.FollowUp.Current!);
                Assert.Equal((1, 1, 0), (after.BeforeMatches, after.BeforeCount, after.AfterCount));
                Assert.Equal(trial.StartUtc, after.ReferenceTrial!.StartUtc);
                Assert.Equal(FollowUpReason.NoSession, after.Reason);
            }
        }
        finally { window.Close(); }
    }

    private static FollowUpCase Scenario(int step)
    {
        var start = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-3), TimeSpan.Zero).AddHours(7);
        var crash = UnifiedEvidenceTests.Create().Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash).AnchorEvent;
        var failures = new List<int> { 0, 2, 4, 7 };
        if (step == 3) failures.Add(13);
        var records = failures.Select(index => crash with
        {
            Id = Guid.NewGuid(), TimestampUtc = start.AddHours(index).AddMinutes(25),
            Fields = new Dictionary<string, string>(crash.Fields) { ["ReportId"] = Guid.NewGuid().ToString() }
        }).ToArray();
        var end = start.AddHours(15);
        var coverage = new SourceCoverage(SourceType.EventLog, CoverageState.Complete, start, end, "coverage.event_log_complete", "Application");
        var scan = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new EventBatch(records, [coverage]), start, end);
        var item = FollowUpCase.Start(scan.Incidents.MinBy(i => i.StartTimeUtc)!, false, start.AddMinutes(40))!;
        for (var index = 1; index <= 8; index++) Add(index, 30);
        item = item.AddChange(start.AddHours(10), false, TrialChangeKind.Settings);
        if (step > 0) Add(11, 5);
        if (step > 1) Add(12, 30);
        if (step > 2) Add(13, 30);
        return item.Reassess(scan);

        void Add(int index, int minutes)
        {
            var at = start.AddHours(index);
            item = item.AddSession(TrialSession.Guided(at, at.AddMinutes(minutes), TrialScenario.Workload,
                failures.Contains(index) ? TrialDeclaration.Closed : TrialDeclaration.Completed));
        }
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Window window, string name)
    {
        Render(window);
        var button = Find<Button>(window, name);
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(window);
    }

    private static void Render(Window window, string? tag = null)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        if (tag is null || Environment.GetEnvironmentVariable("FW_RENDER") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        using var frame = window.CaptureRenderedFrame()!;
        frame.Save(Path.Combine(output, $"trial-{tag}.png"), new PngBitmapEncoderOptions());
    }
}
