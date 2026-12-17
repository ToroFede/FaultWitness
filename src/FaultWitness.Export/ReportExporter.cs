using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export;

public sealed partial class ReportExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly Regex VersionIdentifier = new(@"\A[0-9]{1,5}(?:\.[0-9]{1,5}){1,3}\z", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string ToMarkdown(ScanResult result, ExportPrivacyOptions privacy, LocalizationService? translation = null, bool imported = false, EpisodeAssessment? selectedAssessment = null) =>
        ToMarkdownForPreview(result, privacy, translation, imported, selectedAssessment, CancellationToken.None);

    public static string ToMarkdownForPreview(ScanResult result, ExportPrivacyOptions privacy, LocalizationService? translation, bool imported, EpisodeAssessment? selectedAssessment, CancellationToken cancellationToken)
    {
        var language = translation ?? new LocalizationService();
        if (!privacy.Detailed)
            return ProjectSummary(result, language, imported, selectedAssessment, cancellationToken).Markdown(language);
        var header = new StringBuilder("# FaultWitness — " + language.Get("SupportTitle") + "\n\n");
        var text = new StringBuilder();
        var versions = new ExportVersions(privacy);
        if (imported || IsImported(result))
            header.AppendLine(language.Get("ImportedData"));
        else header.AppendLine(language.Get("LocalSystem") + ": " + Redact(RuntimeInformation.OSDescription, privacy) + "; " +
            language.Get("InventoryArchitecture") + ": " + RuntimeInformation.OSArchitecture + "; " +
            language.Get("InventoryProcessArchitecture") + ": " + RuntimeInformation.ProcessArchitecture);
        text.AppendLine(language.Get("DateRange") + ": " + IncidentDifferential.Stamp(result.StartedUtc, language) + " — " + IncidentDifferential.Stamp(result.FinishedUtc, language));
        foreach (var incident in result.Incidents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var summary = IncidentDiagnosticSummary.Build(ForMarkdown(incident, privacy), result.Coverage, language);
            text.AppendLine("\n## " + language.Get("Category" + incident.Category) + " — " + IncidentDifferential.Stamp(incident.AnchorEvent.TimestampUtc, language));
            var executable = summary.EssentialFacts.FirstOrDefault(f => f.Label == language.Get("DetailApplicationExecutable"));
            if (executable != null) text.AppendLine(executable.Value);
            text.AppendLine(incident.AnchorEvent.Provider + " · " + incident.AnchorEvent.EventId.ToString(language.Culture));
            text.AppendLine(language.Format("EvidenceValue", language.Get("Strength" + incident.EvidenceStrength)));
            var dx = AssessForExport(incident, result, language, imported, selectedAssessment, out _);
            text.AppendLine("\n### " + language.Get("WhatHappened"));
            foreach (var observation in summary.Findings.Select(item => item.Observed).DefaultIfEmpty(summary.ObservedSummary).Distinct())
                text.AppendLine("- " + observation);
            if (dx.PatternSize > 1) text.AppendLine("- " + language.Format("DxPatternSize", dx.PatternSize));
            if (!summary.Limitations.Contains(dx.Conclusion) && !summary.Interpretations.Contains(dx.Conclusion))
                text.AppendLine("- " + language.Get("Assessment") + ": " + dx.Conclusion);
            var crashContext = incident.Category == IncidentCategory.ApplicationCrash &&
                (dx.ComparisonPeer is not null || selectedAssessment is not null || dx.Mechanism.StartsWith("0x", StringComparison.Ordinal));
            foreach (var interpretation in summary.Interpretations.Append(dx.Mechanism).Distinct())
            {
                if (interpretation == language.Get("NotAvailable") || crashContext && interpretation == language.Get("rule.application.crash.interpretation")) continue;
                text.AppendLine("- " + language.Get("Assessment") + ": " + interpretation);
            }
            foreach (var limitation in summary.Limitations)
                text.AppendLine("- " + language.Get("CannotConclude") + ": " + limitation);
            if (dx.CheckResult.Length > 0) text.AppendLine("- " + dx.CheckResult);
            if (dx.PriorityCheck.Length > 0)
                text.AppendLine("\n### " + language.Get("BestNextStep") + "\n" + dx.PriorityCheck + "\n" + language.Get("WhyThisTest") + " " + dx.CheckRationale);
            foreach (var evidence in summary.EvidenceGroups.SelectMany(static group => group.Items)
                         .Where(item => item.Source.Kind != EvidenceKind.Positive || item.Source.SourceEvent is not { } source ||
                             source.Id != incident.AnchorEvent.Id || source.SourceType != incident.AnchorEvent.SourceType ||
                             source.Channel != incident.AnchorEvent.Channel || source.Provider != incident.AnchorEvent.Provider ||
                             source.EventId != incident.AnchorEvent.EventId || source.TimestampUtc != incident.AnchorEvent.TimestampUtc)
                         .DistinctBy(static item => (item.Source.Kind, item.Source.Family, item.Source.LocalizationKey, item.Description)))
            {
                text.AppendLine("- " + language.Get("Evidence" + evidence.Source.Kind) + ": " + evidence.Description);
            }
            text.AppendLine("\n### " + language.Get("DxTimeline"));
            foreach (var row in dx.Timeline)
                text.AppendLine("- " + row.Time + " · " + row.Offset + " · " + row.Source + " · " + row.Reason);
            if (dx.Hypotheses.Count > 0) text.AppendLine("\n### " + language.Get("DetailHypotheses"));
            foreach (var hypothesis in dx.Hypotheses)
            {
                text.AppendLine("- " + hypothesis.Explanation);
                text.AppendLine("  - " + language.Get("TrackFor") + ": " + hypothesis.Supporting);
                text.AppendLine("  - " + language.Get("TrackAgainst") + ": " + hypothesis.Contrary);
                text.AppendLine("  - " + language.Get("SourceCoverage") + ": " + hypothesis.Coverage);
            }
            if (summary.HasFacts) text.AppendLine("\n### " + language.Get("DetailDiagnosticFacts"));
            foreach (var fact in summary.EssentialFacts.Concat(summary.TechnicalFacts))
            {
                var value = fact.Value;
                if (privacy.RedactPersonalData &&
                    (fact.Label == language.Get("DetailApplicationVersion") || fact.Label == language.Get("DetailModuleVersion")) &&
                    VersionIdentifier.IsMatch(value))
                {
                    value = versions.Protect(value);
                }
                text.AppendLine("- " + fact.Label + ": " + value);
                if (fact.HasMeaning && dx.Mechanism != fact.Value + " · " + fact.Meaning) text.AppendLine("  - " + fact.InterpretationStatus + ": " + fact.Meaning);
            }
            text.AppendLine("\n### " + language.Get("DetailSourcesAndProvenance"));
            foreach (var source in summary.Sources)
            {
                text.AppendLine("- " + source.Heading);
                foreach (var detail in source.Details.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries))
                    text.AppendLine("  - " + detail);
            }
            foreach (var inspection in incident.DumpInspections)
            {
                var dump = summary.Dumps[inspection.ArtifactId];
                text.AppendLine("\n### " + language.Get("DumpHeading"));
                text.AppendLine("- " + dump.Format + " · " + dump.Status + " · " + dump.Association);
                if (inspection.Association == DumpAssociation.Confirmed)
                    foreach (var fact in dump.Facts) text.AppendLine("- " + fact);
                if (dump.Limit.Length > 0) text.AppendLine("- " + dump.Limit);
                text.AppendLine("- " + dump.NextStep);
            }
            text.AppendLine(ChangePresentation.ToMarkdown(versions.PrepareChanges(incident), language, privacy));
        }
        text.AppendLine("\n" + language.Get("RuleDatabase") + " · " + language.Get("DxTimeline") + " " + IncidentDifferential.RuleVersion);
        text.AppendLine("\n## " + language.Get("SourceCoverage"));
        var coverageRows = IncidentDiagnosticSummary.BuildCoverageRows(
            result.Coverage.Select(item => CleanCoverage(item, privacy)).ToArray(), language);
        if (coverageRows.Count == 0) text.AppendLine("- " + language.Get("CoverageNotChecked"));
        foreach (var source in coverageRows)
            text.AppendLine("- " + source.Name + (source.Source.Channel is null ? "" : "/" + source.Source.Channel) +
                ": " + source.State + ". " + source.Help);
        return InertMarkdown(header.ToString() + versions.Restore(Redact(text.ToString(), privacy)) + "\n" + ReleaseIdentity.Display + "\n");
    }

    public static string ToSupportMarkdown(ScanResult result, LocalizationService language, bool imported, string appVersion,
        string ruleVersion, EpisodeAssessment? selectedAssessment = null, ExportPrivacyOptions? privacy = null) =>
        ToSupportMarkdownForPreview(result, language, imported, appVersion, ruleVersion, selectedAssessment, CancellationToken.None, privacy);

    public static string ToSupportMarkdownForPreview(ScanResult result, LocalizationService language, bool imported, string appVersion,
        string ruleVersion, EpisodeAssessment? selectedAssessment, CancellationToken cancellationToken, ExportPrivacyOptions? privacy = null)
    {
        var markdown = ToMarkdownForPreview(result, privacy ?? new(), language, imported, selectedAssessment, cancellationToken);
        if (privacy?.Detailed != true) return markdown;
        return markdown + "\n" + language.Get("System") + ": " + language.Get(imported || IsImported(result) ? "ImportedData" : "LocalSystem") +
            "\n" + (appVersion == ReleaseIdentity.Display ? "" : SafeVersion(appVersion) + "\n") + language.Get("RuleDatabase") + ": " + SafeVersion(ruleVersion) + "\n";
    }

    private static string SafeVersion(string value) =>
        VersionIdentifier.IsMatch(value) ? value : InertMarkdown(Redact(value, new ExportPrivacyOptions()));

    public static string ToJson(ScanResult result, ExportPrivacyOptions privacy, LocalizationService? translation = null,
        bool imported = false, EpisodeAssessment? selectedAssessment = null) =>
        ToJsonForPreview(result, privacy, translation, imported, selectedAssessment, CancellationToken.None);

    public static string ToJsonForPreview(ScanResult result, ExportPrivacyOptions privacy, LocalizationService? translation,
        bool imported, EpisodeAssessment? selectedAssessment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!privacy.Detailed)
            return ProjectSummary(result, translation ?? new(), imported, selectedAssessment, cancellationToken).Json();
        var versions = new ExportVersions(privacy);
        var aliases = new ReportAliases(result);
        string Clean(string value) => Redact(value, privacy);
        var export = new
        {
            SchemaVersion = 2,
            ProductVersion = ReleaseIdentity.Product,
            BuildVersion = ReleaseIdentity.Build,
            result.StartedUtc,
            result.FinishedUtc,
            Coverage = result.Coverage.Select(row => CleanCoverage(row, privacy)),
            Incidents = result.Incidents.Select(incident => new
            {
                incident.Id,
                incident.StartTimeUtc,
                incident.EndTimeUtc,
                incident.Category,
                incident.Severity,
                EvidenceStrength = incident.EvidenceStrength.ToString(),
                Signature = privacy.RedactPersonalData ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(incident.Signature))) : incident.Signature,
                Findings = incident.Findings.Select(finding => new
                {
                    RuleId = Clean(finding.RuleId), Strength = finding.Strength.ToString(), finding.Disposition,
                    ObservedKey = Clean(finding.ObservedKey), InterpretationKey = Clean(finding.InterpretationKey),
                    NotEstablishedKey = Clean(finding.NotEstablishedKey), HypothesisKeys = finding.HypothesisKeys.Select(Clean),
                    FalsePositiveContract = finding.FalsePositiveContract.Select(Clean)
                }),
                Evidence = incident.Evidence.Select(evidence => new
                {
                    evidence.Kind, Family = Clean(evidence.Family), LocalizationKey = Clean(evidence.LocalizationKey),
                    ObservationId = evidence.ObservationId is null || !privacy.RedactPersonalData
                        ? evidence.ObservationId : CorrelationAlias(evidence.ObservationId)
                }),
                Changes = ChangePresentation.ToJsonModel(versions.PrepareChanges(incident), privacy),
                incident.Relations,
                Events = incident.SourceEvents.Select(source => SanitizeEvent(source, privacy, aliases)).Select(source => new
                {
                    source.Id,
                    source.SourceType,
                    source.Platform,
                    source.Severity,
                    source.ProcessId,
                    source.TimestampUtc,
                    source.Channel,
                    source.Provider,
                    source.EventId,
                    source.EventVersion,
                    source.Process,
                    source.Module,
                    source.Device,
                    source.Fields,
                    source.SourceReference,
                    RawXml = privacy.IncludeRawXml ? source.RawData : null
                })
            })
        };
        var json = JsonSerializer.Serialize(export, JsonOptions);
        return versions.Restore(json);
    }

    public static string ProtectSharedText(string input) => InertMarkdown(Redact(input, new ExportPrivacyOptions()));

    public static string ToHtml(ScanResult result, ExportPrivacyOptions privacy, LocalizationService? translation = null,
        bool imported = false, EpisodeAssessment? selectedAssessment = null) =>
        HtmlFromPreview(ToMarkdown(result, privacy, translation, imported, selectedAssessment));

    public static string HtmlFromPreview(string markdown)
    {
        var safe = WebUtility.HtmlEncode(markdown);
        return "<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" " +
            "content=\"default-src 'none'; style-src 'unsafe-inline'\"><title>FaultWitness Report</title></head>" +
            "<body><main><pre style=\"white-space:pre-wrap;overflow-wrap:anywhere\">" + safe + "</pre></main></body></html>";
    }

    public const int BundleEntryLimit = 8 * 1024 * 1024;

    public sealed class SupportBundle
    {
        internal SupportBundle(string markdown, string json) => (Summary, Events) = (markdown, json);
        public string Summary { get; }
        public string Events { get; }
    }

    public static SupportBundle PrepareBundle(ScanResult result, ExportPrivacyOptions privacy,
        LocalizationService? translation = null, bool imported = false, EpisodeAssessment? selectedAssessment = null) =>
        PrepareBundleForPreview(result, privacy, translation, imported, selectedAssessment, CancellationToken.None);

    public static SupportBundle PrepareBundleForPreview(ScanResult result, ExportPrivacyOptions privacy,
        LocalizationService? translation, bool imported, EpisodeAssessment? selectedAssessment, CancellationToken cancellationToken)
    {
        if (!privacy.Detailed)
        {
            var language = translation ?? new LocalizationService();
            var report = ProjectSummary(result, language, imported, selectedAssessment, cancellationToken);
            return CheckedBundle(report.Markdown(language), report.Json());
        }
        var summary = ToMarkdownForPreview(result, privacy, translation, imported, selectedAssessment, cancellationToken);
        var aliases = new ReportAliases(result);
        var records = result.Incidents.SelectMany(static incident => incident.SourceEvents).DistinctBy(static item => item.Id)
            .Select(source => SanitizeEvent(source, privacy, aliases)).Take(20_001).ToList();
        if (records.Count > 20_000) throw new InvalidDataException("BundleTooLarge");
        return CheckedBundle(summary, JsonSerializer.Serialize(records, JsonOptions));
    }

    private static SupportBundle CheckedBundle(string summary, string json)
    {
        if (Encoding.UTF8.GetByteCount(summary) > BundleEntryLimit || Encoding.UTF8.GetByteCount(json) > BundleEntryLimit)
            throw new InvalidDataException("BundleTooLarge");
        return new SupportBundle(summary, json);
    }

    public static Task CreateSupportBundleAsync(string destination, ScanResult result, ExportPrivacyOptions privacy,
        CancellationToken cancellationToken, LocalizationService? translation = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return WriteBundleAsync(destination, PrepareBundle(result, privacy, translation), cancellationToken);
    }

    public static async Task WriteBundleAsync(string destination, SupportBundle content, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, false))
            {
                foreach (var (name, data) in new[] { ("support-summary.md", content.Summary), ("events.json", content.Events) })
                {
                    var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                    entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    await using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    await writer.WriteAsync(data.AsMemory(), cancellationToken).ConfigureAwait(false);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, destination, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    internal static SourceCoverage CleanCoverage(SourceCoverage row, ExportPrivacyOptions privacy) => row with
    {
        Channel = row.Channel is null ? null : Redact(row.Channel, privacy),
        DetailKey = Redact(row.DetailKey, privacy)
    };

    private static NormalizedEvent SanitizeEvent(NormalizedEvent source, ExportPrivacyOptions privacy, ReportAliases? aliases = null)
    {
        string Clean(string value) => Redact(value, privacy);
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source.Fields)
        {
            if (source.SourceType == SourceType.CrashArtifact &&
                (key, value) is not (("DumpKind", "Kernel" or "Unknown") or ("ClassificationBasis", "DiscoveryLocation"))) continue;
            if (!privacy.RedactPersonalData) fields[key] = value;
            else if (PrivateFields.Contains(key)) fields[key] = "<redacted>";
            else if (aliases is not null && ReportFields.Contains(key, StringComparer.OrdinalIgnoreCase)) fields[key] = aliases.Replace(value);
            else if (CorrelationFields.Contains(key)) fields[key] = CorrelationAlias(value);
            else if (DiagnosticFields.Contains(key))
                fields[key] = IsVersionField(source, key) && VersionIdentifier.IsMatch(value) ? value : Clean(value);
        }
        // All supported machine field names must retain the same pseudonymous scope after sharing.
        if (privacy.RedactPersonalData && source.SourceType != SourceType.CrashArtifact)
        {
            fields.Remove("Computer");
            if (source.MachineScope() is { Length: > 0 } host) fields["Computer"] = CorrelationAlias(host);
        }
        return source with
        {
            Platform = Clean(source.Platform),
            Channel = source.Channel is null ? null : Clean(source.Channel),
            Provider = Clean(source.Provider),
            Process = source.Process is null ? null : Clean(source.Process),
            Module = source.Module is null ? null : Clean(source.Module),
            Device = source.Device is null || !privacy.RedactPersonalData ? source.Device : CorrelationAlias(source.Device),
            Fields = fields,
            SourceReference = privacy.RedactPersonalData ? $"record:{source.Id:N}" : source.SourceReference,
            RawData = source.SourceType != SourceType.CrashArtifact && privacy.IncludeRawXml && !privacy.RedactPersonalData ? source.RawData : null
        };
    }
}
