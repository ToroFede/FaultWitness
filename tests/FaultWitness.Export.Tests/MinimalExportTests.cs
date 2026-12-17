using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export.Tests;

public sealed class MinimalExportTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 11, 16, 20, 14, 33, TimeSpan.Zero);

    [Fact]
    public async Task OrdinaryCopyAndAllFilesShareOnlyDiagnosticFacts()
    {
        var scan = PrivateScan();
        var incident = Assert.Single(scan.Incidents);
        Assert.Equal(43, incident.RelatedChanges.Count);
        var text = new LocalizationService();
        var markdown = ReportExporter.ToMarkdown(scan, new());
        var json = ReportExporter.ToJson(scan, new());
        var bundle = ReportExporter.PrepareBundle(scan, new());
        Assert.Equal(markdown, ReportExporter.ToSupportMarkdown(scan, text, false, "CANARY-version", "CANARY-rules"));
        Assert.Equal(markdown, bundle.Summary);
        Assert.Equal(json, bundle.Events);
        var html = ReportExporter.ToHtml(scan, new());
        Assert.Contains(WebUtility.HtmlEncode(markdown), html, StringComparison.Ordinal);

        using var root = JsonDocument.Parse(json);
        Assert.Equal("FaultWitness.Summary.v1", root.RootElement.GetProperty("ReportType").GetString());
        var item = Assert.Single(root.RootElement.GetProperty("Incidents").EnumerateArray());
        Assert.False(item.TryGetProperty("Events", out _));
        Assert.False(item.TryGetProperty("Changes", out _));
        Assert.False(item.TryGetProperty("Id", out _));
        Assert.Contains(text.Get("DiagnosticExceptionAccessViolation"), markdown, StringComparison.Ordinal);
        Assert.Contains(text.Get("rule.application.crash.not_established"), markdown, StringComparison.Ordinal);
        Assert.Contains(text.Get("DxReviewNextRun"), markdown, StringComparison.Ordinal);

        var directory = Directory.CreateTempSubdirectory("fw-minimal-");
        try
        {
            var path = Path.Combine(directory.FullName, "summary.zip");
            await ReportExporter.CreateSupportBundleAsync(path, scan, new(), CancellationToken.None);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(2, zip.Entries.Count);
            foreach (var entry in zip.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                var content = await reader.ReadToEndAsync(CancellationToken.None);
                Assert.Equal(entry.Name == "events.json" ? json : markdown, content);
                Assert.Equal(1980, entry.LastWriteTime.Year);
                VerifyMinimal(content);
            }
        }
        finally { directory.Delete(true); }

        VerifyMinimal(html);
        // Changing private input, raw flags or change history cannot alter the projection.
        var smaller = scan with
        {
            Incidents = [incident with { Id = Guid.NewGuid(), RelatedChanges = [], ChangeContext = null, Signature = "different" }],
            Coverage = [scan.Coverage[0]], StartedUtc = Stamp.AddDays(-90), FinishedUtc = Stamp.AddDays(1)
        };
        var flags = new ExportPrivacyOptions(RedactPersonalData: false, IncludeRawXml: true, IncludeDumps: true);
        Assert.Equal(markdown, ReportExporter.ToMarkdown(smaller, flags));
        Assert.Equal(json, ReportExporter.ToJson(smaller, flags));
    }

    [Fact]
    public void UnknownRuleKeysAndFreeTextCannotPassAsAssessments()
    {
        var scan = PrivateScan();
        var original = Assert.Single(scan.Incidents);
        var incident = original with { Category = IncidentCategory.Service, Findings = [original.Findings[1]] };
        var report = scan with { Incidents = [incident] };
        var selected = IncidentDifferential.Evaluate(incident, report, new LocalizationService()) with
        {
            ComparisonPeer = original, ConclusionKey = "CANARY-key", PriorityCheck = "CANARY-check",
            CheckRationale = "CANARY-rationale", CheckResult = "CANARY-result"
        };
        var bundle = ReportExporter.PrepareBundle(report, new(), selectedAssessment: selected);
        foreach (var output in new[] { ReportExporter.ToMarkdown(report, new()), bundle.Summary, bundle.Events })
            Assert.DoesNotContain("CANARY", output, StringComparison.OrdinalIgnoreCase);
    }

    private static void VerifyMinimal(string output)
    {
        Assert.Contains("0xC0000005", output, StringComparison.Ordinal);
        Assert.Contains("#1000", output, StringComparison.Ordinal);
        Assert.DoesNotContain(RuntimeInformation.OSDescription, output, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?i)\b(?:[a-f0-9]{32,}|[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12})\b", output);
        foreach (var forbidden in new[] { "CANARY", "2026", "20:14", "97.36.541.88", "192.168.9.9", "ref-",
                     "record:", "RawXml", "SourceReference", "ProcessId", "AppPath", "OriginalRecordId", "9135257" })
            Assert.DoesNotContain(forbidden, output, StringComparison.OrdinalIgnoreCase);
    }

    private static ScanResult PrivateScan()
    {
        var fields = new Dictionary<string, string>
        {
            ["Computer"] = "CANARY-host", ["ComputerName"] = "CANARY-host", ["ReportId"] = Guid.NewGuid().ToString(),
            ["AppPath"] = @"C:\Users\CANARY\work\CANARY-test.exe", ["ModuleVersion"] = "97.36.541.88",
            ["AppVersion"] = "97.36.541.88", ["OriginalRecordId"] = "9135257", ["ExceptionCode"] = "0xC0000005",
            ["CANARY-secret"] = "192.168.9.9", ["DeviceInstanceId"] = "CANARY-device"
        };
        var source = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", Stamp,
            "CANARY-channel", "CANARY-provider", 1000, 7, IncidentSeverity.Medium,
            "CANARY-app.exe", 9135257, "CANARY.dll", "CANARY-device", fields, "/Users/CANARY/file", "<CANARY/>");
        var finding = new Finding("application.crash", "CANARY", FindingDisposition.Significant, EvidenceStrength.Moderate,
            "rule.application.crash.observed", "rule.application.crash.interpretation", "rule.application.crash.not_established",
            ["CANARY"], ["CANARY"], ["CANARY"]);
        var unknown = finding with { ObservedKey = "CANARY", InterpretationKey = "CANARY", NotEstablishedKey = "CANARY" };
        var coverage = new SourceCoverage(SourceType.EventLog, CoverageState.Partial, Stamp, Stamp, "CANARY", "CANARY");
        var changes = Enumerable.Range(1, 43).Select(index => new RelatedSystemChange(
            new($"CANARY-{index}", "Windows", Stamp.AddDays(-index), ChangeCategory.DriverInstalled, "CANARY",
                $"CANARY printer {index}", ChangeSubsystem.Printer, "CANARY", "97.36.541.88", "CANARY", "CANARY"),
            ContextualRelevance.Low, ChangeTiming.Before, TimeSpan.FromDays(-index), "CANARY")).ToArray();
        var incident = new Incident(Guid.NewGuid(), Stamp, Stamp, IncidentCategory.ApplicationCrash, IncidentSeverity.Medium,
            source, [new(EvidenceKind.Unknown, "Wer.CANARY", "CANARY", "CANARY", source, "CANARY")], [finding, unknown],
            [source, source with { Id = Guid.NewGuid(), SourceType = SourceType.Inventory }], changes, "CANARY-signature")
        {
            ChangeContext = new(Stamp, FirstObservationBasis.RetainedHistory, true, [coverage]) { TotalChangeCount = 43 },
            Relations = [new(Guid.NewGuid(), source.Id, RelationKind.Precedes)]
        };
        return new([incident], [coverage, coverage with { SourceType = SourceType.Inventory },
            coverage with { SourceType = SourceType.ChangeHistory }], Stamp, Stamp);
    }
}
