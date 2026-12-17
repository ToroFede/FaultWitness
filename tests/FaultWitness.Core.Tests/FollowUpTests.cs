using FaultWitness.Core;

namespace FaultWitness.Core.Tests;

public sealed class FollowUpTests
{
    private static readonly DateTimeOffset Day = new(2026, 8, 10, 10, 0, 0, TimeSpan.Zero);

    private static Incident Crash(DateTimeOffset at, string app = "Example.exe", string code = "c0000005",
        string? offset = null, string? stamp = null, Guid? report = null)
    {
        var fields = new Dictionary<string, string> { ["ExceptionCode"] = code, ["ModuleVersion"] = "1.2", ["AppVersion"] = "1.0" };
        if (stamp != null) fields["ModuleTimeStamp"] = stamp;
        if (offset != null) fields["ExceptionOffset"] = offset;
        if (report != null) fields["ReportId"] = report.ToString()!;
        var anchor = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", at, "Application",
            "Application Error", 1000, null, IncidentSeverity.Medium, app, 123, "Core.dll", null, fields, "synthetic");
        return new(Guid.NewGuid(), at, at, IncidentCategory.ApplicationCrash, IncidentSeverity.Medium, anchor, [], [], [anchor], [],
            $"{app}|1.0|Core.dll|1.2|{code}");
    }

    private static ScanResult Scan(params Incident[] incidents) =>
        new(incidents, [new(SourceType.EventLog, CoverageState.Complete, Day.AddDays(-1), Day.AddDays(10), "", "Application")], Day, Day.AddDays(10));

    private static TrialSession Trial(DateTimeOffset start, int minutes, TrialDeclaration declaration = TrialDeclaration.Completed) =>
        TrialSession.Guided(start, start.AddMinutes(minutes), TrialScenario.Usual, declaration);

    private static FollowUpCase Baseline()
    {
        var failures = new List<Incident>();
        var first = Crash(Day.AddMinutes(25));
        var state = FollowUpCase.Start(first, false, first.StartTimeUtc)!;
        for (var n = 0; n < 8; n++)
        {
            var start = Day.AddHours(n);
            var failed = n % 3 == 0;
            state = state.AddSession(Trial(start, 30, failed ? TrialDeclaration.Closed : TrialDeclaration.Completed));
            if (failed) failures.Add(n == 0 ? first : Crash(start.AddMinutes(25)));
        }
        return state.Reassess(Scan([.. failures])).AddChange(Day.AddDays(1), kind: TrialChangeKind.Settings);
    }

    [Fact]
    public void EarlierWindowsPrefixMatchesOnlyWhenTheEntireSignatureStillMatches()
    {
        const string signature = "APPLICATION|EXAMPLE.EXE|1.0|CORE.DLL|1.2|C0000005|";
        const string legacy = "APPLICATION|EXAMPLE.EXE|1.0|CORE.DLL|1.2|0XC0000005|";
        var original = Crash(Day, code: "0xc0000005") with { Signature = legacy };
        var saved = FollowUpCase.Start(original, false, Day)!;
        var repeated = Crash(Day.AddHours(1)) with { Signature = signature };
        var changedBucket = Crash(Day.AddHours(2)) with { Signature = signature + "OTHER" };
        var different = Crash(Day.AddHours(3), code: "c000041d") with
        {
            Signature = "APPLICATION|EXAMPLE.EXE|1.0|CORE.DLL|1.2|C000041D|"
        };
        var state = saved.Reassess(Scan(repeated, changedBucket, different));
        Assert.Equal([TrialMatch.Original, TrialMatch.Original, TrialMatch.Unknown, TrialMatch.Different],
            state.Occurrences.Select(o => o.Match));
        Assert.Equal(TrialSignal.Key(legacy), state.SignatureKey);
        Assert.Same(state, state.Reassess(Scan(repeated, changedBucket, different)));
    }

    [Fact]
    public void FullSystemWindowRetainsDisplayWarningsBeforeIncidentFiltering()
    {
        var baseline = Baseline();
        var key = TrialSignal.DisplayResetKey;
        NormalizedEvent Warning(DateTimeOffset t) => Crash(t).AnchorEvent with { Provider = "Display", EventId = 4101, Channel = "System" };
        var warnings = baseline.Sessions.Select(s => Warning(s.StartUtc.AddMinutes(2))).ToArray();
        var coverage = new SourceCoverage(SourceType.EventLog, CoverageState.Complete, Day, Day.AddDays(1), "coverage.event_log_complete", "System");
        ScanResult Analyze(IEnumerable<NormalizedEvent> events, params SourceCoverage[] sources) =>
            new IncidentAnalyzer([]).Analyze(new EventBatch(events, sources), Day, Day.AddDays(1));
        var scan = Analyze([.. warnings, warnings[0]], coverage);
        Assert.Empty(scan.Incidents);
        var positive = baseline.Reassess(scan);
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Shared, 3, 3, 5, 5),
            FollowUpEvaluator.CompareSignal(positive, TrialSignalKind.Graphics, key));
        Assert.Same(positive, positive.Reassess(scan));
        var withoutOne = baseline.Reassess(Analyze(warnings.Skip(1), coverage));
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Comparable, 2, 3, 5, 5),
            FollowUpEvaluator.CompareSignal(withoutOne, TrialSignalKind.Graphics, key));
        var next = positive.AddSession(Trial(Day.AddDays(2), 3));
        Assert.Equal(TrialSignalStatus.Shared, FollowUpEvaluator.CompareSignal(next, TrialSignalKind.Graphics, key).Status);
        var firstOnly = baseline.Reassess(Analyze(warnings, coverage with { ExaminedToUtc = Day.AddMinutes(30) }));
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Unknown, 1, 1, 0, 0),
            FollowUpEvaluator.CompareSignal(firstOnly, TrialSignalKind.Graphics, key));
        foreach (var unmeasured in new[]
        {
            new ScanResult([], [coverage], Day, Day.AddDays(1)),
            Analyze(warnings, coverage with { State = CoverageState.Partial }),
            Analyze(warnings, coverage with { DetailKey = "filtered-source" }),
            Analyze(warnings, coverage with { ExaminedToUtc = Day.AddSeconds(1) }, coverage with { DetailKey = "filtered-source" }),
            Analyze(Enumerable.Range(0, 4097).Select(i => Warning(Day.AddSeconds(i))), coverage),
            Analyze(warnings, coverage, coverage with { SourceType = SourceType.Imported })
        })
            Assert.Same(baseline, baseline.Reassess(unmeasured));
    }

    [Fact]
    public void OnlyTheTrackedModuleFromAConfirmedDumpBecomesAOneSidedMeasurement()
    {
        var baseline = Baseline();
        var incident = Crash(Day.AddMinutes(25));
        var dump = new DumpInspection(Guid.NewGuid(), DumpFormat.Application, DumpReadStatus.Read, DumpAssociation.Confirmed,
            new(Day.AddMinutes(25), 0, null, null, null, null, null, [new("Core.dll", 0x1000, 128, null, 0),
                new("Unrelated.dll", 0x2000, 128, null, 0)], true, false, false));
        var state = baseline.Reassess(Scan(incident with { DumpInspections = [dump] }));
        var signal = Assert.Single(state.Sessions.SelectMany(s => s.Signals));
        Assert.Equal(baseline.Fingerprint.Module, signal.IdentityKey);
        Assert.Equal(TrialSignalSource.CrashDump, signal.Source);
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Unknown, 1, 1, 0, 0),
            FollowUpEvaluator.CompareSignal(state, TrialSignalKind.Module, signal.IdentityKey));
        var shared = incident with { DumpInspections = [dump with { Association = DumpAssociation.SharedCandidate }] };
        Assert.Same(baseline, baseline.Reassess(Scan(shared)));
    }

    [Fact]
    public void EmptyShortComparableAndRecurrentTrialsHaveDifferentConclusions()
    {
        var state = Baseline();
        var before = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((FollowUpStatus.Insufficient, FollowUpReason.NoSession, 8, 3),
            (before.Status, before.Reason, before.BeforeCount, before.BeforeMatches));
        var next = Day.AddDays(2);
        state = state.AddSession(Trial(next, 5));
        var shortTrial = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((FollowUpStatus.Insufficient, FollowUpReason.ShortExposure, 1, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5)),
            (shortTrial.Status, shortTrial.Reason, shortTrial.CompletedAfter, shortTrial.MinimumExposure, shortTrial.LongestAfter));
        Assert.Equal(0, shortTrial.AfterCount);
        Assert.Equal(TrialInclusion.TooShort, shortTrial.Diary[state.Sessions[^1]]);

        state = state.AddSession(Trial(next.AddHours(1), 30));
        Assert.Equal(FollowUpReason.CoverageMismatch, FollowUpEvaluator.Evaluate(state).Reason);
        var comparable = FollowUpEvaluator.Evaluate(state, Scan());
        Assert.Equal((FollowUpStatus.NotObserved, 8, 3, 1, 0), (comparable.Status, comparable.BeforeCount,
            comparable.BeforeMatches, comparable.AfterCount, comparable.AfterMatches));
        var failure = Crash(next.AddHours(2));
        state = state.AddSession(Trial(next.AddMinutes(110), 10, TrialDeclaration.Closed)).Reassess(Scan(failure));
        var last = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((FollowUpStatus.Recurs, 1), (last.Status, last.AfterMatches));
        Assert.Same(state, state.Reassess(Scan(failure, failure, Crash(next, "Else.exe"))));
    }

    [Theory]
    [InlineData(TrialDeclaration.Closed)]
    [InlineData(TrialDeclaration.Hung)]
    [InlineData(TrialDeclaration.Restarted)]
    public void UserDeclarationDoesNotConfirmTechnicalSignature(TrialDeclaration declaration)
    {
        var state = Baseline().AddSession(Trial(Day.AddDays(2), 30, declaration));
        var result = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((FollowUpStatus.Insufficient, FollowUpReason.ReportedSymptom, 0), (result.Status, result.Reason, result.AfterMatches));
        var different = FollowUpEvaluator.Evaluate(state, Scan(Crash(Day.AddDays(2).AddMinutes(20), code: "80000003")));
        Assert.Equal((FollowUpStatus.Insufficient, FollowUpReason.DifferentError, 1),
            (different.Status, different.Reason, different.DifferentErrors));
    }

    [Theory]
    [InlineData(null, FollowUpStatus.Recurs)]
    [InlineData("12345678", FollowUpStatus.Insufficient)]
    public void OffsetsOnlyDistinguishPositivelyIdentifiedImages(string? stamp, FollowUpStatus expected)
    {
        var selected = Crash(Day, offset: "124", stamp: stamp);
        var newer = Crash(Day.AddDays(1), offset: "140", stamp: stamp);
        Assert.Equal(expected, FollowUpEvaluator.Evaluate(FollowUpCase.Start(selected, false, Day)!, Scan(newer)).Status);
    }

    [Fact]
    public void MultipleChangesSourceConflictAndMissingCoveragePreventNegativeAttribution()
    {
        var state = Baseline().AddChange(Day.AddDays(1).AddHours(1), multiple: true);
        Assert.Equal(FollowUpReason.MultipleChanges, FollowUpEvaluator.Evaluate(state).Reason);
        var next = Day.AddDays(2);
        state = Baseline().AddSession(Trial(next, 30));
        var data = Scan();
        foreach (var coverage in new[]
        {
            data.Coverage[0] with { State = CoverageState.AccessDenied },
            data.Coverage[0] with { Channel = "System" },
            data.Coverage[0] with { ExaminedFromUtc = next.AddMinutes(1) }
        })
            Assert.Equal(FollowUpReason.CoverageMismatch, FollowUpEvaluator.Evaluate(state, data with { Coverage = [coverage] }).Reason);
        Assert.Equal(FollowUpStatus.Unreliable, FollowUpEvaluator.Evaluate(state, Scan(Crash(next.AddMinutes(12)))).Status);
        var process = Trial(next, 30) with { Mode = TrialMode.Process, Observation = TrialObservation.RegularExit };
        Assert.Equal(FollowUpStatus.Unreliable, FollowUpEvaluator.Evaluate(Baseline().AddSession(process), Scan()).Status);
    }

    [Fact]
    public void ImportedAndDuplicateDelayedReportsCannotEstablishRecurrence()
    {
        var report = new Guid("f4146acf-fd9c-4027-abd0-e4b68bdcebbb");
        var selected = Crash(Day, report: report);
        Assert.Null(FollowUpCase.Start(selected, true, Day));
        var state = FollowUpCase.Start(selected, false, Day)!;
        var late = Crash(Day.AddDays(1), report: report);
        Assert.Same(state, state.Reassess(Scan(late)));
        var remote = Scan(Crash(Day.AddDays(1))) with { Coverage = [new(SourceType.Imported, CoverageState.Partial, null, null, "")] };
        Assert.Same(state, state.Reassess(remote));
        Assert.Equal(FollowUpStatus.Insufficient, FollowUpEvaluator.Evaluate(state, remote).Status);
        var unresolved = late with { AnchorEvent = late.AnchorEvent with { Fields = new Dictionary<string, string> { ["TimestampBasis"] = "FileWriteTime" } } };
        Assert.Null(FollowUpCase.Start(unresolved, false, Day));
        Assert.Same(state, state.Reassess(Scan(unresolved)));
    }

    [Theory]
    [InlineData(TrialSignalKind.Module, TrialSignalSource.SessionInventory)]
    [InlineData(TrialSignalKind.Graphics, TrialSignalSource.EventWindow)]
    public void SharedSignalNeedsTheSameMeasurementsInCompletedTrials(TrialSignalKind kind, TrialSignalSource source)
    {
        var key = TrialSignal.Key("synthetic signal");
        var signal = new TrialSignal(kind, key, source, true);
        var baseline = Baseline();
        var observed = baseline with { Sessions = baseline.Sessions.Select(s => s with { Signals = [signal] }).ToArray() };
        var first = FollowUpEvaluator.CompareSignal(observed, kind, key);
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Shared, 3, 3, 5, 5), first);

        var missing = observed with { Sessions = observed.Sessions.Select(s => s.Declaration == TrialDeclaration.Completed
            ? s with { Signals = [] } : s).ToArray() };
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Unknown, 3, 3, 0, 0), FollowUpEvaluator.CompareSignal(missing, kind, key));
        var mixed = observed with { Sessions = observed.Sessions.Select(s => s.Declaration == TrialDeclaration.Completed
            ? s : s with { Signals = [signal with { Source = TrialSignalSource.CrashDump }] }).ToArray() };
        Assert.Equal(TrialSignalStatus.Unknown, FollowUpEvaluator.CompareSignal(mixed, kind, key).Status);
    }

    [Fact]
    public void ATimeoutIsNeitherAnAppLaunchNorExposure()
    {
        var next = Day.AddDays(2);
        var attempt = new TrialSession(next, next.AddMinutes(30), TrialScenario.Usual, TrialMode.Process, TrialObservation.Incomplete,
            TrialDeclaration.Unknown) { LaunchUnverified = true };
        var state = Baseline().AddSession(attempt);
        var result = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((FollowUpStatus.Insufficient, FollowUpReason.Incomplete, 0), (result.Status, result.Reason, result.AfterCount));
        Assert.Null(result.LongestAfter);
        var confirmed = FollowUpEvaluator.Evaluate(state, Scan(Crash(next.AddMinutes(1))));
        Assert.Equal((FollowUpStatus.Recurs, 0, 0), (confirmed.Status, confirmed.AfterCount, confirmed.AfterMatches));
    }

    [Fact]
    public void TwoEarlyOccurrencesAreOneAffectedTrialEvenWhenShort()
    {
        var time = Day.AddDays(2);
        var a = Crash(time.AddMinutes(2), report: Guid.NewGuid());
        var b = Crash(time.AddMinutes(3), report: Guid.NewGuid());
        var item = Baseline().AddSession(Trial(time, 4, TrialDeclaration.Closed)).Reassess(Scan(a, a, b));
        var result = FollowUpEvaluator.Evaluate(item);
        Assert.Equal(2, item.Occurrences.Count(o => o.AtUtc > time));
        Assert.Equal((FollowUpStatus.Recurs, 1, 1, TrialInclusion.Affected),
            (result.Status, result.AfterMatches, result.AfterCount, result.Diary[item.Sessions[^1]]));
    }

    [Fact]
    public void FileTimeAndExitCodeCannotSupplyTheMissingSignature()
    {
        var t = Day.AddDays(2);
        var incident = Crash(t.AddMinutes(3));
        var record = incident.AnchorEvent with { Fields = new Dictionary<string, string>(incident.AnchorEvent.Fields)
            { ["TimestampBasis"] = "FileWriteTime" } };
        var session = new TrialSession(t, t.AddMinutes(30), TrialScenario.Usual, TrialMode.Process,
            TrialObservation.NonzeroExit, TrialDeclaration.Unknown);
        var item = Baseline().AddSession(session).Reassess(Scan(incident with { AnchorEvent = record }));
        var result = FollowUpEvaluator.Evaluate(item);
        Assert.Equal((FollowUpStatus.Insufficient, 0, 0), (result.Status, result.AfterCount, result.AfterMatches));
    }

    [Fact]
    public void IndependentQuietAndCompetingFailureControls()
    {
        var t = Day.AddDays(2);
        var concurrent = Baseline().AddChange(t.AddHours(-2), multiple: true)
            .AddSession(Trial(t, 30)).Reassess(Scan());
        Assert.Equal((FollowUpStatus.Unreliable, FollowUpReason.MultipleChanges),
            (FollowUpEvaluator.Evaluate(concurrent).Status, FollowUpEvaluator.Evaluate(concurrent).Reason));

        var partial = Scan();
        var quiet = Baseline().AddSession(Trial(t, 30));
        var absent = FollowUpEvaluator.Evaluate(quiet, partial with
            { Coverage = [partial.Coverage[0] with { State = CoverageState.Partial }] });
        Assert.Equal((FollowUpReason.CoverageMismatch, 0), (absent.Reason, absent.AfterCount));

        var other = Baseline().AddSession(Trial(t, 30, TrialDeclaration.Closed))
            .Reassess(Scan(Crash(t.AddMinutes(2), code: "80000003")));
        var different = FollowUpEvaluator.Evaluate(other);
        Assert.Equal((FollowUpReason.DifferentError, 1, 0), (different.Reason, different.DifferentErrors, different.AfterMatches));

        var shortTrial = FollowUpEvaluator.Evaluate(Baseline().AddSession(Trial(t, 2)), Scan());
        Assert.Equal((FollowUpReason.ShortExposure, 0), (shortTrial.Reason, shortTrial.AfterCount));
    }

    [Fact]
    public void LegacyResetWithNoTimestampCannotBeCalledAPrecursor()
    {
        var state = Baseline();
        var key = TrialSignal.DisplayResetKey;
        state = state with { Sessions = state.Sessions.Select(s => s with
            { Signals = [new(TrialSignalKind.Graphics, key, TrialSignalSource.EventWindow, true)] }).ToArray() };
        Assert.Equal(TrialSignalStatus.Unknown, FollowUpEvaluator.CompareSignal(state, TrialSignalKind.Graphics, key).Status);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void ChangeBoundaryHasOneOwner(int ticks, bool withNextTrial)
    {
        var change = Day.AddHours(1);
        var state = FollowUpCase.Start(Crash(Day), false, Day)!
            .AddSession(Trial(change.AddMinutes(-30), 30, TrialDeclaration.Closed))
            .AddChange(change.ToOffset(TimeSpan.FromHours(2)));
        if (withNextTrial) state = state.AddSession(Trial(change, 30, TrialDeclaration.Unknown));
        var failure = Crash(change.AddTicks(ticks), report: Guid.NewGuid());
        var data = Scan(failure, failure);
        state = state.Reassess(data);
        Assert.Same(state, state.Reassess(data));
        var result = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((ticks <= 0 ? 1 : 0, ticks > 0 && withNextTrial ? 1 : 0, ticks > 0),
            (result.BeforeMatches, result.AfterMatches, result.Status == FollowUpStatus.Recurs));
    }

    [Fact]
    public void HistoricalOriginAndDelayedCopiesAreNotNewTrials()
    {
        var id = Guid.NewGuid();
        var state = FollowUpCase.Start(Crash(Day, report: id), false, Day)!
            .AddChange(Day).AddSession(Trial(Day, 30)).Reassess(Scan(
                Crash(Day.ToOffset(TimeSpan.FromHours(-5)), report: id), Crash(Day.AddMinutes(1), report: id)));
        Assert.Single(state.Occurrences);
        var result = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((FollowUpReason.NoBaseline, 0, 0, 1, TrialInclusion.Regular),
            (result.Reason, result.BeforeCount, result.AfterMatches, result.AfterCount, result.Diary[state.Sessions[0]]));
    }

    private static FollowUpCase MixedDurations() => FollowUpCase.Start(Crash(Day.AddHours(-1)), false, Day)!
        .AddSession(Trial(Day, 5, TrialDeclaration.Closed))
        .AddSession(Trial(Day.AddHours(1), 30, TrialDeclaration.Closed))
        .AddChange(Day.AddHours(2))
        .Reassess(Scan(Crash(Day.AddMinutes(4)), Crash(Day.AddMinutes(89))));

    [Theory]
    [InlineData(-1, TrialInclusion.Regular)]
    [InlineData(0, TrialInclusion.Regular)]
    [InlineData(1, TrialInclusion.OtherConditions)]
    public void DurationLimitIsInclusiveToOneTick(int delta, TrialInclusion expected)
    {
        var before = Trial(Day, 30, TrialDeclaration.Closed) with { EndUtc = Day.AddMinutes(30).AddTicks(16) };
        var start = Day.AddHours(2);
        var after = Trial(start, 37) with { EndUtc = start.AddMinutes(37.5).AddTicks(20 + delta) };
        var state = FollowUpCase.Start(Crash(Day.AddHours(-1)), false, Day)!
            .AddSession(before).AddChange(Day.AddHours(1)).AddSession(after)
            .Reassess(Scan(Crash(Day.AddMinutes(29))));
        Assert.Equal(expected, FollowUpEvaluator.Evaluate(state).Diary[state.Sessions[^1]]);
    }

    [Theory]
    [InlineData(TrialDeclaration.Completed, false, TrialInclusion.Uncovered)]
    [InlineData(TrialDeclaration.Completed, true, TrialInclusion.Regular)]
    [InlineData(TrialDeclaration.Unknown, true, TrialInclusion.Unmeasured)]
    public void NoBaselineKeepsIndividualTrialMeasurements(TrialDeclaration declaration, bool covered, TrialInclusion expected)
    {
        var state = FollowUpCase.Start(Crash(Day), false, Day)!
            .AddChange(Day.AddHours(1)).AddSession(Trial(Day.AddHours(2), 30, declaration));
        if (covered) state = state.Reassess(Scan());
        var result = FollowUpEvaluator.Evaluate(state);
        Assert.Null(result.ReferenceTrial);
        Assert.Equal((FollowUpStatus.Insufficient, expected, expected == TrialInclusion.Regular ? 1 : 0),
            (result.Status, result.Diary[state.Sessions[0]], result.AfterCount));
    }

    [Fact]
    public void RepeatAdviceUsesTheSameTrialAsExposure()
    {
        var state = MixedDurations();
        foreach (var item in new[] { state, state.AddSession(Trial(Day.AddHours(3), 24)).Reassess(Scan()) })
        {
            var result = FollowUpEvaluator.Evaluate(item);
            var reference = Assert.IsType<TrialSession>(result.ReferenceTrial);
            var failure = Assert.Single(item.Occurrences, o => reference.StartUtc < o.AtUtc && o.AtUtc <= reference.EndUtc);
            Assert.Equal(result.MinimumExposure, failure.AtUtc - reference.StartUtc);
            Assert.Equal(TimeSpan.FromMinutes(30), reference.EndUtc - reference.StartUtc);
        }
    }

    [Theory]
    [InlineData(4, 0, 4, true)]
    [InlineData(24, 0, 29, false)]
    [InlineData(29, -1, 29, false)]
    [InlineData(29, 0, 29, true)]
    [InlineData(30, 0, 29, true)]
    public void DurationAndExposureRequireTheSameReference(int minutes, int ticks, int minimum, bool included)
    {
        var start = Day.AddHours(3);
        var trial = Trial(start, minutes) with { EndUtc = start.AddMinutes(minutes).AddTicks(ticks) };
        var state = MixedDurations().AddSession(trial).Reassess(Scan());
        var result = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((included ? FollowUpStatus.NotObserved : FollowUpStatus.Insufficient,
            included ? FollowUpReason.ComparableSessions : FollowUpReason.ShortExposure,
            2, 2, included ? 1 : 0, included ? TrialInclusion.Regular : TrialInclusion.TooShort, TimeSpan.FromMinutes(minimum)),
            (result.Status, result.Reason, result.BeforeMatches, result.BeforeCount, result.AfterCount,
                result.Diary[state.Sessions[^1]], result.MinimumExposure));
    }

    [Fact]
    public void MultipleDurationsAreAssessedIndividually()
    {
        var state = MixedDurations().AddSession(Trial(Day.AddHours(3), 5))
            .AddSession(Trial(Day.AddHours(4), 24)).Reassess(Scan());
        var result = FollowUpEvaluator.Evaluate(state);
        Assert.Equal((FollowUpStatus.NotObserved, 1, TrialInclusion.Regular, TrialInclusion.TooShort),
            (result.Status, result.AfterCount, result.Diary[state.Sessions[^2]], result.Diary[state.Sessions[^1]]));
    }

    [Theory]
    [InlineData(2, TrialSignalStatus.Comparable, 1, 1, 0)]
    [InlineData(6, TrialSignalStatus.Unknown, 0, 0, 0)]
    [InlineData(10, TrialSignalStatus.Comparable, 0, 1, 1)]
    [InlineData(12, TrialSignalStatus.Comparable, 0, 1, 1)]
    [InlineData(null, TrialSignalStatus.Comparable, 0, 1, 0)]
    public void DisplayOrderIsRelativeToTheTrackedFailure(int? minute, TrialSignalStatus status, int present, int measured, int late)
    {
        var state = FollowUpCase.Start(Crash(Day.AddHours(-1)), false, Day)!
            .AddSession(Trial(Day, 30, TrialDeclaration.Closed))
            .AddSession(Trial(Day.AddHours(1), 30))
            .AddSession(Trial(Day.AddHours(2), 30));
        NormalizedEvent[] warnings = minute is int m ? [Crash(Day.AddMinutes(m)).AnchorEvent with
            { Provider = "Display", EventId = 4101, Channel = "System" }] : [];
        var system = new SourceCoverage(SourceType.EventLog, CoverageState.Complete, Day, Day.AddDays(1),
            "coverage.event_log_complete", "System");
        var scan = new IncidentAnalyzer([]).Analyze(new EventBatch(warnings, [system]), Day, Day.AddDays(1));
        state = state.Reassess(scan).Reassess(Scan(Crash(Day.AddMinutes(10)), Crash(Day.AddMinutes(3), code: "80000003")));
        var result = FollowUpEvaluator.CompareSignal(state, TrialSignalKind.Graphics, TrialSignal.DisplayResetKey);
        Assert.Equal(new TrialSignalComparison(status, present, measured, 0, 2) { LateFailures = late }, result);
        Assert.Equal(FollowUpStatus.Recurs, FollowUpEvaluator.Evaluate(state).Status);
    }

    [Theory]
    [InlineData(24, 0, TrialSignalStatus.Unknown)]
    [InlineData(28, 0, TrialSignalStatus.Unknown)]
    [InlineData(29, -1, TrialSignalStatus.Unknown)]
    [InlineData(29, 0, TrialSignalStatus.Comparable)]
    [InlineData(30, 0, TrialSignalStatus.Comparable)]
    public void DisplayControlMustReachTheFirstFailure(int minutes, int ticks, TrialSignalStatus expected)
    {
        var start = Day.AddHours(1);
        var control = Trial(start, minutes) with { EndUtc = start.AddMinutes(minutes).AddTicks(ticks) };
        var state = FollowUpCase.Start(Crash(Day.AddHours(-1)), false, Day)!
            .AddSession(Trial(Day, 30, TrialDeclaration.Closed)).AddSession(control);
        var warning = Crash(Day.AddMinutes(28)).AnchorEvent with { Provider = "Display", EventId = 4101, Channel = "System" };
        var system = new SourceCoverage(SourceType.EventLog, CoverageState.Complete, Day, Day.AddDays(1),
            "coverage.event_log_complete", "System");
        var scan = new IncidentAnalyzer([]).Analyze(new EventBatch([warning], [system]), Day, Day.AddDays(1));
        state = state.Reassess(scan).Reassess(Scan(Crash(Day.AddMinutes(29))));
        var result = FollowUpEvaluator.CompareSignal(state, TrialSignalKind.Graphics, TrialSignal.DisplayResetKey);
        var excluded = expected == TrialSignalStatus.Unknown;
        Assert.Equal(new TrialSignalComparison(expected, 1, 1, 0, excluded ? 0 : 1)
            { ShortControls = excluded ? 1 : 0 }, result);
        Assert.Equal(FollowUpStatus.Recurs, FollowUpEvaluator.Evaluate(state).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SignalControlsReachEveryPooledFirstFailureRegardlessOfOrder(bool reverse)
    {
        var key = TrialSignal.DisplayResetKey;
        var signal = new TrialSignal(TrialSignalKind.Graphics, key, TrialSignalSource.EventWindow, true);
        var late = Trial(Day, 30, TrialDeclaration.Closed) with { Signals = [signal with { FirstSeenUtc = Day.AddMinutes(28) }] };
        var early = Trial(Day.AddHours(1), 30, TrialDeclaration.Closed) with
            { Signals = [signal with { FirstSeenUtc = Day.AddMinutes(61) }] };
        var brief = Trial(Day.AddHours(2), 24) with { Signals = [signal with { Present = false }] };
        var full = Trial(Day.AddHours(3), 29) with { Signals = brief.Signals };
        var state = FollowUpCase.Start(Crash(Day.AddHours(-1)), false, Day)!
            .AddSession(late).AddSession(early).AddSession(brief).Reassess(Scan(
                Crash(Day.AddMinutes(30)), Crash(Day.AddMinutes(64)), Crash(Day.AddMinutes(29))));
        TrialSignalComparison Compare(FollowUpCase item) => FollowUpEvaluator.CompareSignal(reverse ? item with
            { Sessions = item.Sessions.Reverse().ToArray(), Occurrences = item.Occurrences.Reverse().ToArray() } : item,
            TrialSignalKind.Graphics, key);
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Unknown, 2, 2, 0, 0) { ShortControls = 1 }, Compare(state));
        state = state.AddSession(full).Reassess(Scan());
        Assert.Equal(new TrialSignalComparison(TrialSignalStatus.Comparable, 2, 2, 0, 1) { ShortControls = 1 }, Compare(state));
    }

    [Theory]
    [InlineData(-1, TrialSignalStatus.Unknown)]
    [InlineData(0, TrialSignalStatus.Comparable)]
    [InlineData(1, TrialSignalStatus.Comparable)]
    public void SignalDurationLimitStillAppliesAfterAnEarlyFailure(int ticks, TrialSignalStatus expected)
    {
        var key = TrialSignal.Key("synthetic module");
        var module = new TrialSignal(TrialSignalKind.Module, key, TrialSignalSource.SessionInventory, true);
        var state = FollowUpCase.Start(Crash(Day.AddHours(-1)), false, Day)!
            .AddSession(Trial(Day, 30, TrialDeclaration.Closed) with { Signals = [module] })
            .AddSession(Trial(Day.AddHours(1), 24) with { EndUtc = Day.AddMinutes(84).AddTicks(ticks), Signals = [module with { Present = false }] })
            .Reassess(Scan(Crash(Day.AddMinutes(4))));
        Assert.Equal(expected, FollowUpEvaluator.CompareSignal(state, TrialSignalKind.Module, key).Status);
    }

    [Fact]
    public void EmptyOrOverlappingTrialsCannotCountTwice()
    {
        var state = Baseline();
        var session = Trial(Day.AddDays(2), 10);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.AddSession(session with { EndUtc = session.StartUtc }));
        state = state.AddSession(session);
        Assert.Same(state, state.AddSession(session));
        Assert.Throws<ArgumentException>(() => state.AddSession(session with { StartUtc = session.StartUtc.AddMinutes(1) }));
    }
}
