using System.IO.Compression;
using System.Text.Json;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export.Tests;

public sealed class RedactionBoundaryTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 11, 16, 20, 14, 33, TimeSpan.Zero);

    [Fact]
    public async Task PrivateValuesAreAbsentAcrossNestedModelsAndBundleEntries()
    {
        const string privateId = "62df19a5-4db4-478e-9f38-19dd4ab81161";
        var fields = new Dictionary<string, string>
        {
            ["ReportIdentifier"] = privateId,
            ["AppVersion"] = "1.0.0.0",
            ["FaultingModuleVersion"] = "2.3.4.5",
            ["AppPath"] = @"E:\projects\CANARY secret folder\secret.exe",
            ["FaultingModuleName"] = "/Users/CANARY/Documents/CANARY.dylib",
            ["Computer"] = "CANARY",
            ["UserName"] = "CANARY",
            ["Message"] = """{"nested":{"account":"CANARY"}}""",
            ["CANARY-field"] = "unused",
            ["P2"] = "192.168.11.27",
            ["DeviceInstanceId"] = @"USB\CANARY",
            ["ExceptionCode"] = "0xC0000005"
        };
        var scan = Sample(fields);
        var evt = scan.Incidents[0].AnchorEvent;
        var coverage = new SourceCoverage(SourceType.EventLog, CoverageState.Partial, Stamp, Stamp,
            "token=CANARY", "/Users/CANARY/Documents/trace");
        var finding = new Finding("secret=CANARY", "1", FindingDisposition.Significant, EvidenceStrength.Moderate,
            "rule.application.crash.observed", "rule.application.crash.interpretation", "rule.application.crash.not_established",
            ["hostname=CANARY"], [], ["/home/CANARY/private"]);
        var change = new SystemChange("change", "Windows", Stamp, ChangeCategory.DriverInstalled,
            "ChangeSourceSetupApi", "Driver", ChangeSubsystem.Display, "1.0.0.0", "6.7.8.9", "Vendor",
            "source:/Volumes/CANARY/report") { UpdateIdentity = privateId };
        var incident = scan.Incidents[0] with
        {
            Findings = [finding],
            Evidence = [new(EvidenceKind.Unknown, "EventLog./Users/CANARY/report", "evidence.source.unknown", "unused", evt, "token=CANARY")],
            ChangeContext = new ChangeHistoryContext(Stamp, FirstObservationBasis.CurrentScan, false, [coverage]),
            RelatedChanges = [new(change, ContextualRelevance.High, ChangeTiming.After, TimeSpan.Zero, "account=CANARY")]
        };
        scan = scan with { Incidents = [incident], Coverage = [coverage] };
        var privacy = new ExportPrivacyOptions(IncludeRawXml: true, Detailed: true);
        var json = ReportExporter.ToJson(scan, privacy);
        var markdown = ReportExporter.ToMarkdown(scan, privacy);
        var outputs = new List<string> { json, markdown, ReportExporter.ToHtml(scan, privacy),
            ReportExporter.ToSupportMarkdown(scan, new LocalizationService(), true, "1.0.0.0", "1.0.0", privacy: privacy) };
        var folder = Directory.CreateTempSubdirectory("fw-export-boundary-");
        try
        {
            var path = Path.Combine(folder.FullName, "safe.zip");
            await ReportExporter.CreateSupportBundleAsync(path, scan, privacy, CancellationToken.None);
            using var archive = ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                outputs.Add(entry.FullName + await reader.ReadToEndAsync(CancellationToken.None));
            }
        }
        finally { folder.Delete(true); }

        Assert.All(outputs, output =>
        {
            Assert.DoesNotContain("CANARY", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(privateId, output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("192.168.11.27", output, StringComparison.Ordinal);
            Assert.DoesNotContain("FWVERSION", output, StringComparison.Ordinal);
            Assert.Contains("1.0.0.0", output, StringComparison.Ordinal);
            Assert.Contains("2.3.4.5", output, StringComparison.Ordinal);
            Assert.Contains("20:14:33", output, StringComparison.Ordinal);
        });
        Assert.Contains("6.7.8.9", markdown, StringComparison.Ordinal);
        Assert.Contains("6.7.8.9", json, StringComparison.Ordinal);
        Assert.Equal(json, ReportExporter.ToJson(scan, privacy));
        using var root = JsonDocument.Parse(json);
        var source = root.RootElement.GetProperty("Incidents")[0].GetProperty("Events")[0];
        Assert.Equal(evt.Id, source.GetProperty("Id").GetGuid());
        Assert.Equal(JsonValueKind.Null, source.GetProperty("RawXml").ValueKind);
        Assert.Equal("<redacted>", source.GetProperty("Fields").GetProperty("UserName").GetString());
    }

    [Theory]
    [InlineData(@"\\server\CANARY\dump.dmp")]
    [InlineData("/tmp/CANARY private/debug")]
    [InlineData("import:CANARY.evtx:12")]
    [InlineData("CANARY@host.invalid")]
    [InlineData("![picture](https://CANARY.invalid/a)")]
    [InlineData("<img src='//CANARY.invalid/secret'>")]
    [InlineData(@"C:\other\CANARY\cache")]
    public void DangerousSourceReferencesAreNotRendered(string reference)
    {
        var scan = Sample(new Dictionary<string, string>(), reference);
        var markdown = ReportExporter.ToMarkdown(scan, new(Detailed: true));
        Assert.DoesNotContain("CANARY", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("![", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", markdown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2001:db8::1")]
    [InlineData("::1")]
    [InlineData("fe80::a:b:c:d%7")]
    [InlineData("00:11:22:33:44:55")]
    [InlineData("S-1-5-21-1938-111-222-333")]
    public void AddressesAndIdentifiersDoNotBreakTimeOrCoverageLabels(string address)
    {
        var scan = Sample(new Dictionary<string, string>(), address);
        var report = ReportExporter.ToMarkdown(scan, new(Detailed: true));
        Assert.DoesNotContain(address, report, StringComparison.Ordinal);
        Assert.Contains(Stamp.ToString("O"), report, StringComparison.Ordinal);
    }

    [Fact]
    public void RawTextCannotActivateRemoteResourcesEvenWithoutRedaction()
    {
        var scan = Sample(new Dictionary<string, string>(), "![x](https://bad.invalid/) <img\nsrc='//bad.invalid/x'>");
        foreach (var output in new[] { ReportExporter.ToMarkdown(scan, new(false, Detailed: true)), ReportExporter.ToHtml(scan, new(false, Detailed: true)) })
        {
            Assert.DoesNotContain("bad.invalid", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<img", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("![", output, StringComparison.Ordinal);
        }
    }

    private static ScanResult Sample(IReadOnlyDictionary<string, string> fields, string reference = "import:CANARY.wer")
    {
        var row = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", Stamp, "Application",
            "Application Error", 1000, null, IncidentSeverity.Medium, "Draw.exe", 7, "Engine.dll",
            "CANARY", fields, reference, "<CANARY/>");
        return new([new(Guid.NewGuid(), Stamp, Stamp, IncidentCategory.ApplicationCrash,
            IncidentSeverity.Medium, row, [], [], [row], [], "CANARY")], [], Stamp, Stamp);
    }
}
