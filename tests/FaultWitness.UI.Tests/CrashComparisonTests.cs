using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;
using FaultWitness.Rules;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

public sealed class CrashComparisonTests
{
    [Fact]
    public void RepeatedCrashKeepsTheSameChronologyFromEitherOccurrence()
    {
        var result = UnifiedEvidenceTests.Create();
        var rows = result.Incidents.Where(i => i.Category == IncidentCategory.ApplicationCrash).ToArray();
        var first = Assert.IsType<CrashComparison>(Compare(rows[0], result));
        var second = Assert.IsType<CrashComparison>(Compare(rows[1], result));
        Assert.Equal(first.Earlier, second.Earlier);
        Assert.Equal(first.Later, second.Later);
        Assert.True(first.SamePattern);
        Assert.Equal(4, first.Rows.Count);
        Assert.All(first.Rows, row => Assert.False(row.Changed || row.Unknown));
        Assert.Equal("0xC0000005", first.Rows[3].Earlier);
        Assert.Null(Compare(result.Incidents.Single(i => i.Category == IncidentCategory.Power), result));
    }

    internal static (ScanResult Matching, ScanResult Separate, ScanResult Mixed) CallbackScans()
    {
        var start = new DateTimeOffset(2026, 10, 5, 9, 0, 0, TimeSpan.Zero);
        const string app = "Setup%20Canvas.exe";
        NormalizedEvent Crash(int index, string code) => new(Guid.NewGuid(), SourceType.EventLog,
            "Windows", start.AddHours(index), "Application", "Application Error", 1000, 0, IncidentSeverity.Medium,
            app, 500 + index, app, null, new Dictionary<string, string>
            {
                ["AppVersion"] = "2.1", ["ModuleVersion"] = "2.1", ["ExceptionCode"] = code,
                ["ReportId"] = Guid.NewGuid().ToString()
            }, "synthetic:callback-" + index);
        ScanResult Analyze(params NormalizedEvent[] crashes) =>
            new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new EventBatch(crashes, []), start, start.AddHours(4));
        var first = Crash(1, "c000041d");
        var different = Crash(2, "c0000005");
        var last = Crash(3, "0xC000041D");
        return (Analyze(first, last), Analyze(different, last), Analyze(first, different, last));
    }

    [Fact]
    public void ScanRecurrenceAndSelectedPairAgreeInDetailAndScopedExports()
    {
        var (matching, separate, mixed) = CallbackScans();
        var group = Assert.Single(mixed.Patterns);
        Assert.Equal(2, group.IncidentIds.Count);
        var current = Latest(mixed);
        var scoped = mixed with { Incidents = [current], Patterns = [] };
        var text = new LocalizationService();
        using var vm = new MainViewModel(new TestServices());
        vm.SetResult(mixed);
        var row = Assert.Single(vm.AllRows, r => r.Incident.Id == current.Id);
        var detail = new IncidentDetailPresentation();
        foreach (var culture in text.SupportedCultures)
        {
            text.SetCulture(culture.Name);
            foreach (var (scan, key, forbidden) in new[]
            {
                (matching, "CompareMatch", "CompareSeparate"),
                (separate, "CompareSeparate", "rule.application.repeated_signature.observed")
            })
            {
                var latest = Latest(scan);
                var comparison = CrashComparison.Create(latest, scan, IncidentDiagnosticSummary.Build(latest, [], text), text);
                Assert.Equal(text.Get(key), comparison!.Conclusion);
                foreach (var detailed in new[] { false, true })
                {
                    var markdown = ReportExporter.ToMarkdown(scan, new(Detailed: detailed), text);
                    Assert.Contains(text.Get(key), markdown, StringComparison.Ordinal);
                    Assert.DoesNotContain(text.Get(forbidden), markdown, StringComparison.Ordinal);
                }
            }

            detail.Refresh(row, mixed, text, "synthetic");
            Assert.Equal(text.Get("CompareSeparate"), detail.Decision);
            Assert.Equal(detail.Decision, detail.Comparison!.Conclusion);
            Assert.Equal(text.Get("DxCallbackCheck"), detail.BestNextStep);
            var scope = text.Format("DxPatternSize", 2);
            Assert.Equal(scope, detail.Comparison.Explanation);
            Assert.Contains(scope, detail.CheckResult, StringComparison.Ordinal);
            Assert.Contains(scope, detail.Guide!.Scope, StringComparison.Ordinal);
            Assert.Contains(text.Get("DiagnosticExceptionCallback"), detail.Guide.Conclusion, StringComparison.Ordinal);
            Assert.Equal(detail.BestNextStep, detail.Guide.Advice);
            foreach (var detailed in new[] { false, true })
            {
                var markdown = ReportExporter.ToMarkdown(scoped, new(Detailed: detailed), text, false, detail.Analysis);
                Assert.Contains(scope, markdown, StringComparison.Ordinal);
                Assert.Contains(detail.Decision, markdown, StringComparison.Ordinal);
                Assert.DoesNotContain("0xC0000005", markdown, StringComparison.Ordinal);
            }
            detail.ChoosePeer(detail.Choices.Single(choice => group.IncidentIds.Contains(choice.Episode.Id)));
            Assert.Equal(text.Get("CompareMatch"), detail.Decision);
            Assert.True(detail.Comparison.SamePattern);
            Assert.Equal(detail.Decision, detail.Comparison.Conclusion);
            Assert.DoesNotContain(scope, detail.CheckResult, StringComparison.Ordinal);
            var changed = ReportExporter.ToMarkdown(scoped, new(), text, false, detail.Analysis);
            Assert.Contains(detail.Decision, changed, StringComparison.Ordinal);
            Assert.DoesNotContain(scope, changed, StringComparison.Ordinal);
            Assert.DoesNotContain(text.Get("CompareSeparate"), changed, StringComparison.Ordinal);
            detail.Refresh(row, mixed, text, "synthetic", imported: true);
            Assert.Equal(text.Get("DxCallbackOrigin"), detail.Guide!.Advice);
        }
    }

    [Fact]
    public void AnAbsentPatternDoesNotTurnMatchingSignaturesIntoDifferentOnes()
    {
        var report = UnifiedEvidenceTests.Create() with { Patterns = [] };
        var pair = Assert.IsType<CrashComparison>(Compare(Latest(report), report));
        var text = new LocalizationService();
        Assert.False(pair.SamePattern);
        Assert.Equal(text.Get("CompareMatch"), pair.Conclusion);
        Assert.Equal(text.Get("TrackPair"), pair.Explanation);
    }

    [Fact]
    public void ChangedVersionKeepsSeparateSignaturesAndNeverClaimsRecurrence()
    {
        var result = Upgrade();
        var pair = Assert.IsType<CrashComparison>(Compare(Latest(result), result));
        Assert.False(pair.SamePattern);
        Assert.Empty(result.Patterns);
        var version = Assert.Single(pair.Rows, r => r.Changed);
        Assert.Equal("1.0.0.0", version.Earlier);
        Assert.Equal("1.1.0.0", version.Later);
        Assert.Contains(version.Later, pair.Conclusion, StringComparison.Ordinal);
        Assert.Equal(new LocalizationService().Get("CompareCheckVersion"), pair.FollowUp);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("C:\\Users\\Sensitive\\download.exe")]
    [InlineData("")]
    [InlineData("1.1.0.0")]
    public void ConflictsInvalidValuesAndMissingValuesCannotMatch(string version)
    {
        var result = UnifiedEvidenceTests.Create();
        var latest = Latest(result);
        var records = latest.SourceEvents.Select((record, i) => version == "1.1.0.0" && i > 0 ? record :
            record with { Fields = new Dictionary<string, string>(record.Fields) { ["AppVersion"] = version } }).ToArray();
        var edited = latest with { SourceEvents = records, AnchorEvent = records.Single(r => r.Id == latest.AnchorEvent.Id) };
        var pair = Assert.IsType<CrashComparison>(Compare(edited, result));
        Assert.True(pair.Rows[0].Unknown);
        Assert.DoesNotContain("Sensitive", pair.Rows[0].Later, StringComparison.Ordinal);
        Assert.False(pair.Rows[0].Changed);
    }

    [Fact]
    public void RejectsUnrelatedNamesSharedReportIdsAndAmbiguousGroups()
    {
        var result = UnifiedEvidenceTests.Create();
        var latest = Latest(result);
        var previous = result.Incidents.Single(i => i.Category == latest.Category && i.Id != latest.Id);
        var anchor = latest.AnchorEvent;
        Assert.Null(Compare(latest with { AnchorEvent = anchor with { Process = "Other.exe" } }, result));
        Assert.Null(Compare(latest with { AnchorEvent = anchor with { Fields = previous.AnchorEvent.Fields } }, result));
        Assert.Null(Compare(latest, result with { Patterns = [.. result.Patterns, .. result.Patterns] }));
        Assert.Null(Compare(latest, result with { Incidents = [latest] }));
    }

    [Fact]
    public void DetailKeepsTheListPriorityAcrossAllThreeLevels()
    {
        var text = new LocalizationService();
        var model = new IncidentDetailPresentation();
        using var vm = new MainViewModel(new TestServices());
        var levels = new HashSet<AttentionLevel>();
        foreach (var result in new[] { UnifiedEvidenceTests.Create(), Upgrade() })
        {
            vm.SetResult(result);
            foreach (var row in vm.AllRows)
            {
                model.Refresh(row, result, text, "test");
                Assert.Equal(row.PriorityText, model.PriorityLabel);
                Assert.Equal(row.Priority == AttentionLevel.Attention, model.NeedsAttention);
                Assert.Equal(row.Priority == AttentionLevel.Knowing, model.WorthKnowing);
                levels.Add(row.Priority);
            }
        }
        Assert.Equal(3, levels.Count);
    }

    [AvaloniaTheory]
    [InlineData("it", AppTheme.Light, 1280)]
    [InlineData("it", AppTheme.Dark, 1280)]
    [InlineData("it", AppTheme.Dark, 560)]
    [InlineData("en", AppTheme.Light, 560)]
    [InlineData("fr", AppTheme.Dark, 560)]
    [InlineData("es", AppTheme.Light, 560)]
    [InlineData("de", AppTheme.Dark, 560)]
    [InlineData("pt", AppTheme.Light, 560)]
    [InlineData("pl", AppTheme.Dark, 560)]
    [InlineData("ru", AppTheme.Light, 560)]
    public void OpenInlineWithoutNetworkOrCollection(string language, AppTheme theme, int width)
    {
        var services = new TestServices { Settings = new(language, theme, ReduceMotion: true) };
        using var vm = new MainViewModel(services);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, width, width == 560 ? 600 : 800);
            var result = theme == AppTheme.Light ? Upgrade() : UnifiedEvidenceTests.Create();
            if (theme == AppTheme.Light)
                result = result with { Incidents = result.Incidents.Where(i => i.Category == IncidentCategory.ApplicationCrash).ToArray() };
            vm.SetResult(result, imported: true);
            Render(window);
            var row = vm.AllRows.Single(i => i.Incident.Id == Latest(result).Id);
            if (theme == AppTheme.Light)
            {
                var home = new HomePresentation(vm);
                home.Refresh();
                Assert.True(home.PriorityIsContext);
                Assert.False(home.PriorityIsAttention || home.PriorityIsSignificant);
                Assert.Same(row, home.FirstToReview);
                Assert.Contains("1.1.0.0", home.NextCheck, StringComparison.Ordinal);
                Assert.Equal(0, vm.AttentionCount + vm.KnowingCount);
                var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ReviewPriority");
                Assert.True(button.IsEffectivelyVisible);
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(AppPage.Detail, vm.Page);
                Render(window);
                var technical = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DetailMode");
                Assert.True(technical.IsEffectivelyVisible);
                technical.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                vm.Navigate(AppPage.Incidents);
                vm.Select(row);
            }
            Render(window);
            var label = window.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "IncidentPriority");
            Assert.Equal(row.PriorityText, label.Text);
            var link = window.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "CompareCrashes");
            Assert.True(link.IsEffectivelyVisible);
            Assert.False(link.IsExpanded);
            Assert.InRange(link.TranslatePoint(default, window)!.Value.Y, 0, window.Height - link.Bounds.Height);
            link.IsExpanded = true;
            Render(window);
            var texts = link.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible).ToArray();
            Assert.Contains(texts, b => b.Text == vm.Text.Get("CompareCrashes"));
            Assert.Contains(texts, b => b.Text == "CanvasRuntime.dll");
            Assert.Contains(texts, b => b.Text == "0xC0000005");
            Assert.All(texts, b =>
            {
                var point = b.TranslatePoint(default, window)!.Value;
                Assert.InRange(point.X + b.Bounds.Width, 0, width + 1);
            });
            if (language == "it" && Environment.GetEnvironmentVariable("FW_RENDER") is { Length: > 0 } output)
            {
                using var frame = window.CaptureRenderedFrame()!;
                frame.Save(Path.Combine(output, $"comparison-{(width == 560 ? "compact" : theme == AppTheme.Light ? "versions" : "unified")}.png"), new PngBitmapEncoderOptions());
            }
            link.IsExpanded = false;
            Render(window);
            Assert.False(link.IsExpanded);
            Assert.Equal(0, services.AnalysisCalls);
        }
        finally { window.Close(); }
    }

    private static void Render(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
    }

    private static Incident Latest(ScanResult result) => result.Incidents
        .Where(i => i.Category == IncidentCategory.ApplicationCrash).MaxBy(i => i.StartTimeUtc)!;

    private static CrashComparison? Compare(Incident incident, ScanResult result)
    {
        var text = new LocalizationService();
        return CrashComparison.Create(incident, result, IncidentDiagnosticSummary.Build(incident, result.Coverage, text), text);
    }

    [Fact]
    public async Task HistoryAndReportUseSameDecisionInAllLanguages()
    {
        var dir = Directory.CreateTempSubdirectory("fw-compact-");
        try
        {
            var service = new DesktopServices(dir.FullName);
            var result = Upgrade();
            var latest = Latest(result);
            var metadata = new ScanHistoryMetadata("import", null, null, null, null, null, null, null);
            await service.SaveAsync(result, 30, metadata, CancellationToken.None);
            var row = Assert.Single(Assert.Single(await service.LoadHistoryAsync(CancellationToken.None)).Incidents,
                i => i.OccurredUtc == latest.StartTimeUtc);
            using var json = System.Text.Json.JsonDocument.Parse(row.SummaryJson);
            var saved = json.RootElement.GetProperty("Assessment");
            Assert.Equal(2, saved.EnumerateObject().Count());
            Assert.DoesNotContain("RenderBench", saved.GetRawText(), StringComparison.OrdinalIgnoreCase);
            var text = new LocalizationService();
            foreach (var culture in text.SupportedCultures)
            {
                text.SetCulture(culture.Name);
                var outcome = IncidentDifferential.Evaluate(latest, result, text);
                var history = HistoryIncidentPresentation.From(row, text);
                Assert.Equal(text.Get("DxEarlierBuild"), outcome.Conclusion);
                Assert.Equal(outcome.Conclusion, history.Assessment);
                Assert.Contains(history.Assessment, ReportExporter.ToMarkdown(result, new(), text, true), StringComparison.Ordinal);
            }
            Assert.False(HistoryIncidentPresentation.From(row with { SummaryJson = "{}" }, text).HasAssessment);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task RedactedReportsNeverMixLocalCasesOrTwoUnidentifiedHosts()
    {
        using var vm = new MainViewModel(new TestServices { Result = Upgrade() });
        vm.AddImports(["host-a.json", "host-b.zip"]);
        await vm.AnalyzeImportsAsync();
        Assert.Equal("TrackSeparate", vm.StatusKey);
        Assert.False(vm.HasAnalysis);
        vm.RemoveImport(1);
        await vm.AnalyzeImportsAsync();
        Assert.True(vm.IsImported);
        await vm.FollowUp.BeginAsync(Latest(vm.Result), vm.IsImported, vm.Result);
        Assert.Null(vm.FollowUp.Current);
    }

    [AvaloniaFact]
    public void GuidedResultKeepsItsScopeWhenSwitchingPeers()
    {
        var result = Upgrade();
        var latest = Latest(result);
        var anchor = latest.AnchorEvent;
        var third = anchor with
        {
            Id = Guid.NewGuid(), TimestampUtc = anchor.TimestampUtc.AddHours(-2),
            Fields = new Dictionary<string, string>(anchor.Fields)
            {
                ["ReportId"] = Guid.NewGuid().ToString(), ["OriginalRecordId"] = "24931"
            }
        };
        var events = result.Incidents.SelectMany(i => i.SourceEvents).DistinctBy(e => e.Id).Append(third);
        result = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new EventBatch(events, result.Coverage),
            result.StartedUtc, result.FinishedUtc);
        using var vm = new MainViewModel(new TestServices { Settings = new("it", AppTheme.Dark, ReduceMotion: true) });
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.SetResult(result, imported: true);
            vm.OpenAnalyze(AnalysisMode.Around);
            vm.SearchCurrentReport(new(IncidentSymptom.AppClosed, anchor.Process, anchor.TimestampUtc, 30));
            vm.SetDashboardMode(DashboardMode.Advanced); vm.Select(Assert.Single(vm.GuidedSearch!.Find(vm.AllRows)).Row);
            Render(window);
            var view = window.FindControl<ContentControl>("PageHost")!.Content as Control;
            var model = Assert.IsType<IncidentDetailPresentation>(view!.DataContext);
            Assert.False(model.CanFollow);
            Assert.Equal(2, model.Choices.Count);
            Assert.Equal(vm.Text.Get("DxEarlierBuild"), model.Decision);
            var focused = new ScanResult([model.Incident], result.Coverage, result.StartedUtc, result.FinishedUtc);
            var summary = ReportExporter.ToMarkdown(focused, new(), vm.Text, true, model.Analysis);
            Assert.Contains(model.Decision, summary, StringComparison.Ordinal);
            Assert.Contains(vm.Text.Get("TrackScopeNote"), summary, StringComparison.Ordinal);
            Assert.DoesNotContain(vm.Text.Get("rule.application.crash.interpretation"), summary, StringComparison.Ordinal);
            Assert.DoesNotContain(vm.Text.Get("DxNoPeer"), summary, StringComparison.Ordinal);
            Assert.DoesNotContain(model.Comparison!.Earlier, summary, StringComparison.Ordinal);
            Assert.Equal(vm.Text.Format("TrackOutside", 1), model.Scope);
            T Get<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            Get<Expander>("CompareCrashes").IsExpanded = true;
            Render(window);
            var choice = Get<ComboBox>("PeerSelector");
            Assert.Same(model.CurrentPeer, choice.SelectedItem);
            Assert.Equal(vm.Text.Get("DxOriginAsk"), model.BestNextStep);
            Capture("peer-build");
            choice.SelectedItem = model.Choices.Single(c => c.Episode.AnchorEvent.Id == third.Id);
            Render(window);
            Assert.Equal(third.Id, model.CurrentPeer!.Episode.AnchorEvent.Id);
            Assert.Equal(model.CurrentPeer.Episode.Id, model.Comparison.OtherId);
            Assert.NotEqual(vm.Text.Get("DxEarlierBuild"), model.Decision);
            Assert.Equal(vm.Text.Format("TrackOutside", 1), model.Scope);
            Assert.Equal(vm.Text.Get("DxOriginPair"), model.BestNextStep);
            var revised = ReportExporter.ToMarkdown(focused, new(), vm.Text, true, model.Analysis);
            Assert.Contains(model.Decision, revised, StringComparison.Ordinal);
            Assert.Contains(model.BestNextStep, revised, StringComparison.Ordinal);
            Assert.DoesNotContain(vm.Text.Get("DxEarlierBuild"), revised, StringComparison.Ordinal);
            Capture("peer-repeated");
            var timeline = Get<Expander>("EpisodeStory");
            timeline.IsExpanded = true;
            Render(window);
            timeline.BringIntoView();
            Render(window);
            Assert.NotNull(timeline.Content);
            Capture("episode-story");
            vm.BackFromDetail();
            Assert.Equal(AppPage.Analyze, vm.Page);
            Assert.Single(vm.GuidedSearch.Find(vm.AllRows));

            void Capture(string name)
            {
                if (Environment.GetEnvironmentVariable("FW_RENDER") is not { Length: > 0 } output) return;
                Directory.CreateDirectory(output);
                using var frame = window.CaptureRenderedFrame()!;
                frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
            }
        }
        finally { window.Close(); }
    }

    private static ScanResult Upgrade()
    {
        var result = UnifiedEvidenceTests.Create();
        var latest = Latest(result);
        var records = result.Incidents.SelectMany(i => i.SourceEvents).DistinctBy(e => e.Id)
            .Select(e => latest.SourceEvents.Any(other => e.Id == other.Id)
                ? e with { Fields = new Dictionary<string, string>(e.Fields) { ["AppVersion"] = "1.1.0.0" } } : e);
        return new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new EventBatch(records, result.Coverage),
            result.StartedUtc, result.FinishedUtc);
    }
}
