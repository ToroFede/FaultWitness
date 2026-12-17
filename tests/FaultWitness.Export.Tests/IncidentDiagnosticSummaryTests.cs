using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;

namespace FaultWitness.Export.Tests;

public sealed class IncidentDiagnosticSummaryTests
{
    [Theory]
    [InlineData(DumpAssociation.Confirmed, true)]
    [InlineData(DumpAssociation.SharedCandidate, false)]
    [InlineData(DumpAssociation.Unrelated, false)]
    public void DumpExportsRetainOnlyApprovedMetadata(DumpAssociation association, bool includesException)
    {
        var time = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var record = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", time, "Application",
            "Application Error", 1000, 0, IncidentSeverity.Medium, "Example.exe", null, null, null,
            new Dictionary<string, string>(), "synthetic:event");
        var artifact = new DumpArtifact(Guid.NewGuid(), @"C:\Users\private-profile\private-dump-name.dmp", DumpOrigin.Application);
        var data = new DumpMetadata(time, 0, 41, null, DumpArchitecture.X64, DumpArchitecture.X64,
            new DumpExceptionRecord(0x80000003, 0x1020, 99), [new DumpModule("private-module-name.dll", 0x1000, 0x100, null, 0)],
            true, true, true);
        var baseline = new Incident(Guid.NewGuid(), time, time, IncidentCategory.ApplicationCrash, IncidentSeverity.Medium,
            record, [], [], [record], [], "synthetic");
        var result = new ScanResult([baseline], [], time, time);
        var inspected = baseline with
        {
            DumpArtifacts = [artifact],
            DumpInspections = [new DumpInspection(artifact.Id, DumpFormat.Application, DumpReadStatus.Read, association, data)]
        };
        var updated = result with { Incidents = [inspected] };
        var options = new ExportPrivacyOptions(false, true, true, Detailed: true);
        Assert.Equal(ReportExporter.ToJson(result, options), ReportExporter.ToJson(updated, options));
        foreach (var export in new[] { ReportExporter.ToMarkdown(updated, options), ReportExporter.ToHtml(updated, options) })
        {
            Assert.Equal(includesException, export.Contains("0x80000003", StringComparison.Ordinal));
            Assert.DoesNotContain("0x1020", export, StringComparison.Ordinal);
            Assert.DoesNotContain("private-module-name", export, StringComparison.Ordinal);
            Assert.DoesNotContain("private-dump-name", export, StringComparison.Ordinal);
            Assert.DoesNotContain("private-profile", export, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Projection_OmitsUnavailableFieldsAndRetainsObservationProvenance()
    {
        var timestamp = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var record = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", timestamp, "Application",
            "Application Error", 1000, 0, IncidentSeverity.Medium, "Sample.exe", 41, null, null,
            new Dictionary<string, string>(), "synthetic:record-1");
        var finding = new Finding("application.crash", "test", FindingDisposition.Significant, EvidenceStrength.Moderate,
            "rule.application.crash.observed", "rule.application.crash.interpretation", "rule.application.crash.not_established",
            [], ["action.ApplicationCrash.investigate"], []);
        var incident = new Incident(Guid.NewGuid(), timestamp, timestamp, IncidentCategory.ApplicationCrash,
            IncidentSeverity.Medium, record, [new(EvidenceKind.Positive, "EventLog.Application", "evidence.recorded", "synthetic", record)],
            [finding], [record], [], "synthetic-signature");
        var result = new ScanResult([incident], [], timestamp, timestamp);
        var language = new LocalizationService();

        var projection = IncidentDiagnosticSummary.Build(incident, result.Coverage, language);
        Assert.Contains(projection.EssentialFacts, item => item.Value == "Sample.exe");
        Assert.DoesNotContain(projection.EssentialFacts, item => item.Label == language.Get("DetailExceptionCode"));
        Assert.Contains(projection.TechnicalFacts, item => item.Label == language.Get("DetailProcessId") && item.Value == "41");
        Assert.DoesNotContain(projection.TechnicalFacts, item => item.Label == language.Get("DetailApplicationVersion"));
        Assert.DoesNotContain(projection.TechnicalFacts, item => item.Label == language.Get("DetailFaultOffset"));
        Assert.True(projection.HasNoCoverage);
        Assert.Contains(projection.CoverageLimitations, item => item == language.Get("CoverageNotChecked"));
        var source = Assert.Single(projection.Sources);
        Assert.Contains("1000", source.Heading, StringComparison.Ordinal);
        Assert.Contains("synthetic:record-1", source.Details, StringComparison.Ordinal);

        var markdown = ReportExporter.ToMarkdown(result, new ExportPrivacyOptions(Detailed: true), language);
        Assert.Contains("Sample.exe", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(language.Get("DetailExceptionCode") + ":", markdown, StringComparison.Ordinal);
        Assert.Contains(language.Get("CoverageNotChecked"), markdown, StringComparison.Ordinal);
        Assert.Contains("synthetic:record-1", markdown, StringComparison.Ordinal);
    }
}
