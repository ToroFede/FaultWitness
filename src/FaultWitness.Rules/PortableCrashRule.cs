using System.Globalization;
using FaultWitness.Core;

namespace FaultWitness.Rules;

/// <summary>One typed report anchors one occurrence. No attribution to a loaded module or nearby event.</summary>
internal sealed class PortableCrashRule : IDiagnosticRule
{
    public string RuleId => "portable.application.crash";
    public string Version => RuleCatalog.DatabaseVersion;
    public TimeSpan CorrelationWindow => TimeSpan.Zero;

    public bool AppliesTo(NormalizedEvent diagnosticEvent)
    {
        if (diagnosticEvent.SourceType != SourceType.EventLog || diagnosticEvent.ProcessId is not > 0 ||
            string.IsNullOrWhiteSpace(diagnosticEvent.Process) || diagnosticEvent.Process.Contains('|')) return false;
        var exception = diagnosticEvent.Field("ExceptionCode");
        return diagnosticEvent switch
        {
            { Platform: "Linux", Provider: "systemd-coredump", Channel: "journal", EventId: >= 1 and <= 64 } =>
                diagnosticEvent.Field("MessageId") == "fc2e22bc6ee647b6b90729ab34a250b1" &&
                exception == diagnosticEvent.EventId.ToString(CultureInfo.InvariantCulture),
            { Platform: "macOS", Provider: "com.apple.DiagnosticReports", Channel: "DiagnosticReports", EventId: 309 } =>
                diagnosticEvent.Field("Format") == "ips" && exception.Length is > 4 and <= 64 &&
                exception.StartsWith("EXC_", StringComparison.Ordinal) && exception != "EXC_CORPSE_NOTIFY" &&
                exception.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_'),
            _ => false
        };
    }

    // Case matters on Unix. A pattern describes the same named process and signal, never a shared cause.
    public string BuildSignature(NormalizedEvent diagnosticEvent) =>
        $"{diagnosticEvent.Platform}|{diagnosticEvent.Process}|{diagnosticEvent.Field("ExceptionCode")}";

    public Finding Evaluate(NormalizedEvent anchor, IReadOnlyList<NormalizedEvent> nearbyEvents) =>
        new(RuleId, Version, FindingDisposition.Significant, EvidenceStrength.Moderate,
            "rule.application.crash.observed", "rule.application.crash.interpretation",
            "rule.application.crash.not_established", [], ["action.ApplicationCrash.investigate"],
            ["signal_root_cause", "loaded_module_root_cause", "same_process_same_cause"]);

    public IEnumerable<Evidence> CoverageEvidence(NormalizedEvent anchor, RuleContext context) =>
        context.Coverage.Where(item => item.State != CoverageState.Complete).Select(item =>
            new Evidence(EvidenceKind.Unknown, $"{item.SourceType}.{item.Channel}",
                "evidence.source.unknown", $"{item.SourceType}/{item.Channel}:{item.State}"));
}
