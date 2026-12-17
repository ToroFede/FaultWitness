namespace FaultWitness.Core;

public enum TrialInclusion { Affected, Regular, TooShort, NoLaunch, OtherConditions, OtherPeriod, Unmeasured, Contradictory, Uncovered }
public enum TrialSignalStatus { Unknown, Shared, Comparable }
public enum TrialDisplayTiming { NoMatch, Before, AtOrAfter, Ambiguous }

public sealed record TrialSignalComparison(TrialSignalStatus Status, int FailedPresent, int FailedMeasured,
    int CompletedPresent, int CompletedMeasured)
{
    public int LateFailures { get; init; }
    public int ShortControls { get; init; }
    public bool PresentInShortControl { get; init; }
}

public sealed record FollowUpAssessment(FollowUpStatus Status, FollowUpReason Reason, int BeforeCount,
    int BeforeMatches, int AfterCount, int AfterMatches, int DifferentErrors)
{
    public int CompletedAfter { get; init; }
    public IReadOnlyDictionary<TrialSession, TrialInclusion> Diary { get; init; } = new Dictionary<TrialSession, TrialInclusion>();
    public TimeSpan? MinimumExposure { get; init; }
    public TimeSpan? LongestAfter { get; init; }
    public TrialSession? ReferenceTrial { get; init; }
}

public static class FollowUpEvaluator
{
    public const string Version = "5";

    private sealed record Failure(TrialSession Trial, TimeSpan Exposure);

    public static FollowUpAssessment Evaluate(FollowUpCase item, ScanResult? latestLocal = null)
    {
        if (latestLocal != null) item = item.Reassess(latestLocal);
        var boundary = item.BoundaryUtc;
        var priorBoundary = item.Changes.Count >= 2 ? item.Changes[^2].AtUtc : DateTimeOffset.MinValue;
        var before = item.Sessions.Where(s => !s.LaunchUnverified && s.StartUtc >= priorBoundary && s.EndUtc <= boundary).ToArray();
        var attempts = item.Sessions.Where(s => s.StartUtc >= boundary).ToArray();
        var after = attempts.Where(s => !s.LaunchUnverified).ToArray();
        // The previous period ends inclusively, like a trial ending exactly at the change.
        var newEvidence = item.Occurrences.Where(o => o.AtUtc > boundary && o.AtUtc != item.OriginUtc).ToArray();
        var differentErrors = newEvidence.Count(o => o.Match == TrialMatch.Different);
        var reference = after.LastOrDefault();
        var lastChange = item.Changes.Count == 0 ? null : item.Changes[^1];
        var allowBuildChange = lastChange?.Kind == TrialChangeKind.Version;
        var beforeGroup = before.Where(s => reference == null || SameConditions(s, reference, allowBuildChange)).ToArray();
        var afterGroup = after.Where(s => SameConditions(s, reference!, false)).ToArray();
        var beforeFailures = beforeGroup.Where(s => Matched(item, s) && !Conflicted(item, s)).ToArray();
        var afterFailures = afterGroup.Count(s => Matched(item, s) && !Conflicted(item, s));
        var afterCount = afterGroup.Count(s => MeasuredOutcome(item, s));

        // A quiet trial must reach the first matching failure in a reference of similar duration.
        // If it is shorter than every failure time, we can still explain why it was too short.
        var failures = beforeFailures.Select(s => new Failure(s, FirstMatch(item, s)!.Value - s.StartUtc))
            .OrderBy(f => f.Exposure).ToArray();
        Failure? ReferenceFor(TrialSession s)
        {
            if (failures.Length == 0) return null;
            var comparable = failures.FirstOrDefault(f => ComparableDuration(s, f.Trial));
            if (comparable is not null) return comparable;
            return s.EndUtc - s.StartUtc < failures[0].Exposure ? failures[0] : null;
        }
        var longest = afterGroup.MaxBy(s => s.EndUtc - s.StartUtc);
        var example = longest is null
            ? failures.Where(f => f.Trial.HasTechnicalCoverage).MaxBy(f => f.Trial.StartUtc)
            : ReferenceFor(longest);
        TrialInclusion Classify(TrialSession s)
        {
            if (s.LaunchUnverified) return TrialInclusion.NoLaunch;
            var prior = s.EndUtc <= boundary;
            if (s.StartUtc < priorBoundary || !prior && s.StartUtc < boundary) return TrialInclusion.OtherPeriod;
            if (reference != null && !SameConditions(s, reference, prior && allowBuildChange)) return TrialInclusion.OtherConditions;
            if (Conflicted(item, s)) return TrialInclusion.Contradictory;
            if (Matched(item, s)) return TrialInclusion.Affected;
            if (!MeasuredOutcome(item, s)) return TrialInclusion.Unmeasured;
            var failure = ReferenceFor(s);
            if (s.EndUtc - s.StartUtc < failure?.Exposure) return TrialInclusion.TooShort;
            if (!s.HasTechnicalCoverage) return TrialInclusion.Uncovered;
            if (beforeFailures.Length > 0 && failure is null)
                return TrialInclusion.OtherConditions;
            return TrialInclusion.Regular;
        }
        // Every denominator is derived from the exact decisions shown in the journal.
        var diary = item.Sessions.ToDictionary(s => s, Classify);
        bool Included(TrialSession s) => diary[s] is TrialInclusion.Affected or TrialInclusion.Regular;
        FollowUpAssessment Result(FollowUpStatus status, FollowUpReason reason) => new(status, reason,
            beforeGroup.Count(Included), beforeFailures.Length, afterGroup.Count(Included), afterFailures, differentErrors)
            {
                MinimumExposure = example?.Exposure, LongestAfter = longest?.EndUtc - longest?.StartUtc,
                ReferenceTrial = example?.Trial is { HasTechnicalCoverage: true } trial ? trial : null,
                Diary = diary, CompletedAfter = afterCount
            };

        if (item.OriginConflict || newEvidence.Any(o => o.Match == TrialMatch.Conflict) || after.Any(s => Conflicted(item, s))) return Result(FollowUpStatus.Unreliable, FollowUpReason.ConflictingEvidence);
        if (newEvidence.Any(o => o.Match == TrialMatch.Original))
        {
            // A confirmed recurrence is useful even outside a trial. Count only matched
            // sessions and comparably exposed controls when displaying the ratio.
            return Result(FollowUpStatus.Recurs, FollowUpReason.MatchingError);
        }
        if (lastChange?.Multiple == true) return Result(FollowUpStatus.Unreliable, FollowUpReason.MultipleChanges);
        if (differentErrors > 0) return Result(FollowUpStatus.Insufficient, FollowUpReason.DifferentError);
        if (newEvidence.Any(o => o.Match == TrialMatch.Unknown)) return Result(FollowUpStatus.Insufficient, FollowUpReason.UnknownSignature);
        if (reference == null) return Result(FollowUpStatus.Insufficient,
            attempts.Length == 0 ? FollowUpReason.NoSession : FollowUpReason.Incomplete);
        if (afterGroup.Any(ReportedSymptom)) return Result(FollowUpStatus.Insufficient, FollowUpReason.ReportedSymptom);
        if (afterCount != afterGroup.Length) return Result(FollowUpStatus.Insufficient, FollowUpReason.Incomplete);
        if (before.Length > 0 && beforeGroup.Length == 0) return Result(FollowUpStatus.Unreliable, FollowUpReason.CoverageMismatch);
        if (beforeFailures.Length == 0) return Result(FollowUpStatus.Insufficient, FollowUpReason.NoBaseline);

        if (afterGroup.All(s => diary[s] == TrialInclusion.TooShort))
            return Result(FollowUpStatus.Insufficient, FollowUpReason.ShortExposure);

        // Positive evidence survives short exposure. Absence needs comparable, covered sessions.
        if (!afterGroup.All(s => s.HasTechnicalCoverage) || !beforeFailures.All(s => s.HasTechnicalCoverage))
            return Result(FollowUpStatus.Insufficient, FollowUpReason.CoverageMismatch);
        if (!afterGroup.Any(Included)) return Result(FollowUpStatus.Unreliable, FollowUpReason.CoverageMismatch);
        return Result(FollowUpStatus.NotObserved, FollowUpReason.ComparableSessions);
    }

    private static bool SameConditions(TrialSession s, TrialSession reference, bool allowBuildChange) =>
        s.Scenario == reference.Scenario && s.Mode == reference.Mode &&
        (s.AppVersion == reference.AppVersion || allowBuildChange && s.AppVersion != null && reference.AppVersion != null);

    // Include the 25% limit exactly, down to a single tick. Trials are capped at one day.
    private static bool ComparableDuration(TrialSession s, TrialSession b)
    {
        var one = (s.EndUtc - s.StartUtc).Ticks;
        var two = (b.EndUtc - b.StartUtc).Ticks;
        return Math.Max(one, two) * 4 <= Math.Min(one, two) * 5;
    }

    // Right-closed intervals give adjacent sessions a single owner for an event at their boundary.
    private static bool InSession(TrialOccurrence o, TrialSession s) => !s.LaunchUnverified && o.AtUtc > s.StartUtc && o.AtUtc <= s.EndUtc;
    private static DateTimeOffset? FirstMatch(FollowUpCase item, TrialSession s) =>
        item.Occurrences.Where(o => o.Match == TrialMatch.Original && InSession(o, s)).Min(o => (DateTimeOffset?)o.AtUtc);
    private static bool Matched(FollowUpCase item, TrialSession s) => item.Occurrences.Any(o => o.Match == TrialMatch.Original && InSession(o, s));
    private static bool ReportedSymptom(TrialSession s) => s.Declaration is TrialDeclaration.Closed or TrialDeclaration.Hung or TrialDeclaration.Restarted;
    private static bool Completed(TrialSession s) => !s.LaunchUnverified && (s.Mode == TrialMode.Process
        ? s.Observation == TrialObservation.RegularExit && !ReportedSymptom(s)
        : s.Declaration == TrialDeclaration.Completed);
    private static bool Conflicted(FollowUpCase item, TrialSession s) =>
        s.Declaration == TrialDeclaration.Completed && (s.Observation == TrialObservation.NonzeroExit || item.Occurrences.Any(o => InSession(o, s))) ||
        s.Observation == TrialObservation.RegularExit && (ReportedSymptom(s) || item.Occurrences.Any(o => InSession(o, s) && item.Category == IncidentCategory.ApplicationCrash));
    private static bool MeasuredOutcome(FollowUpCase item, TrialSession s) =>
        !Conflicted(item, s) && (Matched(item, s) || Completed(s) && !item.Occurrences.Any(o => InSession(o, s)));

    // Keep comparisons within a single configuration. A newly added short trial must
    // not invalidate an already measurable baseline or be pooled across the change.
    public static IReadOnlyList<TrialSession> SignalSessions(FollowUpCase item)
    {
        if (item.Changes.Count == 0) return item.Sessions;
        var last = item.BoundaryUtc;
        var prior = item.Changes.Count > 1 ? item.Changes[^2].AtUtc : DateTimeOffset.MinValue;
        var before = item.Sessions.Where(s => s.StartUtc >= prior && s.EndUtc <= last && !s.LaunchUnverified).ToArray();
        var after = item.Sessions.Where(s => s.StartUtc >= last && !s.LaunchUnverified).ToArray();
        return before.Length == 0 || after.Any(s => Matched(item, s) && !Conflicted(item, s)) &&
            after.Any(s => Completed(s) && !item.Occurrences.Any(o => InSession(o, s))) ? after : before;
    }

    public static TrialDisplayTiming DisplayTiming(FollowUpCase item, TrialSession session, DateTimeOffset at)
    {
        var firstMatch = FirstMatch(item, session);
        if (firstMatch is null) return TrialDisplayTiming.NoMatch;
        if (at >= firstMatch) return TrialDisplayTiming.AtOrAfter;
        // A reset between two errors could be a consequence of the earlier error.
        return item.Occurrences.Any(o => InSession(o, session) && o.AtUtc <= at)
            ? TrialDisplayTiming.Ambiguous : TrialDisplayTiming.Before;
    }

    public static TrialSignalComparison CompareSignal(FollowUpCase item, TrialSignalKind kind, string identityKey)
    {
        var cohort = SignalSessions(item);
        var failures = cohort.Where(s => Matched(item, s) && !Conflicted(item, s)).ToArray();
        var controls = cohort.Where(s => Completed(s) && !item.Occurrences.Any(o => InSession(o, s))).ToArray();
        // A pooled comparison includes every failure. Each control needs enough time
        // to reach the first matching error in every one of those trials.
        var requiredExposure = failures.Max(s => FirstMatch(item, s) - s.StartUtc) ?? TimeSpan.Zero;
        var longest = failures.MaxBy(s => s.EndUtc - s.StartUtc);
        bool TooShort(TrialSession s) => s.EndUtc - s.StartUtc < requiredExposure ||
            longest != null && s.EndUtc - s.StartUtc < longest.EndUtc - longest.StartUtc && !ComparableDuration(s, longest);
        var successes = controls.Where(s => !TooShort(s)).ToArray();
        var all = failures.Concat(successes).ToArray();
        (bool Known, bool Present, TrialSignalSource Source, bool Late) Reading(TrialSession s, TrialSignalKind kind, string key)
        {
            var signals = s.Signals.Where(signal => signal.Kind == kind && signal.IdentityKey == key).Distinct().ToArray();
            if (signals.Length != 1) return default;
            var signal = signals[0];
            if (signal.Present && kind == TrialSignalKind.Graphics && key == TrialSignal.DisplayResetKey)
            {
                // Legacy profiles recorded presence without ordering. Until re-read, a positive
                // flag cannot distinguish a precursor from a consequence.
                if (signal.FirstSeenUtc is not { } at || at <= s.StartUtc || at > s.EndUtc) return default;
                var timing = DisplayTiming(item, s, at);
                if (timing == TrialDisplayTiming.Ambiguous) return default;
                if (timing == TrialDisplayTiming.AtOrAfter) return (true, false, signal.Source, true);
            }
            return (true, signal.Present, signal.Source, false);
        }
        var failed = failures.Select(s => Reading(s, kind, identityKey)).Where(r => r.Known).ToArray();
        var completed = successes.Select(s => Reading(s, kind, identityKey)).Where(r => r.Known).ToArray();
        var readings = failed.Concat(completed).ToArray();
        var homogeneous = failed.Length > 0 && completed.Length > 0 &&
            failed.Length == failures.Length && completed.Length == successes.Length &&
            readings.All(r => r.Source == (kind == TrialSignalKind.Module ? TrialSignalSource.SessionInventory : TrialSignalSource.EventWindow)) &&
            all.All(s => SameConditions(s, all[0], false) && s.HasTechnicalCoverage) &&
            !item.Changes.Any(c => c.AtUtc > all.Min(s => s.StartUtc) && c.AtUtc < all.Max(s => s.EndUtc)) &&
            ComparableDuration(all.MinBy(s => s.EndUtc - s.StartUtc)!, all.MaxBy(s => s.EndUtc - s.StartUtc)!);
        var status = !homogeneous ? TrialSignalStatus.Unknown :
            readings.All(r => r.Present) ? TrialSignalStatus.Shared : TrialSignalStatus.Comparable;
        return new(status, failed.Count(r => r.Present), failed.Length, completed.Count(r => r.Present), completed.Length)
        {
            LateFailures = failed.Count(r => r.Late),
            ShortControls = controls.Length - successes.Length,
            PresentInShortControl = controls.Any(s => TooShort(s) && s.Signals.Any(signal =>
                signal.Kind == kind && signal.IdentityKey == identityKey && signal.Present))
        };
    }
}
