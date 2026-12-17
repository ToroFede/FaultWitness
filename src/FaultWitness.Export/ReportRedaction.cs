using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FaultWitness.Core;

namespace FaultWitness.Export;

public sealed partial class ReportExporter
{
    // Unknown keys can themselves contain personal data. Only transport the facts used
    // for classification and explanation. Never copy free text, raw XML or dump bytes.
    private static readonly HashSet<string> DiagnosticFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppVersion", "ModuleVersion", "FaultingApplicationVersion", "FaultingModuleVersion",
        "ModuleRole", "ModuleTrust", "ExceptionCode", "FaultOffset", "ExceptionOffset", "FaultingModuleOffset",
        "AppName", "ApplicationName", "FaultingApplicationName", "ModuleName", "FaultingModuleName", "FaultModuleName",
        "EventName", "EventType", "EventIdentifier", "Format", "LiveKernelCode", "BugcheckCode", "MessageId",
        "TimestampBasis", "OriginalChannel", "OriginalRecordId", "ProcessCreationTime", "ProcessId", "PID",
        "WERBucket", "Bucket", "ReportStatus", "ServiceName", "param1", "Vendor", "DriverProvider",
        "DumpKind", "ClassificationBasis", "ApicId", "Bank", "Bus", "Component", "ErrorSeverity",
        "ErrorSource", "ErrorType", "Function", "MCABank", "MCiStatus", "MciStat", "PhysicalAddress",
        "PhysicalAddressMask", "PortType", "Segment", "P1", "P2", "P5", "Sig[0].Value",
        "Sig[1].Value", "Sig[4].Value", "Sig[6].Value", "Sig[7].Value"
    };

    private static readonly HashSet<string> PrivateFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "UserName", "User", "Account", "ComputerName", "MachineName", "HostName", "Path", "Email",
        "Address", "IPAddress", "SerialNumber", "CommandLine", "Sid", "UserSid", "FileName", "DumpPath"
    };

    private static bool IsVersionField(NormalizedEvent source, string key) => key.ToUpperInvariant() switch
    {
        "APPVERSION" or "MODULEVERSION" or "FAULTINGAPPLICATIONVERSION" or "FAULTINGMODULEVERSION" => true,
        "P2" or "P5" or "SIG[1].VALUE" or "SIG[4].VALUE" =>
            source.Field("EventName").Equals("APPCRASH", StringComparison.OrdinalIgnoreCase) ||
            source.Field("EventType").Equals("APPCRASH", StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    // Preserve equality and conflicts across observations without exporting original values.
    private static readonly HashSet<string> CorrelationFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "Computer", "Device", "DeviceName", "DeviceInstanceId", "ReportId", "ReportIdentifier",
        "IntegratorReportId", "AppPath"
    };

    private static string CorrelationAlias(string value)
    {
        value = value.Trim();
        if (value.Length == 0 || value.StartsWith('<')) return "";
        if (value.Length == 68 && value.StartsWith("ref-", StringComparison.Ordinal) && value[4..].All(char.IsAsciiHexDigit))
            return value;
        if (Guid.TryParse(value, out var guid))
        {
            if (guid == Guid.Empty) return "";
            value = guid.ToString("N");
        }
        return "ref-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant())));
    }

    // The presentation layer takes basenames for application and module labels. Remove private
    // paths before that projection so even a personal filename cannot reappear in the summary.
    private static Incident ForMarkdown(Incident incident, ExportPrivacyOptions privacy)
    {
        NormalizedEvent Project(NormalizedEvent source)
        {
            if (source.SourceType == SourceType.CrashArtifact)
                return SanitizeEvent(source, privacy) with { SourceReference = "record:" + source.Id.ToString("N") };
            if (!privacy.RedactPersonalData) return source;
            var safe = SanitizeEvent(source, privacy);
            var fields = new Dictionary<string, string>(safe.Fields, StringComparer.OrdinalIgnoreCase);
            foreach (var key in ReportFields)
            {
                var label = source.Field(key);
                // Keep descriptive report labels, but never render a global report UUID.
                if (label.Length > 0 && !Guid.TryParse(label, out _)) fields[key] = Redact(label, privacy);
            }
            return safe with
            {
                Fields = fields,
                SourceReference = source.SourceReference.StartsWith("import:", StringComparison.OrdinalIgnoreCase)
                    ? safe.SourceReference : Redact(source.SourceReference, privacy)
            };
        }

        return incident with
        {
            AnchorEvent = Project(incident.AnchorEvent),
            SourceEvents = incident.SourceEvents.Select(Project).ToArray()
        };
    }

    private static readonly string[] ReportFields = ["ReportId", "ReportIdentifier", "IntegratorReportId"];

    // A delayed WER pairing requires a genuine GUID on both sides. Scope the replacement
    // to the exported observations, independent of ordering, file format or preview time.
    private sealed class ReportAliases(ScanResult scan)
    {
        private readonly Lazy<byte[]> scope = new(() =>
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData("FaultWitness.WER.v1"u8);
            foreach (var id in scan.Incidents.SelectMany(i => i.SourceEvents).Select(e => e.Id).Distinct().Order())
                hash.AppendData(id.ToByteArray());
            return hash.GetHashAndReset();
        });

        public string Replace(string value)
        {
            // An invalid alternate must still block pairing. Dropping it would promote
            // an ambiguous record to a match when its primary identifier is valid.
            if (!Guid.TryParse(value, out var id))
            {
                if (string.IsNullOrWhiteSpace(value)) return value.Length == 0 ? "" : " ";
                return CorrelationAlias(value) is { Length: > 0 } alias ? alias : "<redacted>";
            }
            if (id == Guid.Empty) return Guid.Empty.ToString();
            var digest = HMACSHA256.HashData(scope.Value, id.ToByteArray());
            return new Guid(digest.AsSpan(0, 16)).ToString();
        }
    }

    // Only dotted values in explicit version fields can bypass IP redaction. Generate
    // unpredictable tokens per export, and restore them in one pass on the final text.
    private sealed class ExportVersions(ExportPrivacyOptions privacy)
    {
        private readonly Dictionary<string, string> protectedValues = new(StringComparer.Ordinal);
        private static readonly Regex Token = Pattern(@"FWVERSION[0-9a-f]{32}END");

        internal string Protect(string value)
        {
            var token = "FWVERSION" + Guid.NewGuid().ToString("N") + "END";
            protectedValues.Add(token, value);
            return token;
        }

        internal string Restore(string report) => protectedValues.Count == 0 ? report :
            Token.Replace(report, match => protectedValues.GetValueOrDefault(match.Value, match.Value));

        internal Incident PrepareChanges(Incident incident)
        {
            if (!privacy.RedactPersonalData || incident.RelatedChanges.Count == 0) return incident;
            string? Version(string? value) => value is not null && VersionIdentifier.IsMatch(value) ? Protect(value) : value;
            return incident with
            {
                RelatedChanges = incident.RelatedChanges.Select(related => related with
                {
                    ReasonKey = Redact(related.ReasonKey, privacy),
                    Change = related.Change with
                    {
                        PreviousValue = Version(related.Change.PreviousValue),
                        NewValue = Version(related.Change.NewValue)
                    }
                }).ToArray()
            };
        }
    }

    private static readonly Regex PathText = Pattern(
        @"(?:\b[a-z]:[\\/]|\\\\|/(?:Users|home|root|Volumes|private|var|tmp)/|(?:^|[\s=:('""|.])(?:/|~[\\/]))[^\s""<>|·][^\r\n""<>|·]*");
    private static readonly Regex Network = Pattern(
        @"\b(?:[0-9]{1,3}\.){3}[0-9]{1,3}\b|[0-9a-f:]*::[0-9a-f:.]*(?:%[\w.-]+)?|(?:[0-9a-f]{1,4}:){3,7}[0-9a-f]{1,4}(?:%[\w.-]+)?");
    private static readonly Regex PrivateText = Pattern(
        @"[\w.+-]+@[\w.-]+\.[a-z]{2,}|\bS-1-\d+(?:-\d+){2,}|\b(?:password|token|secret|api.?key|computer(?:name)?|machine(?:name)?|host(?:name)?|user(?:name)?|account|credential|serial(?:number)?)\s*[""']?\s*[:=]\s*[^\r\n,;·]+");
    private static readonly Regex Identifier = Pattern(
        @"\b(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}\b|\b[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\b|\b(?:PCI|USB|HID|DISPLAY|ACPI|SCSI|STORAGE)\\[^\s,;]+");
    private static readonly Regex External = Pattern(
        @"\b(?:[a-z][a-z0-9+.-]{1,30}://|mailto:|data:|javascript:|www\.)[^\s<>]+|//[a-z0-9.-]+\.[a-z]{2,}[^\s<>]*");
    private static readonly Regex Markup = Pattern(@"<[/!a-z][^>]*>|\]\s*[(\[]|!\[|^\s{0,3}\[[^\r\n\]]+\]:");

    private static Regex Pattern(string expression) => new(expression, RegexOptions.NonBacktracking | RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromSeconds(2));

    internal static string InertMarkdown(string input) => Markup.Replace(External.Replace(input, "[link]"),
        match => match.Value is "<redacted>" or "<redacted-ip>" or "<redacted-computer>" ? match.Value : "[text]");

    internal static string Redact(string input, ExportPrivacyOptions privacy)
    {
        if (!privacy.RedactPersonalData) return input;
        var output = PathText.Replace(input, "<redacted>");
        output = PrivateText.Replace(output, "<redacted>");
        output = Identifier.Replace(output, "<redacted>");
        output = Network.Replace(output, match => IPAddress.TryParse(match.Value, out _) ? "<redacted-ip>" : match.Value);
        output = output.Replace(Environment.MachineName, "<redacted-computer>", StringComparison.OrdinalIgnoreCase);
        return InertMarkdown(output);
    }
}
