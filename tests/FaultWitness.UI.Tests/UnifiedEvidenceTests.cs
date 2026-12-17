using System.Text.Json;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Platform;
using FaultWitness.Rules;

namespace FaultWitness.UI.Tests;

public sealed class UnifiedEvidenceTests
{
    private static readonly DateTimeOffset From = Local(10, 11, 5);
    private static readonly DateTimeOffset To = Local(17, 11, 5);
    private static readonly DateTimeOffset EarlyCrash = Local(10, 18, 20);
    private static readonly DateTimeOffset Restart = Local(16, 21, 16);
    private static readonly DateTimeOffset LateCrash = Local(17, 10, 42);
    private static readonly int[] AttachedRecordCounts = [3, 2, 3];

    public static ScanResult Create()
    {
        var records = new NormalizedEvent[]
        {
            Crash(1, EarlyCrash, 1420, Identity(101), SourceType.EventLog, "Application Error"),
            Crash(2, EarlyCrash.AddSeconds(3), 1420, Identity(101), SourceType.EventLog, "Windows Error Reporting"),
            // Before the WER archive coverage begins, two Application log records carry the same report ID.
            Crash(3, EarlyCrash.AddSeconds(12), 1420, Identity(101), SourceType.EventLog, "Windows Error Reporting", "4"),
            Record(4, Restart.AddSeconds(-20), "System", "Microsoft-Windows-WHEA-Logger", 1, IncidentSeverity.Medium,
                new Dictionary<string, string>()),
            Record(5, Restart, "System", "Microsoft-Windows-Kernel-Power", 41, IncidentSeverity.High,
                new Dictionary<string, string> { ["BugcheckCode"] = "0x0000007E" }),
            Crash(6, LateCrash, 2390, Identity(102), SourceType.EventLog, "Application Error"),
            Crash(7, LateCrash.AddSeconds(4), 2390, Identity(102), SourceType.EventLog, "Windows Error Reporting"),
            Crash(8, LateCrash.AddSeconds(8), null, Identity(102), SourceType.Wer, "Windows Error Reporting")
        };
        var coverage = new SourceCoverage[]
        {
            new(SourceType.EventLog, CoverageState.Complete, From, To, "coverage.event_log_complete", "System"),
            new(SourceType.EventLog, CoverageState.Complete, From, To, "coverage.event_log_complete", "Application"),
            new(SourceType.Wer, CoverageState.Partial, Local(13, 11, 5), To, "coverage.wer_partial"),
            new(SourceType.Reliability, CoverageState.Unavailable, null, null, "coverage.reliability_unavailable")
        };
        return new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new EventBatch(records, coverage), From, To);
    }

    [Fact]
    public void UsesRealRulesForThreeOccurrencesTwoGroupsAndEightRecords()
    {
        var result = Create();
        VerifyClassification(result);
        Assert.Equal(TimeSpan.FromDays(7), result.FinishedUtc - result.StartedUtc);
        Assert.All(result.Coverage.Where(row => row.SourceType == SourceType.EventLog), row =>
        {
            Assert.Equal(CoverageState.Complete, row.State);
            Assert.Equal(From, row.ExaminedFromUtc);
            Assert.Equal(To, row.ExaminedToUtc);
        });
        var wer = Assert.Single(result.Coverage, row => row.SourceType == SourceType.Wer);
        Assert.Equal(CoverageState.Partial, wer.State);
        Assert.Equal(Local(13, 11, 5), wer.ExaminedFromUtc);
        Assert.Equal(To, wer.ExaminedToUtc);
        var reliability = Assert.Single(result.Coverage, row => row.SourceType == SourceType.Reliability);
        Assert.Equal(CoverageState.Unavailable, reliability.State);
        Assert.Null(reliability.ExaminedFromUtc);
        Assert.Null(reliability.ExaminedToUtc);
    }

    [Fact]
    public async Task RedactedJsonAndBundleReproduceTheSameOccurrencesFromEightImportedRecords()
    {
        var result = Create();
        var directory = Directory.CreateTempSubdirectory("faultwitness-unified-");
        try
        {
            var jsonPath = Path.Combine(directory.FullName, "unified.json");
            var bundlePath = Path.Combine(directory.FullName, "unified.zip");
            var privacy = new ExportPrivacyOptions(Detailed: true);
            var serialized = ReportExporter.ToJson(result, privacy);
            using (var json = JsonDocument.Parse(serialized))
            {
                var root = json.RootElement;
                Assert.Equal(2, root.GetProperty("SchemaVersion").GetInt32());
                Assert.Equal(From, root.GetProperty("StartedUtc").GetDateTimeOffset());
                Assert.Equal(To, root.GetProperty("FinishedUtc").GetDateTimeOffset());
                Assert.Equal(3, root.GetProperty("Incidents").GetArrayLength());
                Assert.Equal(8, root.GetProperty("Incidents").EnumerateArray().Sum(item => item.GetProperty("Events").GetArrayLength()));
                Assert.Equal(4, root.GetProperty("Coverage").GetArrayLength());
            }
            Assert.Contains("RenderBench.exe", ReportExporter.ToMarkdown(result, privacy), StringComparison.Ordinal);
            Assert.Contains("0xC0000005", ReportExporter.ToHtml(result, privacy), StringComparison.Ordinal);
            Assert.Contains("1.0.0.0", serialized, StringComparison.Ordinal);

            await File.WriteAllTextAsync(jsonPath, serialized, TestContext.Current.CancellationToken);
            await ReportExporter.CreateSupportBundleAsync(bundlePath, result, privacy, TestContext.Current.CancellationToken);
            var expected = result.Incidents.SelectMany(item => item.SourceEvents).Select(item => item.Id).Order().ToArray();
            foreach (var path in new[] { jsonPath, bundlePath })
            {
                var imported = await ReportReader.ImportAsync(path, TestContext.Current.CancellationToken);
                Assert.Empty(imported.Errors);
                Assert.Equal(expected, imported.Batch.Events.Select(item => item.Id).Order());
                Assert.All(imported.Batch.Events, item => Assert.Null(item.RawData));
                var coverage = Assert.Single(imported.Batch.Coverage);
                Assert.Equal((SourceType.Imported, CoverageState.Partial), (coverage.SourceType, coverage.State));

                var recomputed = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(imported.Batch, From, To,
                    TestContext.Current.CancellationToken);
                VerifyClassification(recomputed);
                Assert.Equal(result.Incidents.Select(item => item.Signature), recomputed.Incidents.Select(item => item.Signature));
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void VerifyClassification(ScanResult result)
    {
        Assert.Equal(3, result.Incidents.Count);
        Assert.Equal(8, result.Incidents.SelectMany(item => item.SourceEvents).Select(item => item.Id).Distinct().Count());
        Assert.Equal(new[] { LateCrash, Restart, EarlyCrash }, result.Incidents.Select(item => item.StartTimeUtc));
        Assert.Equal(AttachedRecordCounts, result.Incidents.Select(item => item.SourceEvents.Count));
        var power = Assert.Single(result.Incidents, item => item.Category == IncidentCategory.Power);
        Assert.Equal(IncidentSeverity.High, power.Severity);
        Assert.Contains(power.Findings, finding => finding.RuleId == "power.bugcheck_reboot");
        var pattern = Assert.Single(result.Patterns);
        Assert.Equal(IncidentCategory.ApplicationCrash, pattern.Category);
        Assert.Equal(result.Incidents.Where(item => item.Category == IncidentCategory.ApplicationCrash).Select(item => item.Id), pattern.IncidentIds);
        Assert.All(result.Incidents.Where(item => item.Category == IncidentCategory.ApplicationCrash), item =>
        {
            Assert.Equal(IncidentSeverity.Medium, item.Severity);
            Assert.Contains(item.Findings, finding => finding.RuleId == "application.repeated_signature");
            Assert.Equal(2, item.Relations.Count(relation => relation.Kind == RelationKind.SameReport));
        });

        using var vm = new MainViewModel(new TestServices());
        vm.SetResult(result);
        Assert.Equal(2, IncidentFamilyGrouping.Build(result, vm.AllRows).Length);
        Assert.Equal(1, vm.AllRows.Count(row => row.Priority == AttentionLevel.Attention));
        Assert.Equal(2, vm.AllRows.Count(row => row.Priority == AttentionLevel.Knowing));
    }

    private static NormalizedEvent Crash(int id, DateTimeOffset time, int? pid, Guid reportId, SourceType source,
        string provider, string reportStatus = "0")
    {
        var fields = new Dictionary<string, string>
        {
            ["AppVersion"] = "1.0.0.0", ["ModuleVersion"] = "2.3.4.5", ["ExceptionCode"] = "0xC0000005",
            ["ReportId"] = reportId.ToString(), ["FaultOffset"] = "0x4A2B"
        };
        if (provider == "Windows Error Reporting")
        {
            fields.Add("EventType", "APPCRASH");
            fields.Add("ReportStatus", reportStatus);
        }
        return new(Identity(id), source, "Windows", time, source == SourceType.Wer ? null : "Application",
            provider, provider == "Application Error" ? 1000 : 1001, 0, IncidentSeverity.Medium,
            "RenderBench.exe", pid, "CanvasRuntime.dll", null, fields, "synthetic-record-" + id);
    }

    private static NormalizedEvent Record(int id, DateTimeOffset time, string channel, string provider, int eventId,
        IncidentSeverity severity, IReadOnlyDictionary<string, string> fields) =>
        new(Identity(id), SourceType.EventLog, "Windows", time, channel, provider, eventId, 0, severity,
            null, null, null, null, fields, "synthetic-record-" + id);

    private static Guid Identity(int number) => new(number, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    private static DateTimeOffset Local(int day, int hours, int minutes) =>
        new DateTimeOffset(2026, 11, day, hours, minutes, 0, TimeSpan.FromHours(1)).ToUniversalTime();
}
