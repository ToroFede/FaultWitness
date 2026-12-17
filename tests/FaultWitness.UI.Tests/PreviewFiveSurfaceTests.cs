using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Components;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;

namespace FaultWitness.UI.Tests;

public sealed class PreviewFiveSurfaceTests
{
    [Fact]
    public void HomeAndHealthUseTheStopCodeAlreadyFoundInTheEpisode()
    {
        using var vm = new MainViewModel(new TestServices());
        vm.SetResult(UnifiedEvidenceTests.Create());
        var home = new HomePresentation(vm);
        home.Refresh();
        var restart = Assert.Single(vm.AllRows, r => r.Incident.Category == IncidentCategory.Power);
        var family = Assert.Single(HealthPresentation.BuildGroups(vm, vm.AllRows), g => g.Occurrences.Contains(restart));
        var detail = new IncidentDetailPresentation();
        detail.Refresh(restart, vm.Result, vm.Text, vm.Origin);
        Assert.Contains("0x0000007E", home.CheckedEvidence, StringComparison.Ordinal);
        Assert.Equal(detail.CheckResult, home.CheckedEvidence);
        Assert.Equal(detail.CheckResult, family.CheckedEvidence);
        Assert.Equal(detail.BestNextStep, family.NextCheck);
        Assert.Equal(detail.BestNextStep, home.NextCheck);
    }

    [Fact]
    public void UndatedAndDeniedSourcesCannotColorAnIntervalAsPartiallyRead()
    {
        using var vm = new MainViewModel(new TestServices());
        var result = UnifiedEvidenceTests.Create();
        vm.SetResult(result with { Coverage = [
            new(SourceType.Wer, CoverageState.Complete, null, null, "synthetic"),
            new(SourceType.EventLog, CoverageState.AccessDenied, result.StartedUtc.AddMinutes(10),
                result.StartedUtc.AddMinutes(40), "synthetic", "System")
        ] });
        var home = new HomePresentation(vm);
        home.Refresh();
        Assert.All(home.TrendBuckets, bucket => Assert.Equal("UnknownInterval", bucket.StateKey));
        Assert.All(home.TrendCoverageLanes[0].Cells, cell => Assert.True(cell.IsUnknown));
        Assert.Contains(home.TrendCoverageLanes[1].Cells, cell => cell.StateKey == "AccessDenied");
        Assert.DoesNotContain(home.TrendCoverageLanes.SelectMany(lane => lane.Cells), cell => cell.IsPartial);
    }

    [AvaloniaTheory]
    [InlineData("it", AppTheme.Light, 1440, 900)]
    [InlineData("de", AppTheme.Dark, 560, 600)]
    [InlineData("pl", AppTheme.Light, 560, 600)]
    public void ChartLabelsIdentifyActualPriorityAndSelectedIntervals(string language, AppTheme theme, int width, int height)
    {
        using var vm = new MainViewModel(new TestServices { Settings = new(language, theme, ReduceMotion: true) });
        var result = UnifiedEvidenceTests.Create();
        vm.SetResult(result);
        var restart = Assert.Single(result.Incidents, incident => incident.Category == IncidentCategory.Power);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, width, height);
            vm.SetDashboardMode(DashboardMode.Advanced);
            window.UpdateLayout();
            var host = window.FindControl<ContentControl>("PageHost")!;
            var home = Assert.IsType<HomeView>(host.Content);
            var plot = home.FindControl<TrendPlot>("DashboardPlot")!;
            var restartBucket = Assert.Single(plot.Buckets!, bucket => bucket.IncidentIds.Contains(restart.Id));
            Assert.Equal(AttentionLevel.Attention, restartBucket.HighestPriority);
            var expected = restart.StartTimeUtc.ToLocalTime().ToString("d MMM", vm.Text.Culture);
            Assert.Equal(expected, restartBucket.AxisLabel);
            var expectedTime = restart.StartTimeUtc.ToLocalTime().ToString("g", vm.Text.Culture);
            Assert.Contains(expectedTime, restartBucket.AccessibleName, StringComparison.Ordinal);

            // The neighboring selected interval and the priority incident both keep a date.
            vm.SelectDashboardBucket((restartBucket.Index + 1) % plot.Buckets!.Count);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var ticks = plot.AxisTicks();
            Assert.Contains(ticks, tick => tick.Index == restartBucket.Index);
            Assert.Contains(ticks, tick => tick.Index == vm.SelectedDashboardBucketIndex);
            CheckBounds(plot);
            if (width <= 560)
            {
                Assert.False(home.FindControl<Border>("IncidentCountSymbol")!.IsEffectivelyVisible);
                plot.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Capture(window, $"axis-home-{language}-{width}x{height}", width, height);

            vm.Navigate(AppPage.Health);
            window.UpdateLayout();
            var health = Assert.IsType<HealthView>(host.Content).FindControl<TrendPlot>("HealthTrendPlot")!;
            var interval = Assert.Single(health.Buckets!, bucket => bucket.IncidentIds.Contains(restart.Id));
            Assert.Equal(expected, interval.AxisLabel);
            Assert.Contains(expectedTime, interval.AccessibleName, StringComparison.Ordinal);
            Assert.Contains(health.AxisTicks(), tick => tick.Index == interval.Index);
            CheckBounds(health);
        }
        finally { window.Close(); }
    }

    private static void CheckBounds(TrendPlot plot)
    {
        foreach (var row in plot.AxisTicks().GroupBy(tick => tick.Row))
        {
            double previousRight = 24;
            foreach (var tick in row.OrderBy(tick => tick.Left))
            {
                Assert.True(tick.Left >= previousRight + 5.9);
                previousRight = tick.Left + tick.Label.Width;
                Assert.InRange(previousRight, 30, plot.Bounds.Width + 0.01);
            }
        }
    }

    [AvaloniaFact]
    public async Task SettingsCopiesFullBuildWithoutExpandingTheDefaultLayout()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new("ru") });
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 560, 600);
            vm.Navigate(AppPage.Settings);
            window.UpdateLayout();
            var settings = Assert.IsType<SettingsView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var details = settings.FindControl<Expander>("BuildDetails")!;
            Assert.False(details.IsExpanded);
            details.IsExpanded = true;
            window.UpdateLayout();
            var box = settings.FindControl<TextBox>("FullBuildId")!;
            Assert.Equal(ReleaseIdentity.Build, box.Text);
            Assert.True(box.IsReadOnly);
            settings.FindControl<Button>("CopyBuildId")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ReleaseIdentity.Build, await window.Clipboard!.TryGetTextAsync());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DenseGermanReportFitsCompactReviewPages()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new("de", AppTheme.Dark, ReduceMotion: true) });
        vm.SetResult(SyntheticResults.Create(800));
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 560, 600);
            foreach (var page in new[] { AppPage.Home, AppPage.Health, AppPage.Export, AppPage.Storage, AppPage.Maintenance, AppPage.Settings })
            {
                vm.Navigate(page);
                if (page == AppPage.Export) await window.ExportReady;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var view = Assert.IsAssignableFrom<UserControl>(window.FindControl<ContentControl>("PageHost")!.Content);
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().First();
                Assert.InRange(scroll.Extent.Width, 0, scroll.Viewport.Width + 1);
                Capture(window, $"compact-dense-{page}-de", 560, 600);
            }
        }
        finally { window.Close(); }
    }

    private static void Capture(MainWindow window, string name, int width, int height)
    {
        if (Environment.GetEnvironmentVariable("FW_RENDER") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
        VisualRenderGeometry.AssertFrameMatches(window, frame, width, height, name);
        frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
