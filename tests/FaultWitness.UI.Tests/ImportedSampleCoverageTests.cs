using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.Core;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

public sealed class ImportedSampleCoverageTests
{
    private static readonly int[] Seconds = [0, 4, 8];
    private static readonly int[] Buckets = [0, 4, 7];

    [Fact]
    public void PointSamplesBelongToTheirIncidentBucketsIncludingBothOuterEdges()
    {
        using var model = new MainViewModel(new TestServices());
        var start = DateTimeOffset.UnixEpoch;
        var samples = Seconds.Select(i => SyntheticResults.Incident(i, start)).ToArray();
        var coverage = samples.Select(i => new SourceCoverage(SourceType.Imported, CoverageState.Partial,
            i.StartTimeUtc, i.StartTimeUtc, "coverage.import_sample")).ToArray();
        model.SetResult(new(samples, coverage, start, start.AddSeconds(8)), imported: true);
        var home = new HomePresentation(model);
        home.Refresh();
        Assert.Equal(Buckets, home.TrendBuckets.Where(b => b.StateKey == "Partial").Select(b => b.Index));
        Assert.All(home.TrendCoverageLanes, lane => Assert.Single(lane.Cells, cell => cell.IsPartial));
    }

    [Fact]
    public void HistoryFingerprintIgnoresCopyLocationButSeparatesHosts()
    {
        var sample = SyntheticResults.Create(1).Incidents[0].AnchorEvent;
        var first = sample with { Fields = new Dictionary<string, string> { ["Computer"] = "LAB-A" } };
        var copy = first with { Id = Guid.NewGuid(), SourceReference = "import:copy.evtx:1" };
        var other = copy with { Fields = new Dictionary<string, string> { ["Computer"] = "LAB-B" } };
        Assert.Equal(FaultWitnessStore.ImportFingerprint([first]), FaultWitnessStore.ImportFingerprint([copy]));
        Assert.NotEqual(FaultWitnessStore.ImportFingerprint([first]), FaultWitnessStore.ImportFingerprint([other]));
    }
}
