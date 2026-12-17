using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;
using FaultWitness.Platform.Windows;
using FaultWitness.Rules;
using System.Text.Json;

namespace FaultWitness.Windows.Tests;

public sealed class ImportedHostIsolationTests
{
    private static NormalizedEvent Sample(string computer, bool exhaustion, int seconds)
    {
        var channel = exhaustion ? "System" : "Application";
        var provider = exhaustion ? "Microsoft-Windows-Resource-Exhaustion-Detector" : "Application Error";
        var id = exhaustion ? 2004 : 1000;
        var xml = $"""
            <Event><System><Provider Name="{provider}"/><Channel>{channel}</Channel><EventID>{id}</EventID>
            <Computer>{System.Security.SecurityElement.Escape(computer)}</Computer><TimeCreated SystemTime="2026-01-01T10:00:{seconds:D2}Z"/>
            <EventRecordID>{seconds}</EventRecordID><Level>2</Level></System>
            <EventData><Data Name="AppName">Sample.exe</Data><Data Name="ModuleName">sample.dll</Data>
            <Data Name="ExceptionCode">c0000005</Data></EventData></Event>
            """;
        return WindowsDiagnosticsProvider.NormalizeXml(xml, SourceType.Imported, "import:sample.evtx:" + seconds);
    }

    private static NormalizedEvent WithHost(string computer, bool exhaustion, int seconds)
    {
        var source = Sample(computer, exhaustion, seconds);
        return source with { Fields = new Dictionary<string, string>(source.Fields) { ["Computer"] = computer } };
    }

    private static ScanResult Analyze(NormalizedEvent a, NormalizedEvent b) =>
        new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new([a, b],
            [new(SourceType.Imported, CoverageState.Partial, a.TimestampUtc, b.TimestampUtc, "coverage.import_sample")]),
            a.TimestampUtc, b.TimestampUtc);

    [Fact]
    public void EvtxSystemComputerIsRetainedForOriginChecks()
    {
        var a = Sample("LAB-A", false, 1);
        var b = Sample("LAB-B", false, 1);
        Assert.NotEqual(a.Field("Computer"), b.Field("Computer"));
    }

    [Fact]
    public void OverlappingEvtxExportsDoNotInventASecondCrash()
    {
        var a = Sample("LAB-A", false, 1);
        var b = Sample("LAB-A", false, 1) with { SourceReference = "import:copy.evtx:1" };
        Assert.Single(Analyze(a, b).Incidents);
    }

    [Fact]
    public void ExhaustionOnOneHostDoesNotExplainCrashOnAnother()
    {
        var result = Analyze(WithHost("LAB-A", true, 1), WithHost("LAB-B", false, 10));
        Assert.DoesNotContain(result.Incidents.SelectMany(i => i.Findings),
            f => f.RuleId == "resources.exhaustion_with_hang_or_crash");
    }

    [Fact]
    public void OneCrashPerHostIsNotARepeatedCrash()
    {
        var result = Analyze(WithHost("LAB-A", false, 1), WithHost("LAB-B", false, 10));
        Assert.DoesNotContain(result.Incidents.SelectMany(i => i.Findings),
            f => f.RuleId == "application.repeated_signature");
        Assert.Empty(result.Patterns);
    }

    [Theory]
    [InlineData("LAB-B", false)]
    [InlineData("unknown", false)]
    [InlineData("<redacted>", false)]
    [InlineData("", false)]
    [InlineData("lab-a", true)]
    public void SharingPreservesHostBoundariesAndComparisonEligibility(string secondHost, bool comparable)
    {
        var first = WithHost("LAB-A", false, 1);
        var second = WithHost(secondHost, false, 10);
        var fields = new Dictionary<string, string>(second.Fields) { ["MachineName"] = secondHost };
        fields.Remove("Computer");
        var result = Analyze(first, second with { Fields = fields });
        var bundle = ReportExporter.PrepareBundle(result, new(Detailed: true));
        var report = ReportExporter.ToJson(result, new(Detailed: true));
        foreach (var content in new[] { report, bundle.Events, bundle.Summary })
        {
            Assert.DoesNotContain("LAB-A", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("LAB-B", content, StringComparison.OrdinalIgnoreCase);
        }
        var records = JsonSerializer.Deserialize<NormalizedEvent[]>(bundle.Events)!;
        using var document = JsonDocument.Parse(report);
        var observations = document.RootElement.GetProperty("Incidents").EnumerateArray()
            .Select(i => i.GetProperty("Events")[0].Deserialize<NormalizedEvent>()!).ToArray();
        foreach (var scan in new[] { result, Analyze(records[0], records[1]), Analyze(observations[0], observations[1]) })
        {
            Assert.Equal(comparable, scan.Patterns.Count == 1);
            Assert.Equal(comparable, IncidentDifferential.Evaluate(scan.Incidents[0], scan, new LocalizationService()).ComparisonPeer != null);
        }
    }
}
