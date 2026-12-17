using System.ComponentModel;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;

namespace FaultWitness.App.Presentation;

public sealed record AlternativeExplanation(EpisodeHypothesis Hypothesis, string InFavor, string Against);

public sealed record PeerChoice(Incident Episode, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class IncidentDetailPresentation
{
    private ScanResult? report;
    private LocalizationService? labels;
    private IncidentDiagnosticProjection? projection;
    private IReadOnlySet<Guid>? matched;
    public EpisodeAssessment Analysis { get; private set; } = null!;
    public IReadOnlyList<PeerChoice> Choices { get; private set; } = [];
    public PeerChoice? CurrentPeer { get; private set; }
    public bool HasPeerChoice => Choices.Count > 1;
    public string ChooseLabel => labels?.Format("TrackChoose", Choices.Count) ?? "";
    public string Scope => Comparison is { } pair && matched?.Contains(Incident.Id) == true
        ? matched.Contains(pair.OtherId) ? Text["TrackInside"] : labels!.Format("TrackOutside", matched.Count)
        : string.Empty;
    public bool HasScope => Scope.Length != 0;
    public string FirstRole => Text[Comparison?.EarlierSelected == true ? "TrackSelected" : "TrackPeer"];
    public string SecondRole => Text[Comparison?.EarlierSelected == true ? "TrackPeer" : "TrackSelected"];
    public bool CanFollow { get; private set; }
    public bool ImportedOnly { get; private set; }
    public bool HasAnalysisResult => !string.IsNullOrEmpty(Analysis?.CheckResult);
    public IReadOnlyList<AlternativeExplanation> Alternatives => Analysis?.Hypotheses.Select(h =>
        new AlternativeExplanation(h, Text["TrackFor"], Text["TrackAgainst"])).ToArray() ?? [];
    public bool HasAlternatives => Analysis?.Hypotheses.Count > 0;
    public bool OfferTimeline => HasStory && Analysis.HasRecordedStopCode && Incident.Category == IncidentCategory.Power;
    public bool HasStory => Analysis?.Timeline.Count > 0;
    public bool ShowAssessment => Analysis is not null && (HasComparison || HasAlternatives ||
        Analysis.ConclusionKey.StartsWith("Dx", StringComparison.Ordinal));
    public bool UseFindingInterpretation => !ShowAssessment && !ShowMechanism;
    public string Why => Analysis?.CheckRationale ?? string.Empty;
    public string CheckResult => Analysis?.PatternSize > 1
        ? labels!.Format("DxPatternSize", Analysis.PatternSize) + Environment.NewLine + Analysis.CheckResult
        : Analysis?.CheckResult ?? string.Empty;
    public string Decision => ShowAssessment ? Analysis.Conclusion : string.Empty;
    public string Mechanism => HasNewMechanism ? Analysis.Mechanism : string.Empty;
    public bool HasNewMechanism => ShowMechanism &&
        !EssentialFacts.Any(f => f.HasMeaning && Analysis.Mechanism == f.Value + " · " + f.Meaning);
    public bool ShowMechanism => Incident?.Category == IncidentCategory.ApplicationCrash &&
        Analysis?.Mechanism.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true;

    private void InitializeAssessment(ScanResult result, IncidentDiagnosticProjection diagnostic,
        LocalizationService text, IReadOnlySet<Guid>? searchIds, bool imported)
    {
        (report, projection, labels, matched) = (result, diagnostic, text, searchIds);
        Analysis = IncidentDifferential.Evaluate(Incident, result, text);
        Comparison = CrashComparison.Create(Incident, result, diagnostic, text, Analysis);
        Choices = Comparison is null || Analysis.Peers.Count < 2 ? [] : Analysis.Peers.Select(peer =>
            new PeerChoice(peer, peer.AnchorEvent.TimestampUtc.ToLocalTime().ToString("G", text.Culture)
                + " " + peer.AnchorEvent.TimestampUtc.ToLocalTime().ToString("zzz", text.Culture)
                + "  ·  " + (IncidentDifferential.Field(peer, "DetailApplicationVersion") ?? text.Get("NotAvailable")))).ToArray();
        CurrentPeer = Choices.FirstOrDefault(c => c.Episode.Id == Comparison?.OtherId);
        CanFollow = FollowUpCase.Start(Incident, imported, DateTimeOffset.UtcNow) is not null;
        ImportedOnly = (imported || Incident.FromImportedReport) && Incident.Category is IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang;
    }

    public void ChoosePeer(PeerChoice choice)
    {
        if (choice == CurrentPeer || !Choices.Contains(choice) || report is null || labels is null || projection is null) return;
        var assessment = IncidentDifferential.Evaluate(Incident, report, labels, choice.Episode);
        if (CrashComparison.Create(Incident, report, projection, labels, assessment, choice.Episode) is not { } pair) return;
        CurrentPeer = choice;
        Analysis = assessment;
        Comparison = pair;
        BestNextStep = ImportedOnly ? IncidentDifferential.ForReport(assessment.PriorityCheck, labels) : assessment.PriorityCheck;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
