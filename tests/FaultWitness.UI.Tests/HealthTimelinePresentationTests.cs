using System.Globalization;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.UI.Tests;

public sealed class HealthTimelinePresentationTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 10, 11, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddDays(7);
    private static readonly LocalizationService Text = new();

    [Fact]
    public void CalendarAndElapsedTimeShowTheSameTotalWithDifferentGroups()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new("it") });
        vm.SetResult(UnifiedEvidenceTests.Create());
        var home = new HomePresentation(vm);
        home.Refresh();
        var health = new HealthPresentation(vm);
        health.Refresh();
        Assert.Equal("3", home.TrendCaption.Total);
        Assert.Equal(home.TrendCaption.Total, health.TrendCaption.Total);
        Assert.Equal("1 + 2 =", health.TrendCaption.Addition);
        Assert.Contains("21 h", health.TrendCaption.Scale, StringComparison.Ordinal);
        Assert.Equal(string.Join(" + ", home.TrendBuckets.Where(b => b.Count > 0).Select(b => b.Count)) + " =",
            home.TrendCaption.Addition);
    }

    [Fact]
    public void RecurrenceMarkersUseTheCommonElapsedUtcScaleAndExtendForOutOfWindowEvents()
    {
        var rows = new[]
        {
            Row(Start, IncidentSeverity.Medium),
            Row(Start.AddDays(3.5), IncidentSeverity.Low),
            Row(End, IncidentSeverity.High),
            Row(Start.AddHours(-2), IncidentSeverity.Low)
        };
        var window = HealthTimelinePresentation.ResolveWindow(Start, End, false, [], rows);
        var markers = HealthTimelinePresentation.BuildMarkers(rows, window, CultureInfo.InvariantCulture);

        Assert.True(window.HasKnownAnalysisInterval);
        Assert.True(window.IncludesIncidentsOutsideAnalysisInterval);
        Assert.Equal(1, window.OutsideIncidentCount);
        Assert.Equal(rows.Min(row => row.Incident.StartTimeUtc).UtcTicks, window.DisplayStartUtc!.Value.UtcTicks);
        Assert.Equal(0d, window.Position(window.DisplayStartUtc.Value), 8);
        Assert.Equal(1d, window.Position(End), 8);
        Assert.InRange(window.Position(Start.AddDays(3.5)), 0.5, 0.51);
        Assert.Equal(4, markers.Length);
        Assert.True(markers.Single(item => item.IncidentId == rows[2].Incident.Id).Position > 0.99);
    }

    [Fact]
    public void CollisionsAggregateOnlyForDrawingAndRetainAllOccurrenceIds()
    {
        var rows = new[]
        {
            Row(Start.AddHours(1), IncidentSeverity.High),
            Row(Start.AddHours(1), IncidentSeverity.Medium),
            Row(Start.AddDays(2), IncidentSeverity.Low)
        };
        var window = HealthTimelinePresentation.ResolveWindow(Start, End, false, [], rows);
        var markers = HealthTimelinePresentation.BuildMarkers(rows, window, CultureInfo.InvariantCulture);
        var clusters = HealthTimelinePresentation.ClusterMarkers(markers, 100, 8);

        Assert.Equal(2, clusters.Length);
        var collision = Assert.Single(clusters, item => item.Count == 2);
        Assert.Equal(2, collision.IncidentIds.Count);
        Assert.Equal(rows.Take(2).Select(row => row.Incident.Id).ToHashSet(), collision.IncidentIds.ToHashSet());
        Assert.Equal(3, markers.Length);
    }

    [Fact]
    public void BucketBoundariesAndRepeatedLocalClockHourRemainDistinctInUtc()
    {
        var rows = Enumerable.Range(0, 9)
            .Select(index => Row(Start.AddTicks((long)(End.Subtract(Start).Ticks * (index / 8d))), IncidentSeverity.Medium))
            .ToArray();
        var window = HealthTimelinePresentation.ResolveWindow(Start, End, false, [], rows);
        var buckets = HealthTimelinePresentation.BuildTrendBuckets(rows, window, [], Text, null);
        Assert.Equal(8, buckets.Length);
        Assert.Equal(9, buckets.Sum(bucket => bucket.Count));
        Assert.Equal(2, buckets[^1].Count);
        Assert.Contains(rows[^1].Incident.Id, buckets[^1].IncidentIds);
        Assert.Equal(0, window.BucketIndex(Start, 8));
        Assert.Equal(1, window.BucketIndex(window.Boundary(1, 8), 8));
        Assert.Equal(7, window.BucketIndex(End, 8));

        var beforeClockChange = new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(2));
        var afterClockChange = new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(1));
        var dstWindow = HealthTimelinePresentation.ResolveWindow(beforeClockChange.AddHours(-1), afterClockChange.AddHours(1), false, [],
            [Row(beforeClockChange, IncidentSeverity.Medium), Row(afterClockChange, IncidentSeverity.Medium)]);
        var dstMarkers = HealthTimelinePresentation.BuildMarkers(
            [Row(beforeClockChange, IncidentSeverity.Medium), Row(afterClockChange, IncidentSeverity.Medium)], dstWindow, CultureInfo.InvariantCulture);
        Assert.Equal(1d / 3d, dstMarkers[0].Position, 6);
        Assert.Equal(2d / 3d, dstMarkers[1].Position, 6);
        Assert.Equal(TimeSpan.FromHours(1), afterClockChange.ToUniversalTime() - beforeClockChange.ToUniversalTime());
    }

    [Fact]
    public void DenseHealthBucketsKeepIncidentCountsSeparateFromSeverityAndHomePriorityColors()
    {
        var source = SyntheticResults.Create(800);
        var rows = source.Incidents.Select((incident, index) =>
        {
            var timestamp = Start.AddTicks((long)(TimeSpan.FromDays(7).Ticks * (index / 799d)));
            var severity = index == 0 ? IncidentSeverity.High : index % 2 == 0 ? IncidentSeverity.Medium : IncidentSeverity.Low;
            return Row(timestamp, severity, incident.Id);
        }).ToArray();
        var window = HealthTimelinePresentation.ResolveWindow(Start, End, false, source.Coverage, rows);
        var buckets = HealthTimelinePresentation.BuildTrendBuckets(rows, window, source.Coverage, Text, null);
        var plotBuckets = buckets.Select(bucket => bucket.PlotBucket).ToArray();

        Assert.Equal(800, buckets.Sum(bucket => bucket.Count));
        Assert.Equal(1, buckets.Sum(bucket => bucket.SeverityCounts.Where(item => item.Severity == IncidentSeverity.High).Sum(item => item.Count)));
        Assert.Equal(399, buckets.Sum(bucket => bucket.SeverityCounts.Where(item => item.Severity == IncidentSeverity.Medium).Sum(item => item.Count)));
        Assert.Equal(400, buckets.Sum(bucket => bucket.SeverityCounts.Where(item => item.Severity == IncidentSeverity.Low).Sum(item => item.Count)));
        Assert.All(plotBuckets, bucket => Assert.Null(bucket.HighestPriority));
        Assert.Single(buckets, bucket => bucket.MaximumSeverity == IncidentSeverity.High);
        Assert.Equal(800, buckets.SelectMany(bucket => bucket.IncidentIds).Distinct().Count());
    }

    [Fact]
    public void CoverageKeepsSourceSegmentsGapsStatesAndUnknownEndpointsSeparate()
    {
        var middle = Start.AddDays(3);
        SourceCoverage[] sources =
        [
            new(SourceType.EventLog, CoverageState.Complete, Start, middle, "complete", "System"),
            new(SourceType.EventLog, CoverageState.Partial, middle.AddHours(2), End, "partial", "System"),
            new(SourceType.Wer, CoverageState.AccessDenied, null, null, "denied"),
            new(SourceType.Reliability, CoverageState.NotSupported, Start.AddDays(-1), End.AddDays(1), "unsupported")
        ];
        var window = HealthTimelinePresentation.ResolveWindow(Start, End, false, sources, []);
        var details = sources.Select(source => CoverageDetailPresentation.From(source, Text)).ToArray();
        var lanes = HealthTimelinePresentation.BuildCoverageLanes(details, window, Text);

        Assert.Equal(4, lanes.Length);
        Assert.Equal("System", lanes[0].Detail.Source.Channel);
        Assert.Equal(0d, lanes[0].StartPosition);
        Assert.Equal(3d / 7d, lanes[0].EndPosition!.Value, 6);
        Assert.True(lanes[1].IsPartial);
        Assert.InRange(lanes[1].StartPosition!.Value, 0.44, 0.45);
        Assert.True(lanes[2].IsUnknownInterval);
        Assert.False(lanes[2].IsComplete);
        Assert.True(lanes[3].IsNotSupported);
        Assert.Equal(1d, lanes[3].EndPosition);
        Assert.Contains("UTC", lanes[1].AccessibleName, StringComparison.Ordinal);
        Assert.True(lanes[0].EndPosition!.Value < lanes[1].StartPosition!.Value);
    }

    [Fact]
    public void ImportedAndUnknownWindowsUseOnlyDefensibleBounds()
    {
        var source = new SourceCoverage(SourceType.Imported, CoverageState.Partial, Start.AddDays(1), End.AddDays(-1), "sample");
        var outside = Row(Start, IncidentSeverity.Medium);
        var imported = HealthTimelinePresentation.ResolveWindow(Start, End, true, [source], [outside]);
        Assert.True(imported.HasKnownAnalysisInterval);
        Assert.True(imported.IncludesIncidentsOutsideAnalysisInterval);
        Assert.Equal(Start, imported.DisplayStartUtc);

        var unknownImport = HealthTimelinePresentation.ResolveWindow(Start, End, true,
            [new SourceCoverage(SourceType.Imported, CoverageState.Partial, null, null, "sample")], [outside]);
        Assert.False(unknownImport.HasKnownAnalysisInterval);
        Assert.Equal(outside.Incident.StartTimeUtc, unknownImport.DisplayStartUtc);
        Assert.Equal(outside.Incident.StartTimeUtc, unknownImport.DisplayEndUtc);

        var empty = HealthTimelinePresentation.ResolveWindow(Start, End, true,
            [new SourceCoverage(SourceType.Imported, CoverageState.Unavailable, null, null, "empty")], []);
        Assert.False(empty.HasDisplayInterval);
        Assert.Empty(HealthTimelinePresentation.BuildTrendBuckets([], empty, [], Text, null));
    }

    [AvaloniaFact]
    public void HealthChartAndVirtualizedOccurrenceListExposeSelectionAndExactIdentity()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var first = Row(Start, IncidentSeverity.High);
        var middle = Row(Start.AddDays(3), IncidentSeverity.Medium);
        var last = Row(End, IncidentSeverity.Low);
        var fixture = new ScanResult([first.Incident, middle.Incident, last.Incident],
            [new(SourceType.EventLog, CoverageState.Complete, Start, End, "synthetic", "System"),
             new(SourceType.Wer, CoverageState.Partial, Start.AddDays(3), End, "synthetic")], Start, End);
        vm.SetResult(fixture);
        vm.SetFilter(new IncidentFilter(Category: IncidentCategory.Power));
        vm.Navigate(AppPage.Health);
        var window = new MainWindow(vm) { Width = 1440, Height = 900 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var health = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var presentation = Assert.IsType<HealthPresentation>(health.DataContext);
            Assert.Equal(3, presentation.TrendBuckets.Sum(bucket => bucket.Count));
            Assert.Equal(3, presentation.Groups.Sum(group => group.IncidentCount));
            Assert.False(presentation.HasAnalysisWindowDifference);
            Assert.Equal(8, health.FindControl<ItemsControl>("HealthTrendChart")!.GetVisualDescendants().OfType<Button>().Count());
            health.FindControl<Expander>("HealthGroupOccurrencesDisclosure")!.IsExpanded = true;
            window.UpdateLayout();
            var occurrenceButton = health.GetVisualDescendants().OfType<Button>().First(button => button.DataContext is IncidentRow);
            var row = Assert.IsType<IncidentRow>(occurrenceButton.DataContext);
            var accessibleName = AutomationProperties.GetName(occurrenceButton);
            Assert.Contains(row.Incident.Id.ToString("D"), accessibleName, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(row.Incident.StartTimeUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), accessibleName, StringComparison.Ordinal);

            var selected = health.FindControl<ItemsControl>("HealthTrendChart")!.GetVisualDescendants().OfType<Button>().First();
            Assert.True(selected.Focus());
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.UpdateLayout();
            Assert.True(presentation.HasSelectedTrendBucket);
            Assert.True(presentation.TrendBuckets[0].IsSelected);
            Assert.Empty(vm.FilteredRows);
            Assert.Equal(3, presentation.TrendBuckets.Sum(bucket => bucket.Count));
            Assert.Equal(AppPage.Health, vm.Page);
            health.FindControl<Button>("ViewHealthBucketIncidents")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(AppPage.Incidents, vm.Page);
            Assert.Equal(new[] { first.Incident.Id }, vm.Filter.Occurrences);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void ZeroIncidentsAndNoAnalysisRemainDistinctStates()
    {
        using var vm = new MainViewModel(new TestServices());
        var presentation = new HealthPresentation(vm);
        presentation.Refresh();
        Assert.False(presentation.HasAnalysis);
        Assert.Empty(presentation.TrendBuckets);

        vm.SetResult(new ScanResult([], [new(SourceType.EventLog, CoverageState.Partial, null, null, "unknown")], Start, End));
        presentation.Refresh();
        Assert.True(presentation.HasAnalysis);
        Assert.True(presentation.HasNoGroups);
        Assert.True(presentation.HasNoTrendOccurrences);
        Assert.Single(presentation.CoverageLanes);
        Assert.True(presentation.CoverageLanes[0].IsUnknownInterval);
        Assert.NotEqual("ready", presentation.OverallStatusKind);

        vm.SetResult(new ScanResult([], [new(SourceType.Imported, CoverageState.Partial, null, null, "unknown-import")], Start, End), imported: true);
        presentation.Refresh();
        Assert.False(presentation.TimelineWindow!.HasKnownAnalysisInterval);
        Assert.False(presentation.TimelineWindow.HasDisplayInterval);
        Assert.False(presentation.HasAnalysisWindowDifference);
        Assert.Contains(presentation.Text["NotAvailable"], presentation.TrendWindow, StringComparison.Ordinal);
    }

    [Fact]
    public void HealthTimelineLabelsExistInAllEightLanguages()
    {
        foreach (var language in new[] { "en", "it", "es", "fr", "de", "pt", "ru", "pl" })
        {
            var localized = new LocalizationService();
            localized.SetCulture(language);
            foreach (var key in new[] { "HealthAnalysisWindow", "HealthWindowDisplayed", "HealthWindowExtended",
                         "HealthWindowFromOccurrences", "HealthCoverageScale", "HealthOccurrenceAccessible",
                         "HealthMaximumSeverity", "HealthCoverageOutsideWindow", "HealthTrendHelp",
                         "HealthWindowMatches", "HealthSourceDetails", "HealthCoverageSameScale" })
                Assert.NotEqual(key, localized.Get(key));
        }
    }

    private static IncidentRow Row(DateTimeOffset at, IncidentSeverity severity, Guid? id = null)
    {
        var seed = SyntheticResults.Incident(0, at);
        var incident = seed with { Id = id ?? Guid.NewGuid(), StartTimeUtc = at, EndTimeUtc = at, Severity = severity };
        return new IncidentRow(incident, Text, 1);
    }
}
