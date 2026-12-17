using FaultWitness.Core;

namespace FaultWitness.Rules.Tests;

public sealed class DelayedReportIdentityTests
{
    private static readonly DateTimeOffset When = new(2026, 11, 10, 20, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DelayedReportUsesTheOriginalCrashTimeAndDoesNotImportLaterContext(bool knownMachine)
    {
        var crash = Crash(1, KnownId(100), When, knownMachine ? "Test-PC" : null);
        var report = Report(crash, 2, When.AddHours(3), knownMachine ? "test-pc" : null);
        // Resource exhaustion near report delivery is not context for the original crash.
        var lateContext = crash with
        {
            Id = KnownId(3), TimestampUtc = report.TimestampUtc.AddSeconds(-20), Channel = "System",
            Provider = "Microsoft-Windows-Resource-Exhaustion-Detector", EventId = 2004,
            SourceReference = "synthetic:late-resource", Fields = new Dictionary<string, string>()
        };

        var result = Analyze([report, lateContext, crash]);

        var incident = Assert.Single(result.Incidents, item => item.Category == IncidentCategory.ApplicationCrash);
        Assert.Equal(When, incident.StartTimeUtc);
        Assert.Equal(crash.Id, incident.AnchorEvent.Id);
        Assert.Equal(new[] { crash.Id, report.Id }, incident.SourceEvents.Select(item => item.Id));
        Assert.Equal(new EventRelation(report.Id, crash.Id, RelationKind.SameReport), Assert.Single(incident.Relations));
        Assert.Contains(incident.Findings, finding => finding.RuleId == "application.crash_with_wer");
        Assert.DoesNotContain(incident.Findings, finding => finding.RuleId == "application.repeated_signature");
        Assert.Empty(result.Patterns);
    }

    [Theory]
    [InlineData("different-machine")]
    [InlineData("different-executable")]
    [InlineData("different-application-path")]
    [InlineData("different-exception")]
    [InlineData("different-guid")]
    [InlineData("missing-guid")]
    [InlineData("empty-guid")]
    [InlineData("ambiguous-alias")]
    [InlineData("missing-fingerprint")]
    [InlineData("file-write-time")]
    [InlineData("report-before-crash")]
    public void WeakOrConflictingDelayedIdentityKeepsObservationsSeparate(string conflict)
    {
        var machine = conflict == "missing-fingerprint" ? null : "synth-a";
        var crash = Crash(1, KnownId(100), When, machine);
        var report = Report(crash, 2, When.AddHours(3), machine);
        var fields = new Dictionary<string, string>(report.Fields);
        switch (conflict)
        {
            case "different-machine": fields["ComputerName"] = "synth-b"; break;
            case "different-executable": report = report with { Process = "Other.exe" }; break;
            case "different-application-path": fields["AppPath"] = @"C:\OtherProgram\Example.exe"; break;
            case "different-exception": fields["ExceptionCode"] = "c0000005"; break;
            case "different-guid": fields["ReportIdentifier"] = KnownId(101).ToString(); break;
            case "missing-guid": fields.Remove("ReportIdentifier"); break;
            case "empty-guid": fields["ReportIdentifier"] = Guid.Empty.ToString(); break;
            case "ambiguous-alias": fields["ReportId"] = KnownId(101).ToString(); break;
            case "missing-fingerprint": fields.Remove("ExceptionCode"); break;
            case "file-write-time": fields["TimestampBasis"] = "FileWriteTime"; break;
            case "report-before-crash": report = report with { TimestampUtc = When.AddHours(-3) }; break;
        }
        report = report with { Fields = fields };

        var result = Analyze([crash, report]);

        Assert.Equal(2, result.Incidents.Count);
        Assert.All(result.Incidents, item =>
        {
            Assert.Single(item.SourceEvents);
            Assert.Empty(item.Relations);
        });
    }

    [Fact]
    public void ReportWithTwoCompatibleOriginalCrashesRemainsUnassigned()
    {
        var first = Crash(1, KnownId(100), When, "synth-pc");
        var second = Crash(2, KnownId(100), When.AddMinutes(40), "synth-pc");
        var report = Report(first, 3, When.AddHours(3), "synth-pc");

        var result = Analyze([first, second, report]);

        Assert.Equal(2, result.Incidents.Count);
        Assert.Empty(result.Patterns);
        Assert.All(result.Incidents, item =>
        {
            Assert.DoesNotContain(item.Findings, finding => finding.RuleId == "application.repeated_signature");
            Assert.Single(item.SourceEvents);
            Assert.Equal(1, item.UnassignedReportCount);
            Assert.DoesNotContain(item.SourceEvents, source => source.Id == report.Id);
        });
    }

    [Fact]
    public void ReusedGuidCannotBridgeMachineScopesThroughARecordMissingScope()
    {
        var first = Crash(1, KnownId(100), When, "synth-a");
        var second = Crash(2, KnownId(100), When.AddMinutes(40), "synth-b");
        var ambiguous = Report(first, 3, When.AddHours(3), null);
        var scoped = Report(second, 4, When.AddHours(5), "synth-b");

        var result = Analyze([first, second, ambiguous, scoped]);

        Assert.Equal(2, result.Incidents.Count);
        var firstResult = Assert.Single(result.Incidents, item => item.AnchorEvent.Id == first.Id);
        Assert.Single(firstResult.SourceEvents);
        var secondResult = Assert.Single(result.Incidents, item => item.AnchorEvent.Id == second.Id);
        Assert.Equal(new[] { second.Id, scoped.Id }, secondResult.SourceEvents.Select(item => item.Id));
        Assert.All(result.Incidents, item => Assert.Equal(1, item.UnassignedReportCount));
    }

    [Fact]
    public void SamePartialWerSignatureCannotTransferRecurrenceToDifferentCrashAnchors()
    {
        var first = Crash(1, KnownId(100), When, "synth-a");
        var second = Crash(2, KnownId(101), When.AddMinutes(40), "synth-a");
        second = second with { Fields = new Dictionary<string, string>(second.Fields) { ["ExceptionCode"] = "0xC000041D" } };
        NormalizedEvent PartialWer(NormalizedEvent crash, int id)
        {
            var report = Report(crash, id, crash.TimestampUtc.AddSeconds(3), "synth-a");
            var fields = new Dictionary<string, string>(report.Fields);
            fields.Remove("ExceptionCode");
            return report with { Fields = fields };
        }

        var scan = Analyze([first, PartialWer(first, 3), second, PartialWer(second, 4)]);
        Assert.Equal(2, scan.Incidents.Count);
        Assert.Empty(scan.Patterns);
        Assert.All(scan.Incidents, incident =>
        {
            Assert.Equal(2, incident.SourceEvents.Count);
            Assert.DoesNotContain(incident.Findings, finding => finding.RuleId == "application.repeated_signature");
        });
    }

    [Fact]
    public void DerivedRecordAndLateWerDoNotCountAsAdditionalCrashes()
    {
        var crash = Crash(1, KnownId(100), When, "synth-a");
        var mirror = crash with
        {
            Id = KnownId(2), SourceType = SourceType.Reliability, Channel = "Reliability",
            TimestampUtc = When.AddSeconds(1), SourceReference = "synthetic:derived",
            Fields = new Dictionary<string, string>(crash.Fields) { ["OriginalChannel"] = "Application" }
        };
        var report = Report(crash, 3, When.AddHours(3), "synth-a");
        var scan = Analyze([report, mirror, crash]);
        var single = Assert.Single(scan.Incidents);
        Assert.Empty(scan.Patterns);
        Assert.DoesNotContain(single.Findings, finding => finding.RuleId == "application.repeated_signature");
        Assert.Equal([RelationKind.DerivedFrom, RelationKind.SameReport], single.Relations.Select(r => r.Kind));

        var later = Crash(4, KnownId(101), When.AddHours(5), "synth-a");
        later = later with { Fields = new Dictionary<string, string>(later.Fields) { ["ExceptionCode"] = "80000003" } };
        var pair = Analyze([report, mirror, later, crash]);
        Assert.Equal(2, Assert.Single(pair.Patterns).IncidentIds.Count);
        Assert.All(pair.Incidents, incident =>
            Assert.Single(incident.Findings, finding => finding.RuleId == "application.repeated_signature"));

        var otherHost = Analyze([crash, Crash(5, KnownId(102), When.AddHours(1), "synth-b")]);
        Assert.Empty(otherHost.Patterns);
        Assert.DoesNotContain(otherHost.Incidents.SelectMany(i => i.Findings), f => f.RuleId == "application.repeated_signature");
    }

    [Fact]
    public void DistinctReportIdsMatchOnlyTheirOwnOccurrenceAtVolume()
    {
        const int reportCount = 256;
        var pairs = Enumerable.Range(1, reportCount).Select(index =>
        {
            var crash = Crash(index, KnownId(1000 + index), When.AddSeconds(index), "synth-pc");
            return (Crash: crash, Report: Report(crash, 2000 + index, crash.TimestampUtc.AddHours(8), "synth-pc"));
        }).ToArray();

        var result = Analyze(pairs.SelectMany(pair => new[] { pair.Crash, pair.Report }).Reverse());

        Assert.Equal(reportCount, result.Incidents.Count);
        var perCrash = result.Incidents.ToDictionary(incident => incident.AnchorEvent.Id);
        Assert.All(pairs, pair =>
        {
            var incident = perCrash[pair.Crash.Id];
            Assert.Equal(new[] { pair.Crash.Id, pair.Report.Id }, incident.SourceEvents.Select(item => item.Id));
            Assert.Equal(0, incident.UnassignedReportCount);
        });
    }

    private static ScanResult Analyze(IEnumerable<NormalizedEvent> events) =>
        new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(new EventBatch(events, []), When.AddHours(-4), When.AddHours(12));

    private static Guid KnownId(int number) => new(number, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    private static NormalizedEvent Crash(int id, Guid reportId, DateTimeOffset time, string? machine)
    {
        var fields = new Dictionary<string, string>
        {
            ["ReportId"] = reportId.ToString(), ["AppVersion"] = "1.0.0.0", ["ModuleVersion"] = "2.0.0.0",
            ["ExceptionCode"] = "0x80000003", ["AppPath"] = @"C:\Synthetic\Example.exe"
        };
        if (machine is not null) fields["Computer"] = machine;
        return new(KnownId(id), SourceType.EventLog, "Windows", time, "Application", "Application Error", 1000, 0,
            IncidentSeverity.Medium, "Example.exe", 1000 + id, "Example.dll", null, fields, "synthetic:crash-" + id);
    }

    private static NormalizedEvent Report(NormalizedEvent crash, int id, DateTimeOffset time, string? machine)
    {
        var fields = new Dictionary<string, string>(crash.Fields)
        {
            ["ReportIdentifier"] = crash.Field("ReportId").ToUpperInvariant(),
            ["EventName"] = "APPCRASH",
            ["ExceptionCode"] = "80000003"
        };
        fields.Remove("Computer");
        fields.Remove("ReportId");
        if (machine is not null) fields["ComputerName"] = machine;
        return new(KnownId(id), SourceType.EventLog, "Windows", time, "Application", "Windows Error Reporting", 1001, 0,
            IncidentSeverity.Medium, crash.Process, null, crash.Module, null, fields, "synthetic:wer-" + id);
    }
}
