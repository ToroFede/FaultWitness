using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;
using FaultWitness.Rules;

namespace FaultWitness.App;

/// <summary>Readable evidence, without changing votes, source records or diagnostic conclusions.</summary>
public static class EvidencePresentation
{
    private static readonly IReadOnlyList<IDiagnosticRule> Rules = RuleCatalog.CreateDefault().ToArray();
    public static string FriendlyEvent(NormalizedEvent item, LocalizationService text)
    {
        if (DiagnosticFacts.IsVendor(item)) return text.Get("DisplayDriverEvent");
        var rule = Rules.FirstOrDefault(rule => rule.AppliesTo(item));
        return rule is null ? text.Format("ObservedSourceRecord", text.Get("SourceType" + item.SourceType), item.Provider)
            : text.Get("rule." + rule.RuleId + ".observed");
    }

    public static string Describe(Evidence evidence, IReadOnlyList<SourceCoverage> coverage, LocalizationService text)
    {
        if (evidence.Kind == EvidenceKind.Positive && evidence.SourceEvent is { } record)
        {
            var identity = string.Join(" · ", new[] { record.Process, record.Module }.Where(static value => !string.IsNullOrWhiteSpace(value)));
            return FriendlyEvent(record, text) + " · " + text.Get("SourceType" + record.SourceType) + " · " +
                record.TimestampUtc.ToLocalTime().ToString("T", text.Culture) + (identity.Length == 0 ? "" : " · " + identity);
        }
        return evidence.Kind == EvidenceKind.Unknown ? IncidentDiagnosticSummary.DescribeUnknownEvidence(evidence, coverage, text) :
            text.Get(evidence.LocalizationKey);
    }
}
