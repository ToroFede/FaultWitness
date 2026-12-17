using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export;

public sealed partial class ReportExporter
{
    private static readonly JsonSerializerOptions SummaryJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    // Summary files are deliberately not event interchange files. Never serialize a scan,
    // a source record or a diagnostic presentation object into either summary format.
    private sealed record SummaryReport(string Origin, List<SummaryIncident> Incidents, string[] Coverage)
    {
        public string Json() => JsonSerializer.Serialize(new
        {
            ReportType = "FaultWitness.Summary.v1",
            Release = ReleaseIdentity.Name + " " + ReleaseIdentity.Product,
            Origin,
            Incidents,
            Coverage
        }, SummaryJsonOptions);

        public string Markdown(LocalizationService text)
        {
            var output = new StringBuilder("# FaultWitness — " + text.Get("SupportTitle") + "\n\n");
            output.AppendLine(Origin);
            if (Incidents.Count == 0) output.AppendLine(text.Get("NoIncidents"));
            foreach (var item in Incidents)
            {
                output.AppendLine("\n## " + item.Category);
                output.AppendLine(text.Format("EvidenceValue", item.EvidenceStrength));
                output.AppendLine("\n### " + text.Get("WhatHappened"));
                foreach (var observation in item.Observed) output.AppendLine("- " + observation);
                foreach (var assessment in item.Assessment)
                    output.AppendLine("- " + text.Get("Assessment") + ": " + assessment);
                foreach (var limitation in item.Limitations)
                    output.AppendLine("- " + text.Get("CannotConclude") + ": " + limitation);
                if (item.Scope is not null) output.AppendLine("- " + item.Scope);
                if (item.NextStep is not null)
                {
                    output.AppendLine("\n### " + text.Get("BestNextStep"));
                    output.AppendLine(item.NextStep);
                    if (item.Rationale is not null) output.AppendLine(text.Get("WhyThisTest") + " " + item.Rationale);
                }
            }
            output.AppendLine("\n## " + text.Get("SourceCoverage"));
            foreach (var row in Coverage.DefaultIfEmpty(text.Get("CoverageNotChecked"))) output.AppendLine("- " + row);
            return InertMarkdown(output.AppendLine().AppendLine(ReleaseIdentity.Name + " " + ReleaseIdentity.Product).ToString());
        }
    }

    private sealed record SummaryIncident(string Category, string EvidenceStrength, string[] Observed,
        string[] Assessment, string[] Limitations, string? Scope, string? NextStep, string? Rationale);

    private static bool IsImported(ScanResult result) => result.Coverage.Any(source => source.SourceType == SourceType.Imported) ||
        result.Incidents.Any(incident => incident.FromImportedReport || incident.AnchorEvent.SourceType == SourceType.Imported);

    private static EpisodeAssessment AssessForExport(Incident incident, ScanResult result, LocalizationService text,
        bool imported, EpisodeAssessment? selected, out bool scoped)
    {
        var dx = IncidentDifferential.Evaluate(incident, result, text);
        scoped = false;
        // A selected comparison belongs to the original analysis. Keep its interpretation,
        // never the peer's records, source references, timestamps or timeline.
        if (result.Incidents.Count == 1 && selected is { ComparisonPeer: not null } &&
            selected.SourceIds.Contains(incident.AnchorEvent.Id))
        {
            scoped = true;
            dx = dx with
            {
                ConclusionKey = selected.ConclusionKey,
                Conclusion = text.Get(selected.ConclusionKey),
                PriorityCheck = selected.PriorityCheck,
                CheckRationale = selected.CheckRationale,
                PatternSize = selected.PatternSize,
                CheckResult = text.Get("TrackScopeNote")
            };
        }
        return imported ? dx with { PriorityCheck = IncidentDifferential.ForReport(dx.PriorityCheck, text) } : dx;
    }

    private static SummaryReport ProjectSummary(ScanResult result, LocalizationService text, bool imported,
        EpisodeAssessment? selectedAssessment, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        imported |= IsImported(result);
        var incidents = new List<SummaryIncident>();
        foreach (var incident in result.Incidents)
        {
            token.ThrowIfCancellationRequested();
            var dx = AssessForExport(incident, result, text, imported, selectedAssessment, out var scoped);
            incidents.Add(ProjectIncident(incident, dx, scoped, text));
        }
        // Never forward provider names, paths, coverage details, channels or examination windows.
        var coverage = result.Coverage.Where(row => IsDiagnostic(row.SourceType) && Enum.IsDefined(row.State))
            .Select(row => text.Get("SourceType" + row.SourceType) + " · " + text.Get("Coverage" + row.State))
            .Distinct().ToArray();
        return new(text.Get(imported ? "ImportedData" : "LocalSystem"), incidents, coverage);
    }

    private static bool IsDiagnostic(SourceType type) => type is SourceType.EventLog or SourceType.Wer or
        SourceType.Reliability or SourceType.CrashArtifact or SourceType.Imported;

    private static SummaryIncident ProjectIncident(Incident incident, EpisodeAssessment dx, bool scoped, LocalizationService text)
    {
        // LocalizationService.Get falls back to the key itself. A key from an unrecognized
        // rule can contain arbitrary input, so it must resolve to a built-in translation.
        string? Label(string key) => text.Get(key) is { } label && label != key && text.IsResourceValue(label) ? label : null;
        var observed = new List<string>();
        var assessment = new List<string>();
        var limitations = new List<string>();
        var anchor = incident.AnchorEvent;
        if (IsDiagnostic(anchor.SourceType))
        {
            var source = text.Get("SourceType" + anchor.SourceType);
            if (anchor.SourceType == SourceType.EventLog && anchor.EventId is > 0 and <= ushort.MaxValue)
                source += " #" + anchor.EventId.ToString(CultureInfo.InvariantCulture);
            observed.Add(text.Get("EvidencePositive") + ": " + source);
        }
        foreach (var finding in incident.Findings.Where(item => item.Disposition != FindingDisposition.Suppressed))
        {
            if (dx.PatternSize > 1 && finding.ObservedKey == "rule.application.repeated_signature.observed") continue;
            if (Label(finding.ObservedKey) is { } observation) observed.Add(observation);
            if (Label(finding.NotEstablishedKey) is { } limit) limitations.Add(limit);
        }
        foreach (var evidence in incident.Evidence.Where(item => item.Kind is EvidenceKind.Negative or EvidenceKind.Unknown))
        {
            var family = evidence.Family.Split('.', 2)[0];
            var source = Enum.TryParse<SourceType>(family, out var type) && IsDiagnostic(type) ? text.Get("SourceType" + type) : "";
            var detail = Label(evidence.LocalizationKey);
            if (detail is not null) source += (source.Length == 0 ? "" : " · ") + detail;
            if (source.Length > 0) observed.Add(text.Get("Evidence" + evidence.Kind) + ": " + source);
        }
        if (dx.HasRecordedStopCode)
            foreach (var (_, code) in IncidentDifferential.StopCodes(incident))
                observed.Add(text.Get("DxStopCode") + $" · 0x{code:X8}");
        if (incident.Category == IncidentCategory.ApplicationCrash &&
            IncidentDifferential.Field(incident, "DetailExceptionCode") is { } codeValue &&
            dx.Mechanism.StartsWith(codeValue + " · ", StringComparison.Ordinal))
        {
            observed.Add(text.Get("DetailExceptionCode") + ": " + codeValue);
            assessment.Add(IncidentDiagnosticSummary.ExceptionMeaning(codeValue, text));
        }
        else if (text.IsResourceValue(dx.Mechanism) && dx.Mechanism != text.Get("NotAvailable") &&
            dx.Mechanism != text.Get("rule.application.crash.interpretation"))
            assessment.Add(dx.Mechanism);
        if (dx.PatternSize > 1) observed.Add(text.Format("DxPatternSize", dx.PatternSize));
        if (Label(dx.ConclusionKey) is { } conclusion && !limitations.Contains(conclusion)) assessment.Add(conclusion);
        return new(text.Get("Category" + incident.Category), text.Get("Strength" + incident.EvidenceStrength),
            observed.Distinct().ToArray(), assessment.Distinct().ToArray(), limitations.Distinct().ToArray(),
            scoped ? text.Get("TrackScopeNote") : null,
            text.IsResourceValue(dx.PriorityCheck) ? dx.PriorityCheck : null,
            text.IsResourceValue(dx.CheckRationale) ? dx.CheckRationale : null);
    }
}
