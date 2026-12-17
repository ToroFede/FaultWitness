using FaultWitness.Core;

namespace FaultWitness.App.Presentation;

public sealed record GuidedIncident(string Context, string Title, string First, string Second, string Interval,
    string Conclusion, string Advice, string Scope, bool CanFollow, string Command)
{
    public bool HasInterval => Interval.Length != 0;
    public bool HasPair => First.Length != 0;
    public bool HasScope => Scope.Length != 0;
}

public sealed partial class IncidentDetailPresentation
{
    // Use only the pair chosen by the assessment (including a manual peer selection).
    // No new search through other incidents or nearby records.
    public GuidedIncident? Guide
    {
        get
        {
            if (labels is null || Analysis is null) return null;
            var anchor = Incident.AnchorEvent;
            var imported = guidedImport || Incident.FromImportedReport || anchor.SourceType == SourceType.Imported ||
                Incident.SourceEvents.Any(e => e.SourceType == SourceType.Imported);
            var follow = !imported && CanFollow;
            var context = (imported ? Text["ImportedData"] : guidedOrigin) + " \u00B7 " + PriorityLabel;
            var title = Headline;
            var conclusion = ObservedSummary;
            var first = "";
            var second = "";
            var interval = "";
            var advice = imported ? Text["GuideDetailOrigin"] : follow ? Text["GuideDetailObserve"] : Text["GuideDetailRepeat"];
            var command = Text[follow ? "GuideDetailCheck" : "GuideDetailPrepare"];
            string Stamp(NormalizedEvent item)
            {
                var local = item.TimestampUtc.ToLocalTime();
                return local.ToString("G", labels.Culture) +
                    (TimeZoneInfo.Local.IsAmbiguousTime(local) ? local.ToString(" zzz", labels.Culture) : "");
            }

            if (Analysis.ConclusionKey == "DxBootGap" && Incident.SourceEvents.FirstOrDefault(e =>
                Analysis.SourceIds.Contains(e.Id) && e.Provider.Equals("Microsoft-Windows-WHEA-Logger", StringComparison.OrdinalIgnoreCase)) is { } warning)
            {
                title = Text["GuideDetailRestart"];
                var alert = Stamp(warning) + "  \u00B7  " + Text["GuideDetailWarning"];
                var boot = Stamp(anchor) + "  \u00B7  " + Text["GuideDetailBoot"];
                var gap = anchor.TimestampUtc - warning.TimestampUtc;
                (first, second) = gap >= TimeSpan.Zero ? (alert, boot) : (boot, alert);
                interval = labels.Format("GuideDetailGap", gap.Duration().TotalSeconds.ToString("0.#######", labels.Culture));
                conclusion = Text["GuideDetailUnknown"];
            }
            else if (Comparison is { } pair && Analysis.ComparisonPeer is { } peer)
            {
                title = Headline + " \u00B7 " + Text["GuideDetailPair"];
                first = FirstRole + "  \u00B7  " + Stamp(pair.EarlierSelected ? anchor : peer.AnchorEvent);
                second = SecondRole + "  \u00B7  " + Stamp(pair.EarlierSelected ? peer.AnchorEvent : anchor);
                interval = pair.SamePattern ? Recurrence : "";
                conclusion = Analysis.ConclusionKey switch
                {
                    "DxConflict" or "DxEarlierBuild" => Analysis.Conclusion,
                    "CompareMatch" when pair.SamePattern && pair.Rows.All(r => !r.Changed && !r.Unknown) => Text["GuideDetailMatch"],
                    _ => pair.Conclusion
                };
            }
            else
            {
                context += " \u00B7 " + RecordedAt;
                if (OfferTimeline && Analysis.ConclusionKey != "DxStopConflict")
                {
                    title = Text["GuideDetailRestart"];
                    conclusion = ObservedSummary + " " + Text["GuideDetailUnknown"];
                }
                else
                {
                    var limit = Analysis.ConclusionKey == "DxStopConflict" ? Analysis.Conclusion : Limitations.Count > 0 ? Limitations[0] : null;
                    if (!string.IsNullOrEmpty(limit)) conclusion += " " + limit;
                }
            }

            var scope = Scope;
            if (Analysis.PatternSize > 1)
                scope = (labels.Format("DxPatternSize", Analysis.PatternSize) + " " + scope).Trim();
            if (Analysis.HasCallbackException)
            {
                title = Headline;
                // The group note already locates the other crash outside the selected signature.
                var pairSummary = Analysis.ConclusionKey switch
                {
                    "CompareSeparate" when Analysis.PatternSize > 1 => "",
                    "CompareSeparate" => Text["TrackRelated"],
                    "CompareMatch" => Text["TrackPair"],
                    _ => Comparison is null ? "" : conclusion
                };
                conclusion = (pairSummary + " " + Analysis.Mechanism).Trim();
                advice = BestNextStep;
            }
            if (Incident.UnassignedReportCount > 0)
                scope = (scope + " " + labels.Format("GuidedUnassignedReports", Incident.UnassignedReportCount)).Trim();
            if (HasNoCoverage || CoverageRows.Any(row => row.IsLimited && row.Source.SourceType == anchor.SourceType &&
                    (row.Source.Channel is null || row.Source.Channel.Equals(anchor.Channel, StringComparison.OrdinalIgnoreCase))))
                scope = (scope + " " + Text["GuideDetailLimited"]).Trim();

            return new(context, title, first, second, interval, conclusion, advice,
                scope, follow, command);
        }
    }

    private string guidedOrigin = "";
    private bool guidedImport;
}
