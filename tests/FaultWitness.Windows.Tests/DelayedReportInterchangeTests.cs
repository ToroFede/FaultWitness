using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Platform;
using FaultWitness.Rules;

namespace FaultWitness.Windows.Tests;

public sealed class DelayedReportInterchangeTests
{
    private static readonly Guid PrivateId = new("40c5be59-d4ff-4bee-8a80-9ba44767885b");

    [Theory]
    [InlineData("match", 1)]
    [InlineData("fingerprint", 1)]
    [InlineData("weak-fingerprint", 2)]
    [InlineData("integrator", 1)]
    [InlineData("missing", 2)]
    [InlineData("empty", 2)]
    [InlineData("conflict", 2)]
    [InlineData("invalid-alternate", 2)]
    [InlineData("not-guid", 2)]
    [InlineData("different-host", 2)]
    [InlineData("different-exception", 2)]
    public async Task ReimportPreservesDelayedIdentityWithoutPromotingWeakKeys(string scenario, int count)
    {
        var when = DateTimeOffset.UnixEpoch.AddYears(55);
        var primary = new Dictionary<string, string>
        {
            ["Computer"] = "PRIVATE-LAB", ["ReportId"] = PrivateId.ToString(),
            ["AppVersion"] = "1.0.0.0", ["ModuleVersion"] = "2.0.0.0", ["ExceptionCode"] = "80000003"
        };
        var delayed = new Dictionary<string, string>(primary)
        {
            ["ReportIdentifier"] = PrivateId.ToString("B").ToUpperInvariant(), ["EventName"] = "APPCRASH"
        };
        delayed.Remove("ReportId");
        switch (scenario)
        {
            case "fingerprint":
            case "weak-fingerprint":
                primary.Remove("Computer");
                delayed.Remove("Computer");
                if (scenario == "weak-fingerprint") delayed.Remove("ExceptionCode");
                break;
            case "integrator":
                primary["IntegratorReportId"] = primary["ReportId"];
                primary.Remove("ReportId");
                break;
            case "missing": delayed.Remove("ReportIdentifier"); break;
            case "empty": delayed["ReportIdentifier"] = Guid.Empty.ToString(); break;
            case "conflict": delayed["ReportId"] = Guid.NewGuid().ToString(); break;
            case "invalid-alternate": primary["ReportIdentifier"] = Guid.Empty.ToString(); break;
            case "not-guid": primary["ReportId"] = delayed["ReportIdentifier"] = "shared-label"; break;
            case "different-host": delayed["Computer"] = "PRIVATE-LAB-2"; break;
            case "different-exception": delayed["ExceptionCode"] = "C0000005"; break;
        }
        var crash = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", when, "Application",
            "Application Error", 1000, 0, IncidentSeverity.Medium, "Demo.exe", 100, "Demo.dll", null, primary, "sample:crash");
        var wer = crash with { Id = Guid.NewGuid(), TimestampUtc = when.AddHours(3), Provider = "Windows Error Reporting",
            EventId = 1001, Fields = delayed, ProcessId = null, SourceReference = "sample:wer" };
        var analyzer = new IncidentAnalyzer(RuleCatalog.CreateDefault());
        var scan = analyzer.Analyze(new([crash, wer], []), when, wer.TimestampUtc);
        Assert.Equal(count, scan.Incidents.Count);
        var folder = Directory.CreateTempSubdirectory("fw-wer-alias-");
        try
        {
            var json = ReportExporter.ToJson(scan, new(Detailed: true));
            var bundle = ReportExporter.PrepareBundle(scan, new(Detailed: true));
            Assert.Equal(json, ReportExporter.ToJson(scan, new(Detailed: true)));
            foreach (var content in new[] { json, bundle.Summary, bundle.Events })
            {
                Assert.DoesNotContain(PrivateId.ToString(), content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("PRIVATE-LAB", content, StringComparison.OrdinalIgnoreCase);
            }
            var single = Path.Combine(folder.FullName, "sample.json");
            var zip = Path.Combine(folder.FullName, "sample.zip");
            await File.WriteAllTextAsync(single, json);
            await ReportExporter.WriteBundleAsync(zip, bundle, CancellationToken.None);
            Guid? sharedAlias = null;
            foreach (var path in new[] { single, zip })
            {
                var imported = await ReportReader.ImportAsync(path, CancellationToken.None);
                Assert.Empty(imported.Errors);
                var replay = analyzer.Analyze(imported.Batch, when, wer.TimestampUtc);
                Assert.Equal(count, replay.Incidents.Count);
                if (count != 1) continue;
                var incident = Assert.Single(replay.Incidents);
                Assert.Equal(crash.Id, incident.AnchorEvent.Id);
                Assert.Equal(RelationKind.SameReport, Assert.Single(incident.Relations).Kind);
                var alias = Guid.Parse(DiagnosticFacts.ReportId(incident.AnchorEvent));
                Assert.NotEqual(PrivateId, alias);
                sharedAlias ??= alias;
                Assert.Equal(sharedAlias, alias);
                var other = analyzer.Analyze(new([crash with { Id = Guid.NewGuid() }, wer], []), when, wer.TimestampUtc);
                Assert.DoesNotContain(alias.ToString(), ReportExporter.ToJson(other, new(Detailed: true)), StringComparison.OrdinalIgnoreCase);
            }
        }
        finally { folder.Delete(true); }
    }
}
