using System.Globalization;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.Localization;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

public sealed class PreviewSixOverviewTests
{
    [Theory]
    [InlineData(0, "0 need attention")]
    [InlineData(1, "1 needs attention")]
    [InlineData(2, "2 need attention")]
    public void EnglishHistoryCountsAgreeWithTheNumberOfIncidents(int count, string expected)
    {
        var time = DateTimeOffset.UnixEpoch;
        var metadata = new ScanHistoryMetadata("recent", time, time, 15, count, 3, 4, null);
        var row = new HistoryRow(new StoredScan("example", time, time, "1.0", metadata, []), new LocalizationService());
        Assert.Equal(expected + " · 3 worth knowing · 4 background", row.Counts);
    }

    [Theory]
    [InlineData(11, 16, 11, 17, "16-17 nov")]
    [InlineData(11, 30, 12, 1, "30 nov-1 dic")]
    [InlineData(11, 16, 11, 16, null)]
    [InlineData(11, 16, 11, 18, null)]
    public void CalendarRangeUsesBothDatesOnlyForConsecutiveDays(int m1, int d1, int m2, int d2, string? expected)
    {
        var start = new DateTimeOffset(2026, m1, d1, 13, 30, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, m2, d2, 15, 20, 0, TimeSpan.Zero);
        Assert.Equal(expected, TrendBucketPresentation.TwoDayLabel(start, end, CultureInfo.GetCultureInfo("it")));
    }

    [Fact]
    public void EssentialGivesTheIncidentPrecedenceAndIdentifiesTheRecordedCode()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new("it", AppTheme.Light) });
        vm.SetResult(UnifiedEvidenceTests.Create());
        var home = new HomePresentation(vm);
        home.Refresh();
        Assert.True(home.EmphasizeOpenIncident);
        Assert.Equal("Codice trovato", home.EvidenceHeading);

        var health = new HealthPresentation(vm);
        health.Refresh();
        var finalInterval = health.TrendBuckets[^1];
        Assert.Equal("16-17 nov", finalInterval.PlotBucket.RangeAxisLabel);
        var group = Assert.Single(health.Groups, family => family.Occurrences.Contains(home.FirstToReview!));
        health.Select(group);
        Assert.Equal(home.EvidenceHeading, health.EvidenceHeading);
        Assert.Contains("Tutte le famiglie", health.IntervalHeading, StringComparison.Ordinal);
        Assert.Contains("questa famiglia", health.FamilyIncidentsLabel, StringComparison.Ordinal);
    }
}
