using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.App.Presentation;

public sealed record TrialRow(string Title, string Timing, string Receipt, string Source);

public sealed class FollowUpPresentation(LocalizationService text, FollowUpCase? item, int page)
{
    public FollowUpAssessment? Assessment { get; } = item is null ? null : FollowUpEvaluator.Evaluate(item);
    internal const int PageSize = 3;
    public LocalizedLabels Text { get; } = new(text);
    public int Count => (item?.Sessions.Count ?? 0) + (item?.Changes.Count ?? 0);
    public IReadOnlyList<TrialRow> Entries => item is null ? [] : item.Sessions.Select(s =>
        (Time: s.StartUtc, Session: (TrialSession?)s, Change: (TrialChange?)null))
        .Concat(item.Changes.Select(c => (Time: c.AtUtc, Session: (TrialSession?)null, Change: (TrialChange?)c)))
        .OrderByDescending(e => e.Time).Skip(page * PageSize).Take(PageSize)
        .Select(e => e.Session is { } trial ? Describe(trial) :
            new TrialRow(text.Get("TrackChangeLogged"), Stamp(e.Time), text.Get("Track" + e.Change!.Kind),
                e.Change.Multiple ? text.Get("TrackMultiple") : text.Get("TrackReported"))).ToArray();

    private readonly TrialSignalComparison? display = item?.Sessions.Any(s => s.Signals.Any(
        x => x.IdentityKey == TrialSignal.DisplayResetKey)) == true
        ? FollowUpEvaluator.CompareSignal(item, TrialSignalKind.Graphics, TrialSignal.DisplayResetKey) : null;
    public bool HasDisplay => display is not null;
    public string Failed => display is null || display.FailedMeasured == 0 ? "—" : $"{display.FailedPresent} / {display.FailedMeasured}";
    public string Regular => display is null || display.CompletedMeasured == 0 ? "—" : $"{display.CompletedPresent} / {display.CompletedMeasured}";
    public string SignalSummary { get; } = DescribeSignals(item, text);
    public bool HasSignalSummary => SignalSummary.Length > 0;

    private static string DescribeSignals(FollowUpCase? tracked, LocalizationService language)
    {
        if (tracked is null) return "";
        var cohort = FollowUpEvaluator.SignalSessions(tracked);
        var signals = cohort.SelectMany(s => s.Signals).Distinct().ToArray();
        var rows = new List<string>(2);
        foreach (var kind in new[] { TrialSignalKind.Graphics, TrialSignalKind.Module })
        {
            var keys = signals.Where(s => s.Kind == kind).Select(s => s.IdentityKey).Distinct().ToArray();
            var key = kind == TrialSignalKind.Graphics ? TrialSignal.DisplayResetKey :
                keys.Contains(tracked.Fingerprint.Module) ? tracked.Fingerprint.Module : keys.Length == 1 ? keys[0] : null;
            if (key == null || !keys.Contains(key)) continue;
            var comparison = FollowUpEvaluator.CompareSignal(tracked, kind, key);
            var sources = signals.Where(s => s.Kind == kind && s.IdentityKey == key).Select(s => language.Get(s.Source switch
            {
                TrialSignalSource.EventWindow => "SignalSystemLog",
                TrialSignalSource.CrashDump => "DumpHeading",
                _ => "SignalInventory"
            })).Distinct();
            var title = language.Get(kind == TrialSignalKind.Module ? "SignalModule" : "TrialDisplay");
            var advice = kind != TrialSignalKind.Graphics ? "" : comparison.Status switch
            {
                TrialSignalStatus.Comparable when comparison.LateFailures > 0
                    => language.Format("TrialLateCount", comparison.LateFailures),
                TrialSignalStatus.Unknown when comparison.CompletedMeasured == 0 && comparison.ShortControls == 0
                    => language.Get("TrialMissing"),
                TrialSignalStatus.Comparable when comparison.FailedPresent > 0 && comparison.CompletedPresent == 0 &&
                    !comparison.PresentInShortControl
                    => language.Get("TrialLead"),
                _ => ""
            };
            var counts = language.Format("SignalCounts", comparison.FailedPresent, comparison.FailedMeasured,
                comparison.CompletedPresent, comparison.CompletedMeasured).Replace("0/0", "—", StringComparison.Ordinal);
            var explanation = comparison.Status == TrialSignalStatus.Comparable && advice.Length > 0
                ? "" : language.Get("Signal" + comparison.Status);
            var prefix = kind == TrialSignalKind.Graphics ? "" : title + " · " + string.Join(" / ", sources) +
                Environment.NewLine + counts + Environment.NewLine;
            var sample = comparison.FailedMeasured + comparison.CompletedMeasured < 20 ? language.Get("TrialSample") : "";
            var exclusions = comparison.ShortControls > 0 ? language.Format("TrialShortControls", comparison.ShortControls) : "";
            rows.Add(prefix + string.Join(" ", new[] { explanation, exclusions, advice, sample }
                    .Where(x => x.Length > 0)));
        }
        if (rows.Count == 0) return "";
        if (tracked.Changes.Count != 0)
            rows.Insert(0, language.Get(cohort.Any(s => s.EndUtc <= tracked.BoundaryUtc) ? "TrackBefore" : "TrackAfter"));
        return string.Join(Environment.NewLine, rows);
    }

    public string RepeatAdvice
    {
        get
        {
            // Use an actual comparable failure duration, not just the time of its first error.
            var example = Assessment?.ReferenceTrial;
            return example is null ? text.Get("TrialRepeat") :
                text.Format("TrialTarget", Duration(example.EndUtc - example.StartUtc));
        }
    }

    public TrialSession? LatestTrial { get; } = item is { Sessions.Count: > 0 } saved &&
        saved.Sessions[^1].StartUtc >= saved.BoundaryUtc ? saved.Sessions[^1] : null;
    public bool NeedsRead => LatestTrial is { LaunchUnverified: false, HasTechnicalCoverage: false };
    public string LatestReport => LatestTrial is { LaunchUnverified: false, Declaration: not TrialDeclaration.Unknown } latest
        ? text.Format("TrialReported", text.Get("Track" + latest.Declaration)) : "";

    public string StartAction => Assessment?.ReferenceTrial is { } example && example.Mode == TrialMode.Guided
        ? text.Format("CheckRepeat", Duration(example.EndUtc - example.StartUtc)) : text.Get("TrackGuided");

    public string Reason
    {
        get
        {
            if (item is null || Assessment is null) return "";
            if (Assessment.Reason == FollowUpReason.NoSession && item.Changes.Count == 0)
                return text.Get("CheckFromNow");
            if (Assessment.Reason == FollowUpReason.NoBaseline)
            {
                if (LatestTrial is { } trial && Assessment.Diary[trial] == TrialInclusion.Regular)
                    return text.Format("CheckQuiet", Duration(trial.EndUtc - trial.StartUtc));
                if (NeedsRead) return text.Get("CheckPending");
                return text.Get("CheckFromNow");
            }
            if (Assessment.Status == FollowUpStatus.NotObserved && Assessment.AfterCount == 1)
                return text.Get("CheckOnlyOne");
            return text.Get("Track" + Assessment.Reason);
        }
    }

    public string Interval(TrialSession trial)
    {
        var start = trial.StartUtc.ToLocalTime();
        var end = trial.EndUtc.ToLocalTime();
        var precise = end - start < TimeSpan.FromSeconds(1);
        var time = precise ? "HH:mm:ss.fff" : "T";
        var first = start.ToString("d", text.Culture) + " " + start.ToString(time, text.Culture);
        var last = end.ToString(time, text.Culture);
        if (start.Offset != end.Offset || start.Date != end.Date)
        {
            first += " " + start.ToString("zzz", text.Culture);
            last = end.ToString("d", text.Culture) + " " + last;
        }
        return first + " – " + last + " " + end.ToString("zzz", text.Culture);
    }

    public string Stamp(DateTimeOffset t) => t.ToLocalTime().ToString("G", text.Culture) +
        " " + t.ToLocalTime().ToString("zzz", text.Culture);
    public string Duration(TimeSpan elapsed) => elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromSeconds(1)
        ? "< 00:00:01" : elapsed.TotalHours >= 24
        ? elapsed.ToString(@"d\.hh\:mm\:ss", text.Culture) : elapsed.ToString(@"hh\:mm\:ss", text.Culture);

    private TrialRow Describe(TrialSession trial)
    {
        var decision = Assessment!.Diary[trial];
        var counted = decision is TrialInclusion.Affected or TrialInclusion.Regular;
        var pending = decision == TrialInclusion.Uncovered;
        var verdict = pending ? text.Get("TrialPendingLogs") : text.Get(counted ? "TrialIn" : "TrialOut") + " · " + text.Get(decision switch
        {
            TrialInclusion.Affected => "TrackVerified", TrialInclusion.Regular => "TrackCompleted",
            TrialInclusion.TooShort => "TrackTooBrief", TrialInclusion.NoLaunch => "TrialNoLaunch",
            TrialInclusion.Unmeasured => "TrackIncomplete", TrialInclusion.Contradictory => "TrackConflictingEvidence",
            _ => "TrialOther"
        });
        var occurrences = item!.Occurrences.Where(o => !trial.LaunchUnverified && o.AtUtc > trial.StartUtc && o.AtUtc <= trial.EndUtc).ToArray();
        var signals = occurrences.Select(o => text.Get(o.Match switch
            {
                TrialMatch.Original => "TrackVerified", TrialMatch.Different => "TrackChanged",
                TrialMatch.Conflict => "TrackConflictingEvidence", _ => "TrackUnknownSignature"
            }) + " · " + (o.EventId is { } id ? "#" + id.ToString(text.Culture) + " · " : "") + Stamp(o.AtUtc)).ToList();
        var display = trial.Signals.FirstOrDefault(x => x.IdentityKey == TrialSignal.DisplayResetKey);
        if (display?.FirstSeenUtc is { } time)
        {
            var qualifier = FollowUpEvaluator.DisplayTiming(item, trial, time) switch
            {
                TrialDisplayTiming.AtOrAfter => " · " + text.Get("TrialLate"),
                TrialDisplayTiming.Ambiguous => " · " + text.Get("CheckAmbiguous"),
                _ => ""
            };
            signals.Add("Display 4101 · " + Stamp(time) + qualifier);
        }
        var observed = trial.Mode == TrialMode.Process
            ? text.Get(trial.Observation == TrialObservation.Incomplete ? "TrackTimedOut" : "Track" + trial.Observation)
            : text.Get("TrackManual");
        var declaration = text.Get("TrackReported") + " · " + text.Get("Track" + trial.Declaration);
        return new(verdict + " · " + Duration(trial.LaunchUnverified ? TimeSpan.Zero : trial.EndUtc - trial.StartUtc),
            Interval(trial),
            text.Get("Track" + trial.Scenario) + " · " + declaration, string.Join(" · ", new[] { observed, trial.AppVersion,
                pending ? "" : text.Get(trial.HasTechnicalCoverage ? "CoverageComplete" : "CoverageNotChecked") }.Concat(signals)
                .Where(s => !string.IsNullOrEmpty(s))));
    }
}
