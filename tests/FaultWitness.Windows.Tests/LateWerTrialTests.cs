using System.Globalization;
using FaultWitness.Core;
using FaultWitness.Platform.Windows;
using FaultWitness.Rules;

namespace FaultWitness.Windows.Tests;

public sealed class LateWerTrialTests
{
    private static readonly DateTimeOffset Start = new(2026, 8, 10, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddMinutes(30);
    private static readonly DateTimeOffset CrashTime = Start.AddMinutes(23);
    private static readonly Guid Report = new("73186636-6ca7-4861-a27b-d609531996aa");

    [Theory]
    [InlineData(TrialMode.Process)]
    [InlineData(TrialMode.Guided)]
    public void DelayedReportContradictsRegularTrialOnlyWithAnObservedEventTime(TrialMode mode)
    {
        var folder = Directory.CreateTempSubdirectory("fw-wer-trial-");
        try
        {
            var analyzer = new IncidentAnalyzer(RuleCatalog.CreateDefault());
            var trial = BeginTrial(analyzer, mode);
            ScanResult ReadTrial(string? basis = null)
            {
                var archive = WindowsDiagnosticsProvider.ReadWerArchive([folder.FullName], Start, End, CancellationToken.None);
                if (basis != null) Assert.Equal(basis, Assert.Single(archive.Events).Field("TimestampBasis"));
                var application = new EventBatch([], [ApplicationCoverage(Start, End)]);
                var batch = WindowsDiagnosticsProvider.TrialWindow([application, archive], Start, End);
                return analyzer.Analyze(batch, Start, End);
            }

            var quiet = trial.Reassess(ReadTrial());
            var first = FollowUpEvaluator.Evaluate(quiet);
            Assert.Equal((FollowUpStatus.NotObserved, FollowUpReason.ComparableSessions), (first.Status, first.Reason));
            Assert.Equal(TrialInclusion.Regular, first.Diary[quiet.Sessions[^1]]);
            Assert.Equal((1, 1, 1, 0, 1), (first.BeforeCount, first.BeforeMatches, first.AfterCount, first.AfterMatches, first.CompletedAfter));

            // A write inside the session is insufficient to date a crash.
            WriteReport(folder.FullName, null, CrashTime);
            var fallback = ReadTrial("FileWriteTime");
            Assert.Empty(fallback.Incidents);
            Assert.Same(quiet, quiet.Reassess(fallback));

            // An event at the shared boundary belongs to the preceding trial.
            WriteReport(folder.FullName, Start, End.AddHours(3));
            Assert.Empty(ReadTrial("EventTime").Incidents);
            WriteReport(folder.FullName, End, End.AddHours(3));
            Assert.Equal(End, Assert.Single(ReadTrial("EventTime").Incidents).StartTimeUtc);

            // The archive is delivered hours later, but EventTime is inside the original session.
            WriteReport(folder.FullName, CrashTime, End.AddHours(3));
            var delivered = ReadTrial();
            var record = Assert.Single(delivered.Incidents).AnchorEvent;
            Assert.Equal((SourceType.Wer, "EventTime", CrashTime), (record.SourceType, record.Field("TimestampBasis"), record.TimestampUtc));
            var updated = quiet.Reassess(delivered);
            var occurrence = Assert.Single(updated.Occurrences, o => o.AtUtc > updated.BoundaryUtc);
            Assert.Equal((CrashTime, TrialMatch.Original), (occurrence.AtUtc, occurrence.Match));
            Assert.Equal(1001, occurrence.EventId);
            Assert.Equal(TrialSignal.Key(Report.ToString("N")), occurrence.ReportKey);
            Assert.Equal(2, updated.Occurrences.Count);
            var assessment = FollowUpEvaluator.Evaluate(updated);
            Assert.Equal((FollowUpStatus.Unreliable, FollowUpReason.ConflictingEvidence), (assessment.Status, assessment.Reason));
            Assert.Equal(TrialInclusion.Affected, assessment.Diary[updated.Sessions[0]]);
            Assert.Equal(TrialInclusion.Contradictory, assessment.Diary[updated.Sessions[^1]]);
            Assert.Equal((1, 1, 0, 0, 0, 0), (assessment.BeforeCount, assessment.BeforeMatches,
                assessment.AfterCount, assessment.AfterMatches, assessment.CompletedAfter, assessment.DifferentErrors));

            var repeated = ReadTrial();
            Assert.NotEqual(record.Id, Assert.Single(repeated.Incidents).AnchorEvent.Id);
            Assert.Same(updated, updated.Reassess(repeated));
        }
        finally { folder.Delete(true); }
    }

    private static FollowUpCase BeginTrial(IncidentAnalyzer analyzer, TrialMode mode)
    {
        var before = Start.AddDays(-2);
        var crash = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", before.AddMinutes(20),
            "Application", "Application Error", 1000, 0, IncidentSeverity.Medium, "Sample.exe", 100, "Sample.dll", null,
            new Dictionary<string, string> { ["ExceptionCode"] = "c0000005", ["AppVersion"] = "1.0", ["ModuleVersion"] = "2.0" },
            "synthetic:baseline");
        var prior = analyzer.Analyze(new([crash], [ApplicationCoverage(before, before.AddMinutes(30))]), before, before.AddMinutes(30));
        var state = FollowUpCase.Start(Assert.Single(prior.Incidents), false, before.AddMinutes(30))!;
        TrialSession Session(DateTimeOffset start, bool failed) => mode == TrialMode.Process
            ? new(start, start.AddMinutes(30), TrialScenario.Usual, mode,
                failed ? TrialObservation.NonzeroExit : TrialObservation.RegularExit, TrialDeclaration.Unknown)
            : TrialSession.Guided(start, start.AddMinutes(30), TrialScenario.Usual,
                failed ? TrialDeclaration.Closed : TrialDeclaration.Completed);
        return state.AddSession(Session(before, true)).Reassess(prior)
            .AddChange(Start.AddDays(-1), kind: TrialChangeKind.Settings).AddSession(Session(Start, false));
    }

    private static SourceCoverage ApplicationCoverage(DateTimeOffset start, DateTimeOffset end) =>
        new(SourceType.EventLog, CoverageState.Complete, start, end, "coverage.event_log_complete", "Application");

    private static void WriteReport(string folder, DateTimeOffset? eventTime, DateTimeOffset written)
    {
        var path = Path.Combine(folder, "Report.wer");
        var lines = $"EventType=APPCRASH\nReportIdentifier={Report:D}\nSig[0].Value=Sample.exe\nSig[1].Value=1.0\n" +
            "Sig[3].Value=Sample.dll\nSig[4].Value=2.0\nSig[6].Value=c0000005\n";
        if (eventTime.HasValue) lines += "EventTime=" + eventTime.Value.ToFileTime().ToString(CultureInfo.InvariantCulture) + "\n";
        File.WriteAllText(path, lines);
        File.SetLastWriteTimeUtc(path, written.UtcDateTime);
    }
}
