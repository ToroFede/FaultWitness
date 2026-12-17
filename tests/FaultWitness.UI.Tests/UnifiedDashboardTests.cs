using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Controls;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.Core;

namespace FaultWitness.UI.Tests;

public sealed class UnifiedDashboardTests
{
    [Fact]
    public void PresentationModeAndRangeChangesKeepResultAndDoNotCollectAgain()
    {
        var services = new TestServices();
        using var viewModel = new MainViewModel(services);
        var result = SyntheticResults.Create(12);
        viewModel.SetResult(result);
        viewModel.SetFilter(new IncidentFilter(Priority: AttentionLevel.Attention));

        viewModel.SetDashboardMode(DashboardMode.Advanced);
        viewModel.SelectDashboardBucket(3);
        Assert.Equal(3, viewModel.SelectedDashboardBucketIndex);
        viewModel.SetDashboardRange(30);

        Assert.Same(result, viewModel.Result);
        Assert.Equal(30, viewModel.DashboardRangeDays);
        // The range describes the next scan. Keep the current timeline until data actually changes.
        Assert.Equal(3, viewModel.SelectedDashboardBucketIndex);
        Assert.Equal(0, services.AnalysisCalls);
        Assert.Equal(AttentionLevel.Attention, viewModel.Filter.Priority);
        viewModel.SetResult(SyntheticResults.Create(5));
        Assert.Null(viewModel.SelectedDashboardBucketIndex);
    }

    [Fact]
    public void TrendUsesDistinctIncidentsAndRetainsExplicitCoveragePerElapsedBucket()
    {
        var services = new TestServices();
        using var viewModel = new MainViewModel(services);
        viewModel.SetResult(SyntheticResults.Create(17));
        var presentation = new HomePresentation(viewModel);
        presentation.Refresh();

        Assert.Equal(8, presentation.TrendBuckets.Count);
        Assert.Equal(17, presentation.TrendBuckets.Sum(bucket => bucket.Count));
        Assert.All(presentation.TrendBuckets, bucket => Assert.Equal("Partial", bucket.StateKey));
        Assert.Equal(3, presentation.TrendCoverageLanes.Count);
        Assert.Contains(presentation.TrendCoverageLanes, lane => lane.Cells.Any(cell => cell.IsComplete));
        Assert.Contains(presentation.TrendCoverageLanes, lane => lane.Cells.Any(cell => cell.IsUnknown));
        for (var index = 1; index < presentation.TrendBuckets.Count; index++)
            Assert.Equal(presentation.TrendBuckets[index - 1].EndUtc, presentation.TrendBuckets[index].StartUtc);

        viewModel.SetDashboardRange(1);
        presentation.Refresh();
        Assert.Equal(17, presentation.DashboardIncidentCount);
    }

    [Fact]
    public void AdvancedFilterChangesIncidentGroupsAndSeverityCountsWithoutChangingScan()
    {
        var services = new TestServices();
        using var viewModel = new MainViewModel(services);
        viewModel.SetResult(SyntheticResults.Create(8));
        viewModel.SetDashboardMode(DashboardMode.Advanced);
        var presentation = new HomePresentation(viewModel);
        presentation.Refresh();
        Assert.Equal(8, presentation.DashboardIncidentCount);
        Assert.Equal(2, presentation.DashboardGroupCount);

        viewModel.SetFilter(new IncidentFilter(Priority: AttentionLevel.Attention));
        presentation.Refresh();

        Assert.Equal(1, presentation.DashboardIncidentCount);
        Assert.Equal(1, presentation.DashboardGroupCount);
        Assert.Equal(1, presentation.SeverityCounts.Sum(item => item.Count));
        Assert.Equal(0, services.AnalysisCalls);
    }

    [Fact]
    public void ImportedDashboardUsesArtifactCoverageRangeInsteadOfImportTimestamp()
    {
        using var viewModel = new MainViewModel(new TestServices());
        var imported = SyntheticResults.Create(5) with
        {
            StartedUtc = DateTimeOffset.UtcNow,
            FinishedUtc = DateTimeOffset.UtcNow.AddSeconds(1)
        };
        viewModel.SetResult(imported, imported: true);
        var presentation = new HomePresentation(viewModel);
        presentation.Refresh();

        Assert.Equal(5, presentation.DashboardIncidentCount);
        Assert.Equal(imported.Coverage.Min(item => item.ExaminedFromUtc), viewModel.DisplayedAnalysisFromUtc);
        Assert.Equal(imported.Coverage.Max(item => item.ExaminedToUtc), viewModel.DisplayedAnalysisToUtc);
    }

    [Fact]
    public void HealthUsesExistingPatternMembershipAndKeepsStandaloneIncidents()
    {
        using var viewModel = new MainViewModel(new TestServices());
        viewModel.SetResult(SyntheticResults.Create(3));
        var presentation = new HealthPresentation(viewModel);
        presentation.Refresh();

        Assert.Equal(2, presentation.Groups.Count);
        Assert.Equal(3, presentation.Groups.Sum(group => group.IncidentCount));
        Assert.Contains(presentation.Groups, group => group.IncidentCount == 2 && group.AssociatedRecords == 2);
        Assert.Contains(presentation.Groups, group => group.IncidentCount == 1);
        Assert.All(presentation.Groups, group => Assert.NotEmpty(group.Status));
    }

    [Fact]
    public void HealthKeepsObservedSeverityVisibleWhenCoverageIsPartial()
    {
        using var viewModel = new MainViewModel(new TestServices());
        var result = SyntheticResults.Create(3);
        var incidents = result.Incidents.ToArray();
        incidents[2] = incidents[2] with { Severity = IncidentSeverity.High };
        viewModel.SetResult(result with { Incidents = incidents });
        var presentation = new HealthPresentation(viewModel);
        presentation.Refresh();

        var group = Assert.Single(presentation.Groups, item => item.Occurrences.Any(row => row.Incident.Id == incidents[2].Id));
        Assert.True(group.IsUnknown);
        Assert.Contains(viewModel.Text.Get("SeverityHigh"), group.SeveritySummary, StringComparison.Ordinal);
        Assert.Contains(group.SeveritySummary, group.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void HealthGroupsUnmatchedIncidentsByExplicitCategoryWithoutClaimingSharedCause()
    {
        using var viewModel = new MainViewModel(new TestServices());
        var result = SyntheticResults.Create(8);
        viewModel.SetResult(result with { Patterns =
        [
            new RecurringPattern("first-pattern", IncidentCategory.Graphics, [result.Incidents[0].Id, result.Incidents[1].Id]),
            new RecurringPattern("overlapping-pattern", IncidentCategory.Graphics, [result.Incidents[1].Id, result.Incidents[2].Id])
        ] });
        var presentation = new HealthPresentation(viewModel);
        presentation.Refresh();

        Assert.Equal(2, presentation.Groups.Count);
        Assert.Contains(presentation.Groups, group => group.IsCategoryFamily && group.IncidentCount == 6 &&
            group.Summary.Contains("remain distinct", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(8, presentation.Groups.Sum(group => group.IncidentCount));
    }

    [Fact]
    public async Task DashboardAnalysisRunsSelectedPeriodAndReturnsToHome()
    {
        var services = new TestServices();
        using var viewModel = new MainViewModel(services);
        viewModel.SetDashboardRange(30);

        await viewModel.AnalyzeDashboardAsync();

        Assert.Equal(1, services.AnalysisCalls);
        Assert.InRange(services.To - services.From, TimeSpan.FromDays(29.99), TimeSpan.FromDays(30.01));
        Assert.Equal(AppPage.Home, viewModel.Page);
        Assert.True(viewModel.HasAnalysis);
    }

    [Fact]
    public void DetailReturnsToTheSelectedHealthContext()
    {
        using var viewModel = new MainViewModel(new TestServices());
        viewModel.SetResult(SyntheticResults.Create(2));
        viewModel.Navigate(AppPage.Health);
        viewModel.Select(viewModel.AllRows[0]);

        Assert.Equal(AppPage.Detail, viewModel.Page);
        Assert.Equal(AppPage.Health, viewModel.DetailReturnPage);
        viewModel.BackFromDetail();
        Assert.Equal(AppPage.Health, viewModel.Page);
    }
}

[Trait("Suite", "ManualVisualArtifacts")]
public sealed class UnifiedApplicationVisualTests
{
    [AvaloniaFact]
    public void ApprovedUnifiedScreens_RenderFromTheRealApplication()
    {
        using var viewModel = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "en") });
        var window = new MainWindow(viewModel);
        window.Show();
        viewModel.SetResult(SyntheticResults.Create(16));
        window.UpdateLayout();
        try
        {
            var output = Environment.GetEnvironmentVariable("FAULTWITNESS_UNIFIED_OUTPUT")
                ?? Path.Combine(FindRoot(), "artifacts", "stage4c-final", "rendered", "suite");
            Directory.CreateDirectory(output);
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                viewModel.ChangeSettings(viewModel.Settings with { Theme = theme, Language = "en" });
                viewModel.SetDashboardMode(DashboardMode.Essential);
                viewModel.Navigate(AppPage.Home);
                Capture(window, output, "home-essential", theme, 1280, 800);
                viewModel.SetDashboardMode(DashboardMode.Advanced);
                Capture(window, output, "home-advanced", theme, 1280, 800);
                if (theme == AppTheme.Light)
                {
                    viewModel.SelectDashboardBucket(6);
                    Capture(window, output, "home-advanced-selected-bucket", theme, 1280, 1100);
                    viewModel.SelectDashboardBucket(null);
                }
                viewModel.Navigate(AppPage.Health);
                Capture(window, output, "health", theme, 1280, 800);
            }

            viewModel.ChangeSettings(viewModel.Settings with { Theme = AppTheme.Light });
            viewModel.SetResult(SyntheticResults.Create(800));
            viewModel.SetDashboardMode(DashboardMode.Advanced);
            viewModel.Navigate(AppPage.Home);
            Capture(window, output, "home-advanced-many", AppTheme.Light, 1280, 900);
            viewModel.Navigate(AppPage.Health);
            Capture(window, output, "health-narrow-many", AppTheme.Light, 560, 900);
        }
        finally { window.Close(); }
    }

    private static void Capture(MainWindow window, string output, string page, AppTheme theme, int width, int height)
    {
        window.Width = width; window.Height = height; window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"The actual Avalonia {page} screen did not render.");
        frame.Save(Path.Combine(output, $"{page}-{theme.ToString().ToLowerInvariant()}-{width}x{height}.png"),
            new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private static string FindRoot()
    {
        var path = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(path, "FaultWitness.slnx")))
            path = Directory.GetParent(path)?.FullName ?? throw new DirectoryNotFoundException();
        return path;
    }
}

public sealed class HealthLocaleRenderingTests
{
    [AvaloniaFact]
    public void HealthScreenRendersAllLocalesAndAllThemesAtCompactWidth()
    {
        using var viewModel = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "en") });
        var window = new MainWindow(viewModel);
        window.Show();
        window.Width = 560;
        window.Height = 760;
        viewModel.SetResult(SyntheticResults.Create(80));
        viewModel.Navigate(AppPage.Health);
        window.UpdateLayout();
        try
        {
            foreach (var language in new[] { "en", "it", "es", "fr", "de", "pt", "ru", "pl" })
            foreach (var theme in new[] { AppTheme.System, AppTheme.Light, AppTheme.Dark })
            {
                viewModel.ChangeSettings(viewModel.Settings with { Language = language, Theme = theme });
                window.UpdateLayout();
                var health = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<Avalonia.Controls.ContentControl>("PageHost")!.Content);
                var presentation = Assert.IsType<HealthPresentation>(health.DataContext);
                foreach (var key in new[] { "HealthObservedSeverity", "HealthLastOccurrence", "HealthRecurrence", "HealthExpandGroup", "HealthCollapseGroup" })
                    Assert.NotEqual(key, presentation.Text[key]);
                using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"Health did not render for {language}/{theme}.");
                Assert.True(frame.PixelSize.Width > 0 && frame.PixelSize.Height > 0);
            }
        }
        finally { window.Close(); }
    }
}
