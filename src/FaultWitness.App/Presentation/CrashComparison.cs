using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;

namespace FaultWitness.App.Presentation;

public sealed record CrashField(string Name, string Earlier, string Later, string State, bool Changed, bool Unknown);

/// <summary>Read-only comparison within one analysis. A pair never alters grouping, severity or exported evidence.</summary>
public sealed record CrashComparison(string Title, string Earlier, string Later, string EarlierSource, string LaterSource,
    IReadOnlyList<CrashField> Rows, string Conclusion, string FollowUp, bool SamePattern)
{
    internal const string Action = "action.ApplicationCrash.investigate";

    public bool EarlierSelected { get; init; }
    public Guid OtherId { get; init; }
    public string Explanation { get; init; } = string.Empty;

    internal static CrashComparison? Create(Incident selected, ScanResult result, IncidentDiagnosticProjection diagnostic,
        LocalizationService text, EpisodeAssessment? assessment = null, Incident? requested = null)
    {
        if (selected.Category != IncidentCategory.ApplicationCrash) return null;
        if (assessment is null || requested is not null && assessment.ComparisonPeer?.Id != requested.Id)
            assessment = IncidentDifferential.Evaluate(selected, result, text, requested);
        var peers = assessment.Peers;
        if (peers.Count == 0) return null;
        var peer = requested is null ? assessment.ComparisonPeer : peers.FirstOrDefault(i => i.Id == requested.Id);
        if (peer is null) return null;
        var earlierSelected = selected.AnchorEvent.TimestampUtc < peer.AnchorEvent.TimestampUtc;
        var (left, right) = earlierSelected ? (selected, peer) : (peer, selected);
        var (first, last) = (left.AnchorEvent, right.AnchorEvent);
        var sameSignature = selected.Signature == peer.Signature;
        var samePattern = sameSignature && result.Patterns.Any(p =>
            p.Category == selected.Category && p.Signature == selected.Signature &&
            p.IncidentIds.Contains(selected.Id) && p.IncidentIds.Contains(peer.Id));
        var module = Row("DetailFaultingModule");
        if (!samePattern && (module.Unknown || module.Changed)) return null;
        List<CrashField> rows = [Row("DetailApplicationVersion"), module,
            Row("DetailModuleVersion", module.Unknown || module.Changed), Row("DetailExceptionCode")];
        if (IncidentDifferential.ComparableOffset(left, right) is { } offset)
            rows.Add(Compare("DetailFaultOffset", offset.First, offset.Second));
        if (rows.All(row => row.Unknown)) return null;
        var version = rows[0].Changed ? rows[0] : rows[2];
        var versionOnly = version.Changed && rows.Count(r => r.Changed) == 1 && !rows.Any(r => r.Unknown);
        var changed = rows.Any(r => r.Changed);
        var partial = rows.Any(r => r.Unknown);
        var conclusion = versionOnly ? text.Format("CompareVersionChange", version.Name, version.Earlier, version.Later)
            : assessment.Conclusion;
        return new(text.Get("CompareCrashes"),
            Stamp(first), Stamp(last), Source(first), Source(last), rows, conclusion,
            text.Get(rows[3].Changed ? "CompareCheckChange" : versionOnly ? "CompareCheckVersion" :
                partial || changed ? "CompareCheckSources" : "CompareCheckContext"), samePattern)
        {
            EarlierSelected = earlierSelected, OtherId = peer.Id,
            Explanation = assessment.PatternSize > 1 ? text.Format("DxPatternSize", assessment.PatternSize)
                : sameSignature ? text.Get("TrackPair")
                : assessment.ConclusionKey is "CompareSeparate" or "DxEarlierBuild" ? text.Get("TrackRelated") : ""
        };

        string Stamp(NormalizedEvent item) => item.TimestampUtc.ToLocalTime().ToString("G", text.Culture) +
            "  " + item.TimestampUtc.ToLocalTime().ToString("zzz", text.Culture);
        string Source(NormalizedEvent item) => text.Get("SourceType" + item.SourceType) + " · " + item.EventId.ToString(text.Culture);
        CrashField Row(string key, bool incomparable = false) => Compare(key,
            IncidentDifferential.Field(left, key), IncidentDifferential.Field(right, key), incomparable);
        CrashField Compare(string key, string? a, string? b, bool incomparable = false)
        {
            var unknown = incomparable || a is null || b is null;
            var differs = !unknown && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            var missing = text.Get("NotAvailable");
            return new(text.Get(key), a ?? missing, b ?? missing,
                text.Get(unknown ? "CompareUnknown" : differs ? "CompareChanged" : "CompareSame"), differs, unknown);
        }
    }
}
