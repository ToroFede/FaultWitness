using FaultWitness.Core;
using FaultWitness.Export;

namespace FaultWitness.Export.Tests;

public sealed class ReportExporterTests
{
    [Fact]
    public void JsonRedactsProfilePathsAndIpAddressesActuallyPresentInInput()
    {
        var scan = Scan(@"C:\Users\private\file.dmp 192.168.1.5");
        var unredacted = ReportExporter.ToJson(scan, new ExportPrivacyOptions(RedactPersonalData: false, Detailed: true));
        Assert.Contains("private", unredacted, StringComparison.Ordinal);
        Assert.Contains("192.168.1.5", unredacted, StringComparison.Ordinal);
        var report = ReportExporter.ToJson(scan, new ExportPrivacyOptions(Detailed: true));
        Assert.DoesNotContain("private", report, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("192.168.1.5", report, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonExportIsMachineReadable() => Assert.Contains("Incidents", ReportExporter.ToJson(Scan("reference"), new ExportPrivacyOptions()));

    [Fact]
    public void MarkdownAndHtmlPreserveVersionFactsWhileRedactingIpAddresses()
    {
        var scan = Scan("192.168.1.5", new Dictionary<string, string>
        {
            ["AppVersion"] = "1.0.0.0",
            ["ModuleVersion"] = "2.3.4.5"
        });
        var privacy = new ExportPrivacyOptions(Detailed: true);

        var markdown = ReportExporter.ToMarkdown(scan, privacy);
        Assert.Contains("Application version: 1.0.0.0", markdown, StringComparison.Ordinal);
        Assert.Contains("Module version: 2.3.4.5", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("192.168.1.5", markdown, StringComparison.Ordinal);
        Assert.Contains("<redacted-ip>", markdown, StringComparison.Ordinal);

        var html = ReportExporter.ToHtml(scan, privacy);
        Assert.Contains("Application version: 1.0.0.0", html, StringComparison.Ordinal);
        Assert.Contains("Module version: 2.3.4.5", html, StringComparison.Ordinal);
        Assert.DoesNotContain("192.168.1.5", html, StringComparison.Ordinal);
        Assert.Contains("&lt;redacted-ip&gt;", html, StringComparison.Ordinal);
    }

    private static ScanResult Scan(string reference, IReadOnlyDictionary<string, string>? fields = null)
    {
        var eventRecord = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", DateTimeOffset.UtcNow, "System", "Test", 1, null, IncidentSeverity.Low, null, null, null, null, fields ?? new Dictionary<string, string>(), reference);
        var incident = new Incident(Guid.NewGuid(), eventRecord.TimestampUtc, eventRecord.TimestampUtc, IncidentCategory.Power, IncidentSeverity.Low, eventRecord, [], [], [eventRecord], [], "test");
        return new ScanResult([incident], [], eventRecord.TimestampUtc, eventRecord.TimestampUtc);
    }
}
