using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;
using FaultWitness.Export;

namespace FaultWitness.UI.Tests;

public sealed partial class PreviewVisualTests
{
    private static readonly string[] Languages = ["en", "it", "de", "fr", "es", "pt", "ru", "pl"];
    private static readonly AppPage[] ReviewPages = [AppPage.Health, AppPage.Incidents, AppPage.History, AppPage.System,
        AppPage.Readiness, AppPage.Storage, AppPage.Maintenance, AppPage.Settings, AppPage.Export, AppPage.Capture];
    private static readonly int[] Widths = [560, 900, 1280, 1440];

    [Fact]
    public void ChoosingTheNextScanNeverDropsEarlierOccurrencesOrMovesTheSelection()
    {
        var services = new TestServices { Settings = new("it") };
        using var vm = new MainViewModel(services);
        var original = UnifiedEvidenceTests.Create();
        vm.SetResult(original);
        var home = new HomePresentation(vm);
        vm.SelectDashboardBucket(0);
        vm.SetDashboardRange(1);
        home.Refresh();
        Assert.Equal(0, vm.SelectedDashboardBucketIndex);
        Assert.Equal(3, home.DashboardIncidentCount);
        Assert.Equal(8, home.AssociatedRecordCount);
        Assert.Equal(1, home.TrendBuckets[0].Count);
        Assert.Equal(3, home.TrendBuckets.Sum(item => item.Count));
        var lastBucket = home.TrendBuckets[^1];
        Assert.Equal(original.FinishedUtc, lastBucket.EndUtc);
        var localEnd = TimeZoneInfo.ConvertTime(original.FinishedUtc, TimeZoneInfo.Local);
        var suffix = localEnd.ToString("t", vm.Text.Culture) + " UTC" +
            localEnd.ToString("zzz", System.Globalization.CultureInfo.InvariantCulture);
        Assert.EndsWith(suffix, lastBucket.Interval, StringComparison.Ordinal);
        Assert.Equal(0, services.AnalysisCalls);
    }

    [AvaloniaFact]
    public async Task BundlePreviewsBothEntriesWithoutDisclosingTheLocalMachineOnReview()
    {
        var services = new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true) };
        using var vm = new MainViewModel(services);
        var window = new MainWindow(vm);
        var directory = Directory.CreateTempSubdirectory("fw-bundle-");
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.SetResult(UnifiedEvidenceTests.Create(), imported: true);
            vm.Navigate(AppPage.Export);
            Settle(window);
            var view = Assert.IsType<ExportSupportView>(Find<ContentControl>(window, "PageHost").Content);
            Find<ComboBox>(view, "ExportFormat").SelectedIndex = (int)ExportFormat.Bundle;
            var expander = Find<Expander>(view, "StructuredEvents");
            Assert.True(expander.IsVisible);
            expander.IsExpanded = true;
            Settle(window);
            var path = Path.Combine(directory.FullName, "review.zip");
            var data = ReportExporter.PrepareBundle(vm.Result, new(), vm.Text, imported: true);
            await ReportExporter.WriteBundleAsync(path, data, TestContext.Current.CancellationToken);
            using var zip = System.IO.Compression.ZipFile.OpenRead(path);
            Assert.Equal(2, zip.Entries.Count);
            using var markdown = new StreamReader(zip.GetEntry("support-summary.md")!.Open());
            Assert.Equal(window.ExportPreview, await markdown.ReadToEndAsync(TestContext.Current.CancellationToken));
            Assert.DoesNotContain(System.Runtime.InteropServices.RuntimeInformation.OSDescription, window.ExportPreview, StringComparison.Ordinal);
            using var events = new StreamReader(zip.GetEntry("events.json")!.Open());
            Assert.Equal(Find<TextBox>(view, "BundleRecords").Text, await events.ReadToEndAsync(TestContext.Current.CancellationToken));
            Capture(window, "bundle");
        }
        finally { window.Close(); directory.Delete(true); }
    }

    [AvaloniaFact]
    public void MinimumWindowRevealsFirstResultAndReturnsFocusAfterKeyboardNavigation()
    {
        var data = UnifiedEvidenceTests.Create();
        using var vm = new MainViewModel(new TestServices { Result = data, Settings = new("it", AppTheme.Dark, ReduceMotion: true) });
        vm.AroundTime = data.Incidents.Max(i => i.StartTimeUtc);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 560, 600);
            vm.OpenAnalyze(AnalysisMode.Around);
            Settle(window);
            var view = Assert.IsType<AnalyzeView>(Find<ContentControl>(window, "PageHost").Content);
            var run = Find<Button>(view, "RunAroundAnalysis");
            run.BringIntoView();
            Settle(window);
            Click(run);
            Settle(window);
            Capture(window, "minimum-result");
            AssertVisibleMatch();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Settle(window);
            Assert.Equal(AppPage.Detail, vm.Page);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(window);
            AssertVisibleMatch();

            void AssertVisibleMatch()
            {
                Assert.Equal(AppPage.Analyze, vm.Page);
                var target = Assert.Single(view.GetVisualDescendants().OfType<Button>(), b => b.DataContext is GuidedResultPresentation);
                Assert.True(target.IsFocused);
                var scroller = view.GetVisualDescendants().OfType<ScrollViewer>().First();
                var top = target.TranslatePoint(default, scroller)!.Value.Y;
                Assert.InRange(top, -1, scroller.Bounds.Height - target.Bounds.Height + 1);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task IsolatedReportSearchUsesLocalTimeAndRetainsOnlyOneImportedHistoryEntry()
    {
        var folder = Directory.CreateTempSubdirectory("fw-review-");
        try
        {
            var day = DateTimeInput.Combine(DateTimeOffset.Now.AddDays(-1), new TimeSpan(21, 14, 0)).ToUniversalTime();
            var data = UnifiedEvidenceTests.Create();
            var reference = data.Incidents.Where(i => i.Category == IncidentCategory.ApplicationCrash).Max(i => i.StartTimeUtc);
            var events = data.Incidents.Where(i => i.Category == IncidentCategory.ApplicationCrash)
                .SelectMany(i => i.SourceEvents).Select(e => e with { TimestampUtc = day + (e.TimestampUtc - reference) }).ToArray();
            var input = Path.Combine(folder.FullName, "RenderBench-2114.json");
            File.WriteAllText(input, JsonSerializer.Serialize(events));
            if (Environment.GetEnvironmentVariable("FW_RENDER") is { Length: > 0 } output)
                File.Copy(input, Path.Combine(output, Path.GetFileName(input)), true);
            var services = new DesktopServices(Path.Combine(folder.FullName, "profile"));
            services.SaveSettings(new("it", AppTheme.Light, ReduceMotion: true));
            using var vm = new MainViewModel(new ReportsOnly(services));
            var window = new MainWindow(vm);
            try
            {
                VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
                var menu = window.DesktopMenu();
                Assert.Equal(2, menu.Items.Count);
                await ReportReview.OpenAsync(window, input);
                Settle(window);
                Assert.True(vm.IsImported);
                Assert.Equal(2, vm.AllRows.Count);
                var overview = Assert.IsType<HomeView>(Find<ContentControl>(window, "PageHost").Content);
                Assert.False(Find<Button>(overview, "RunDashboardAnalysis").IsEffectivelyVisible);
                Assert.Contains(overview.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == vm.Text.Get("ReportTitle"));
                Assert.Single(vm.Result.Patterns);
                Capture(window, "review-home");
                window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
                window.KeyRelease(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
                Settle(window);
                var page = Assert.IsType<AnalyzeView>(Find<ContentControl>(window, "PageHost").Content);
                Find<ComboBox>(page, "GuidedSymptom").SelectedIndex = (int)IncidentSymptom.AppClosed;
                Click(Find<Button>(page, "YesterdayEvening"));
                Click(Find<Button>(page, "RunAroundAnalysis"));
                Settle(window);
                Assert.True(vm.IsImported);
                Assert.Equal(day, Assert.Single(vm.GuidedSearch!.Find(vm.AllRows)).Timestamp);
                Capture(window, "review-result");
                Click(page.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is GuidedResultPresentation));
                Settle(window);
                Assert.True(vm.IsImported);
                Assert.False(vm.CanInspectDumps);
                Assert.Equal(AppPage.Detail, vm.Page);
                Capture(window, "review-detail");
                Click(Find<Button>(window, "DetailMode"));
                Settle(window);
                foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
                {
                    vm.ChangeSettings(vm.Settings with { Theme = theme });
                    Settle(window);
                    var comparison = Find<Expander>(window, "CompareCrashes");
                    Assert.True(comparison.IsEffectivelyVisible);
                    comparison.IsExpanded = true;
                    Settle(window);
                    Assert.Contains(comparison.GetVisualDescendants().OfType<TextBlock>(),
                        item => item.Text == "0xC0000005" && item.IsEffectivelyVisible);
                    Capture(window, $"comparison-{theme}");
                    comparison.IsExpanded = false;
                }
                vm.ChangeSettings(vm.Settings with { Theme = AppTheme.Light });
                Settle(window);
                Click(Find<Button>(window, "DetailCopy"));
                Settle(window);
                Assert.Equal(AppPage.Export, vm.Page);
                Assert.DoesNotContain("C:\\Users", window.ExportPreview, StringComparison.OrdinalIgnoreCase);
                Capture(window, "review-export");
                await ReportReview.OpenAsync(window, input);
                Assert.Single(await services.LoadHistoryAsync(TestContext.Current.CancellationToken));
                vm.OpenAnalyze(AnalysisMode.Files);
                Settle(window);
                var remove = window.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is ImportItemPresentation);
                Click(remove);
                Assert.Empty(vm.Imports);
                Assert.True(File.Exists(input));
                Assert.True(vm.HasAnalysis);
            }
            finally { window.Close(); }
            var reopened = new DesktopServices(services.DataDirectory);
            Assert.Single(await reopened.LoadHistoryAsync(TestContext.Current.CancellationToken));
            Assert.Equal("it", reopened.LoadSettings().Language);
            await reopened.ClearAsync(TestContext.Current.CancellationToken);
            Assert.Empty(await reopened.LoadHistoryAsync(TestContext.Current.CancellationToken));
            Assert.True(File.Exists(input));
        }
        finally { folder.Delete(true); }
    }

    private sealed class ReportsOnly(DesktopServices inner) : IAppServices
    {
        public UserSettings LoadSettings() => inner.LoadSettings();
        public void SaveSettings(UserSettings settings) => inner.SaveSettings(settings);
        public Task<ImportResult> ImportAsync(string path, CancellationToken token) => inner.ImportAsync(path, token);
        public Task<ScanResult> AnalyzeImportedAsync(EventBatch batch, CancellationToken token) => inner.AnalyzeImportedAsync(batch, token);
        public Task SaveAsync(ScanResult result, int days, FaultWitness.Storage.ScanHistoryMetadata metadata, CancellationToken token)
            => inner.SaveAsync(result, days, metadata, token);
        public Task<IReadOnlyList<FaultWitness.Storage.StoredScan>> LoadHistoryAsync(CancellationToken token) => inner.LoadHistoryAsync(token);
        public Task ClearAsync(CancellationToken token) => inner.ClearAsync(token);
        public Task<ScanResult> AnalyzeAsync(DateTimeOffset from, DateTimeOffset endUtc, IProgress<string> progress, CancellationToken token)
            => throw new InvalidOperationException();
        public Task<IReadOnlyList<DiagnosticReadinessItem>> ReadinessAsync(CancellationToken token) => throw new InvalidOperationException();
        public Task<IReadOnlyDictionary<string, string>> InventoryAsync(CancellationToken token) => throw new InvalidOperationException();
    }

    [Fact]
    public void AmbiguousClockRequiresDistinctInstantsAndMissingHourIsRejected()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
        var fall = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);
        var spring = new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.Zero);
        var time = TimeSpan.FromMinutes(150);
        Assert.Equal(TimeSpan.FromHours(1), DateTimeInput.Combine(fall, time, true, zone) - DateTimeInput.Combine(fall, time, false, zone));
        Assert.Throws<ArgumentException>(() => DateTimeInput.Combine(spring, time, false, zone));
    }

    [AvaloniaFact]
    public void YesterdaySearchAndKeyboardReturnKeepTheSelectedCrash()
    {
        var data = UnifiedEvidenceTests.Create();
        var last = data.Incidents.Last(item => item.Category == IncidentCategory.ApplicationCrash);
        var at = DateTimeInput.Combine(DateTimeOffset.Now.AddDays(-1), new TimeSpan(21, 14, 0)).ToUniversalTime();
        var anchor = last.AnchorEvent with { TimestampUtc = at };
        var crash = last with { StartTimeUtc = at, EndTimeUtc = at, AnchorEvent = anchor, SourceEvents = [anchor] };
        var sample = data with { Incidents = [crash], StartedUtc = at.AddMinutes(-44), FinishedUtc = at.AddMinutes(16), Patterns = [],
            Coverage = [new(SourceType.EventLog, CoverageState.Partial, at.AddMinutes(-44), at.AddMinutes(16), "coverage.import_sample", "Application")] };
        var services = new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true), Result = sample };
        using var model = new MainViewModel(services);
        var window = new MainWindow(model);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            Click(Find<Button>(window, "StartAroundFlow"));
            Settle(window);
            var view = Assert.IsType<AnalyzeView>(window.FindControl<ContentControl>("PageHost")!.Content);
            Find<ComboBox>(view, "GuidedSymptom").SelectedIndex = (int)IncidentSymptom.AppClosed;
            Click(Find<Button>(view, "YesterdayEvening"));
            Assert.Equal(30, model.WindowMinutes);
            Capture(window, "search");
            Click(Find<Button>(view, "RunAroundAnalysis"));
            Settle(window);
            Assert.Equal(1, services.AnalysisCalls);
            Assert.Equal(TimeSpan.FromMinutes(60), services.To - services.From);
            Assert.Equal(at, Assert.Single(model.GuidedSearch!.Find(model.AllRows)).Timestamp);
            var open = view.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, model.Text.Get("GuidedOpen")));
            Assert.True(open.Focus());
            Capture(window, "match");
            Click(open);
            Settle(window);
            Assert.Equal(AppPage.Detail, model.Page);
            Assert.Equal(crash.Id, model.Selected!.Incident.Id);
            Capture(window, "opened");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(window);
            Assert.Equal(AppPage.Analyze, model.Page);
            Assert.Equal(AnalysisMode.Around, model.AnalysisMode);
            Assert.Equal(1, services.AnalysisCalls);
            Assert.Equal((int)IncidentSymptom.AppClosed, Find<ComboBox>(view, "GuidedSymptom").SelectedIndex);
            Assert.Contains(view.GetVisualDescendants().OfType<Button>(), b =>
                b.IsFocused && Equals(b.Content, model.Text.Get("GuidedOpen")));
            Capture(window, "returned");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DiskCommandsRequireScopeSelectionConfirmationAndAllowUndo()
    {
        var folder = Directory.CreateTempSubdirectory("fw-preview-");
        var path = folder.FullName;
        var settings = new UserSettings("it", AppTheme.Dark, ReduceMotion: true);
        var services = new TestServices { Settings = settings, DataDirectory = path };
        using var model = new MainViewModel(services);
        var window = new MainWindow(model);
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(settings);
            var active = Path.Combine(path, "settings.json");
            var copy = active + ".0123456789abcdef0123456789abcdef.tmp";
            var parked = copy + ".faultwitness-parked";
            File.WriteAllBytes(active, bytes);
            File.WriteAllBytes(copy, bytes);
            File.SetLastWriteTimeUtc(copy, DateTime.UtcNow.AddDays(-9));
            File.WriteAllBytes(Path.Combine(path, "Trace.zip"), new byte[16384]);
            File.WriteAllBytes(Path.Combine(path, "Notes.txt"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(path, "Clip.mp4"), new byte[1048576]);
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            model.Navigate(AppPage.Storage);
            Settle(window);
            var storage = Assert.IsType<StorageView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var start = Find<Button>(storage, "StartButton");
            Assert.False(start.IsEnabled);
            Assert.False(start.IsVisible);
            storage.SelectFolder(path);
            Find<TextBox>(storage, "Exclusions").Text = "Clip.mp4";
            Assert.True(start.IsEnabled && start.IsVisible);
            Click(start);
            await Until(() => start.IsEnabled);
            Assert.True(Find<StackPanel>(storage, "Results").IsVisible);
            var groups = Find<ListBox>(storage, "Groups");
            Assert.True(groups.ItemCount >= 2);
            groups.SelectedIndex = 1;
            var origins = Find<ListBox>(storage, "Origins");
            Assert.True(origins.ItemCount >= 1);
            Assert.DoesNotContain(groups.Items.Cast<DiskGroup>().SelectMany(g => g.Rows), r => r.Name == "Clip.mp4");
            var diskScroll = storage.GetVisualDescendants().OfType<ScrollViewer>().First();
            Settle(window);
            diskScroll.ScrollToEnd();
            Capture(window, "storage-results");
            model.Navigate(AppPage.Maintenance);
            Settle(window);
            Assert.Null(Find<TextBlock>(storage, "PathLabel").Text);
            var view = Assert.IsType<MaintenanceView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var preview = Find<Button>(view, "PreviewButton");
            var select = Find<CheckBox>(view, "Selected");
            var review = Find<Button>(view, "ReviewButton");
            var confirm = Find<Button>(view, "ConfirmButton");
            Click(preview);
            await Until(() => preview.IsEnabled);
            Assert.True(Find<StackPanel>(view, "Candidate").IsVisible);
            Assert.False(review.IsEnabled);
            Assert.True(File.Exists(copy));
            if (!OperatingSystem.IsWindows()) { Assert.False(select.IsVisible); return; }
            select.IsChecked = true;
            Click(review);
            Assert.True(confirm.IsEffectivelyVisible);
            Assert.StartsWith("1 ", Find<TextBlock>(view, "OtherSize").Text, StringComparison.Ordinal);
            Assert.Contains(Path.GetFileName(copy), Find<TextBlock>(view, "Proposal").Text, StringComparison.Ordinal);
            Capture(window, "maintenance-confirm");
            Click(Find<Button>(view, "DeclineButton"));
            Assert.False(confirm.IsEffectivelyVisible);
            Assert.True(File.Exists(copy));
            Assert.False(review.IsEnabled);
            select.IsChecked = true;
            Click(review);
            Click(confirm);
            await Until(() => preview.IsEnabled);
            Assert.True(File.Exists(parked));
            Assert.False(File.Exists(copy));
            Click(preview);
            await Until(() => preview.IsEnabled);
            select.IsChecked = true;
            Click(review);
            Click(confirm);
            await Until(() => preview.IsEnabled);
            Assert.False(File.Exists(parked));
            Assert.Equal(bytes, File.ReadAllBytes(copy));
            Assert.Equal(bytes, File.ReadAllBytes(active));
            Assert.Equal(2, Find<ItemsControl>(view, "Journal").ItemCount);
            Capture(window, "maintenance-journal");
            Assert.Equal(0, services.AnalysisCalls);
        }
        finally { window.Close(); folder.Delete(true); }
    }

    private static async Task Until(Func<bool> done)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!done()) await Task.Delay(10, deadline.Token);
    }

    [AvaloniaFact]
    public void InspectPreviewAtDesktopAndCompactSizes()
    {
        if (Environment.GetEnvironmentVariable("FW_RENDER") is not { Length: > 0 } output) return;
        var data = UnifiedEvidenceTests.Create();
        File.WriteAllText(Path.Combine(output, "RenderBench.json"), ReportExporter.ToJson(data, new(Detailed: true)));
        var services = new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true), Result = data };
        using var model = new MainViewModel(services);
        var window = new MainWindow(model);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1440, 900);
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                model.ChangeSettings(model.Settings with { Theme = theme });
                Capture(window, $"welcome-{theme}");
            }
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            Capture(window, "minimum");
            Settle(window);
            foreach (var scale in new[] { 1.25, 1.5, 2.0 })
            {
                var size = new PixelSize((int)Math.Round(window.Bounds.Width * scale), (int)Math.Round(window.Bounds.Height * scale));
                using var surface = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
                surface.Render(window);
                surface.Save(Path.Combine(output, $"scale-{scale * 100:0}.png"), new PngBitmapEncoderOptions());
            }
            window.Width = 1440;
            window.Height = 900;
            model.SetResult(data);
            window.UseHighContrast(true);
            Assert.Contains("high-contrast", window.Classes);
            Capture(window, "high-contrast");
            window.UseHighContrast(false);
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                model.ChangeSettings(model.Settings with { Theme = theme });
                model.Navigate(AppPage.Home);
                model.SetDashboardMode(DashboardMode.Essential);
                Capture(window, $"overview-{theme}");
                var priority = Find<Button>(window, "ReviewPriority");
                Assert.True(priority.IsEffectivelyVisible);
                Assert.Contains("primary-action", priority.Classes);
                Assert.DoesNotContain("subtle-action", priority.Classes);
                Assert.DoesNotContain("primary-action", Find<Button>(window, "RunDashboardAnalysis").Classes);
                model.SetDashboardMode(DashboardMode.Advanced);
                Capture(window, $"advanced-{theme}");
                model.SelectDashboardBucket(7);
                Capture(window, $"selection-{theme}");
                foreach (var page in ReviewPages)
                {
                    model.Navigate(page);
                    Capture(window, $"{page}-{theme}");
                }
                model.Navigate(AppPage.Incidents);
                model.Select(model.AllRows.First(row => row.Incident.Category == IncidentCategory.ApplicationCrash));
                Capture(window, $"detail-{theme}");
                model.OpenAnalyze(AnalysisMode.Files);
                Capture(window, $"import-{theme}");
                model.OpenAnalyze(AnalysisMode.Recent);
                Capture(window, $"scan-{theme}");
            }
            foreach (var (language, index) in Languages.Select((language, index) => (language, index)))
            {
                var width = Widths[index % Widths.Length];
                window.Width = width;
                window.Height = width == 1280 ? 800 : 900;
                model.ChangeSettings(model.Settings with { Language = language, Theme = index % 2 == 0 ? AppTheme.Dark : AppTheme.Light });
                foreach (var page in new[] { AppPage.Home, AppPage.Health, AppPage.Analyze, AppPage.Detail, AppPage.Settings })
                {
                    if (page == AppPage.Analyze) model.OpenAnalyze(AnalysisMode.Around);
                    else model.Navigate(page);
                    Capture(window, $"{language}-{width}-{page}");
                }
            }
            Assert.Equal(0, services.AnalysisCalls);
        }
        finally { window.Close(); }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static T Find<T>(Control parent, string name) where T : Control =>
        parent.FindControl<T>(name) ?? parent.GetVisualDescendants().OfType<T>().FirstOrDefault(item => item.Name == name) ?? throw new InvalidOperationException(name);

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
    }

    private static void Capture(MainWindow window, string name)
    {
        if (Environment.GetEnvironmentVariable("FW_RENDER") is not { Length: > 0 } output) return;
        Settle(window);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException(name);
        frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
