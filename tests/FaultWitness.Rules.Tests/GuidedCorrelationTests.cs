using FaultWitness.Core;

namespace FaultWitness.Rules.Tests;

public sealed class GuidedCorrelationTests
{
    [Fact]
    public void EventLogAndReportFileShareIdentityWithoutIncreasingStrength()
    {
        var fixture = DiagnosticFixture.Load("application_crash_with_wer_and_reliability");
        var mirror = fixture.Events[1];
        fixture.Events.Add(mirror with
        {
            Id = Guid.NewGuid(), SourceType = SourceType.Wer, SourceReference = "synthetic:Report.wer",
            Fields = Fields(mirror, "TimestampBasis", "FileWriteTime")
        });
        var incident = Assert.Single(fixture.Analyze().Incidents);
        Assert.Equal(4, incident.SourceEvents.Count);
        Assert.Equal(EvidenceStrength.Moderate, incident.EvidenceStrength);
        Assert.Single(incident.Evidence.Where(item => item.Kind == EvidenceKind.Positive).Select(item => item.ObservationId).Distinct());
    }

    [Fact]
    public void TwoNearbyCrashesDoNotShareAnAmbiguousReportOrDump()
    {
        var fixture = DiagnosticFixture.Load("application_crash_with_wer_and_reliability");
        fixture.Events.RemoveAt(2);
        var crash = fixture.Events[0];
        var report = fixture.Events[1];
        fixture.Events[1] = report with { Fields = Fields(report, "ReportId", "") };
        fixture.Events.Add(crash with
        {
            Id = Guid.NewGuid(), TimestampUtc = crash.TimestampUtc.AddSeconds(2), ProcessId = 101,
            SourceReference = "synthetic:second-crash", Fields = Fields(crash, "ReportId", "report-b")
        });
        fixture.Events.Add(crash with
        {
            Id = Guid.NewGuid(), SourceType = SourceType.CrashArtifact, TimestampUtc = crash.TimestampUtc.AddSeconds(3),
            Provider = "CrashArtifact", Channel = null, EventId = 0, Process = null, ProcessId = null,
            SourceReference = "synthetic:Example.exe.dmp", Fields = new Dictionary<string, string> { ["FileName"] = "Example.exe.dmp" }
        });
        var reboot = DiagnosticFixture.Load("kernel41_only").Events[0];
        fixture.Events.Add(reboot with { TimestampUtc = crash.TimestampUtc.AddSeconds(2) });

        var result = fixture.Analyze();
        Assert.Contains(result.Incidents, item => item.Category == IncidentCategory.Power);
        var applications = result.Incidents.Where(item => item.Category == IncidentCategory.ApplicationCrash).ToArray();
        Assert.Equal(2, applications.Length);
        Assert.All(applications, item =>
        {
            Assert.Single(item.SourceEvents);
            Assert.Equal(1, item.ArtifactCandidateCount);
            Assert.True(Assert.Single(item.DumpArtifacts).IsShared);
            Assert.Equal(1, item.UnassignedReportCount);
            Assert.DoesNotContain(item.SourceEvents, source => source.SourceType == SourceType.CrashArtifact);
        });
    }

    [Theory]
    [InlineData("ReportId", "different-report")]
    [InlineData("AppVersion", "9.8.7.6")]
    [InlineData("ProcessCreationTime", "222")]
    [InlineData("TimestampBasis", "FileWriteTime")]
    public void ConflictingOrUnreliableIdentityDoesNotMerge(string key, string value)
    {
        var fixture = DiagnosticFixture.Load("application_crash_with_wer_and_reliability");
        var left = fixture.Events[0];
        var right = fixture.Events[1];
        if (key == "ProcessCreationTime") left = left with { Fields = Fields(left, key, "111") };
        if (key == "TimestampBasis") right = right with { Fields = Fields(right, "ReportId", "") };
        Assert.False(DiagnosticFacts.SameOccurrence(left, right with { ProcessId = left.ProcessId, Fields = Fields(right, key, value) }));
    }

    [Fact]
    public void InformationalGraphicsEventDoesNotCorroborateTimeout()
    {
        var fixture = DiagnosticFixture.Load("nvidia_tdr_141");
        var driver = fixture.Events[0];
        var info = driver with { Id = Guid.NewGuid(), Severity = IncidentSeverity.Informational, SourceReference = "synthetic:info" };
        fixture.Events.Add(info);
        var timeout = Assert.Single(fixture.Analyze().Incidents);
        Assert.Contains(driver, timeout.SourceEvents);
        Assert.DoesNotContain(info, timeout.SourceEvents);
        fixture.Events.RemoveAt(0);
        Assert.DoesNotContain(Assert.Single(fixture.Analyze().Incidents).Findings, finding => finding.RuleId == "graphics.tdr_with_driver_event");
    }

    private static Dictionary<string, string> Fields(NormalizedEvent item, string key, string value) =>
        new(item.Fields) { [key] = value };
}
