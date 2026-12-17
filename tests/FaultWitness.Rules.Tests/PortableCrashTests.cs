using System.Text;
using System.Text.Json;
using FaultWitness.Core;
using FaultWitness.Platform;

namespace FaultWitness.Rules.Tests;

/// <summary>Synthetic subsets of Apple's two-object .ips and systemd-coredump's journalctl -o json.</summary>
public sealed class PortableCrashTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"fw-portable-{Guid.NewGuid():N}"));
    private static readonly DateTimeOffset Time = new(2026, 11, 16, 20, 0, 0, TimeSpan.Zero);

    private const string Ips = """
        {"bug_type":"309","incident_id":"24217BE3-523B-4397-A666-61868D8C6F0D"}
        {"captureTime":"2026-11-16 21:00:00.0000 +0100","procName":"Draw","pid":207,
         "exception":{"type":"EXC_BAD_ACCESS"},"procPath":"/Users/private/Draw","usedImages":[{"name":"unrelated"}]}
        """;

    private const string Journal = """
        {"MESSAGE_ID":"fc2e22bc6ee647b6b90729ab34a250b1","_EXE":"/usr/lib/systemd/systemd-coredump","COREDUMP_SIGNAL":"11","COREDUMP_PID":"301","COREDUMP_EXE":"/home/private/Draw","COREDUMP_TIMESTAMP":"1794859200000000","__REALTIME_TIMESTAMP":"1794859205000000","COREDUMP_CMDLINE":"private"}
        """;

    [Theory]
    [InlineData(".ips", Ips, "macOS", "EXC_BAD_ACCESS")]
    [InlineData(".jsonl", Journal, "Linux", "11")]
    public async Task NativeRecordProducesTypedIncidentWithoutPathsOrDump(string extension, string data, string platform, string code)
    {
        var path = Path.Combine(folder.FullName, "private" + extension);
        await File.WriteAllTextAsync(path, data);
        var imported = await PortableCrashReader.ImportAsync(path, CancellationToken.None);
        Assert.Empty(imported.Errors);
        var scan = Analyze(imported.Batch);
        Assert.Equal(CoverageState.Partial, Assert.Single(scan.Coverage).State);
        var item = Assert.Single(scan.Incidents);
        Assert.True(item.IsHeadline);
        Assert.Equal(IncidentCategory.ApplicationCrash, item.Category);
        Assert.Equal("Draw", item.AnchorEvent.Process);
        Assert.Equal(platform, item.AnchorEvent.Platform);
        Assert.Equal(Time, item.StartTimeUtc);
        Assert.Equal(code, item.AnchorEvent.Field("ExceptionCode"));
        Assert.Null(item.AnchorEvent.Module);
        Assert.Empty(item.DumpArtifacts);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(scan), StringComparison.Ordinal);
        var json = Path.Combine(folder.FullName, "normalized.json");
        await File.WriteAllTextAsync(json, JsonSerializer.Serialize(item.SourceEvents));
        var reimport = await ReportReader.ImportAsync(json, CancellationToken.None);
        Assert.Empty(reimport.Errors);
        Assert.Equal(item.Signature, Assert.Single(Analyze(reimport.Batch).Incidents).Signature);
        var record = item.AnchorEvent;
        Assert.Empty(Analyze(new EventBatch([record with { Provider = "unrelated" }, record with { Channel = "unrelated" },
            record with { Platform = "unrelated" }, record with { Process = null }, record with { Fields = new Dictionary<string, string>() }], [])).Incidents);
    }

    [Fact]
    public void RepeatedJournalLineIsOneOccurrenceAndDistinctPidsRemainDistinct()
    {
        var bytes = Encoding.UTF8.GetBytes(string.Join('\n', Journal, Journal, Journal.Replace("301", "302", StringComparison.Ordinal)));
        var events = PortableCrashReader.ReadJournal(bytes, CancellationToken.None);
        var scan = Analyze(new EventBatch(events, []));
        Assert.Equal(2, scan.Incidents.Count);
        Assert.Equal(2, Assert.Single(scan.Patterns).IncidentIds.Count);
    }

    [Fact]
    public void OneMalformedLiveRowDoesNotHideAnotherCrash()
    {
        var bytes = Encoding.UTF8.GetBytes("{}\nbroken\n" + Journal);
        Assert.Single(PortableCrashReader.ReadJournal(bytes, CancellationToken.None, live: true));
    }

    [Fact]
    public async Task MissingFolderIsNotAnEmptySuccessfulScan()
    {
        var result = await PortableDiagnosticsProvider.ReadReportsAsync([Path.Combine(folder.FullName, "absent")], Time, Time, CancellationToken.None);
        Assert.Empty(result.Events);
        Assert.Equal(CoverageState.Unavailable, Assert.Single(result.Coverage).State);
    }

    [Fact]
    public async Task ScanUsesCaptureTimeDeduplicatesAndSkipsBrokenReports()
    {
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "one.ips"), Ips);
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "two.ips"), Ips);
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "other.ips"), "broken");
        var sample = await PortableDiagnosticsProvider.ReadReportsAsync([folder.FullName], Time, Time, CancellationToken.None);
        Assert.Single(sample.Events);
        Assert.Equal(CoverageState.Partial, Assert.Single(sample.Coverage).State);
        var outside = await PortableDiagnosticsProvider.ReadReportsAsync([folder.FullName], Time.AddSeconds(1), Time.AddHours(1), CancellationToken.None);
        Assert.Empty(outside.Events);
    }

    [Fact]
    public async Task InvalidImportReturnsNoEvidenceAndCancellationPropagates()
    {
        var path = Path.Combine(folder.FullName, "test.ips");
        foreach (var data in new[] { "{}", Ips.Replace("309", "288", StringComparison.Ordinal),
                     Ips.Replace("207", "207,\"isNonFatal\":true", StringComparison.Ordinal),
                     Ips.Replace("207", "207,\"pid\":201", StringComparison.Ordinal),
                     Ips.Replace(" +0100", "", StringComparison.Ordinal) })
        {
            await File.WriteAllTextAsync(path, data);
            var result = await PortableCrashReader.ImportAsync(path, CancellationToken.None);
            Assert.Empty(result.Batch.Events);
            Assert.NotEmpty(result.Errors);
        }
        await using (var stream = File.Create(path)) stream.SetLength(PortableCrashReader.MaximumBytes + 1);
        Assert.NotEmpty((await PortableCrashReader.ImportAsync(path, CancellationToken.None)).Errors);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PortableCrashReader.ImportAsync(path, new CancellationToken(true)));
    }

    [Theory]
    [InlineData("systemd-coredump", "other")]
    [InlineData("fc2e22bc", "01234567")]
    [InlineData("COREDUMP_PID", "_PID")]
    [InlineData("COREDUMP_SIGNAL", "SIGNAL")]
    [InlineData("COREDUMP_TIMESTAMP", "MISSING")]
    public void JournalRejectsUnrelatedOrIncompleteRecords(string before, string after) =>
        Assert.Throws<InvalidDataException>(() => PortableCrashReader.ReadJournal(
            Encoding.UTF8.GetBytes(Journal.Replace(before, after, StringComparison.Ordinal)), CancellationToken.None));

    private static ScanResult Analyze(EventBatch batch) => new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(batch, Time, Time);
    public void Dispose() => folder.Delete(true);
}
