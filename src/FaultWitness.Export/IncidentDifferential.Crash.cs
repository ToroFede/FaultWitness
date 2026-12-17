using System.Globalization;
using System.Runtime.CompilerServices;
using FaultWitness.Core;

namespace FaultWitness.Export;

public static partial class IncidentDifferential
{
    private sealed record DiagnosticValue(string? Value, bool Conflict);
    private sealed record CrashProfile(DiagnosticValue App, DiagnosticValue AppVersion, DiagnosticValue Module, DiagnosticValue ModuleVersion,
        DiagnosticValue Code, Version? Build, string Machine, string AppPath, string Report, string OriginalRecord, string OriginalChannel, HashSet<Guid> Records)
    {
        public bool HasConflict => App.Conflict || AppVersion.Conflict || Module.Conflict || ModuleVersion.Conflict || Code.Conflict;
    }
    private static readonly ConditionalWeakTable<Incident, CrashProfile> Profiles = new();

    // Scans are immutable snapshots. Keep the executable index only while the result is in use.
    private sealed class CrashIndex(ScanResult result)
    {
        public ILookup<string, Incident> ByExecutable { get; } = result.Incidents.Where(Eligible)
            .ToLookup(i => Name(i.AnchorEvent.Process) ?? "", StringComparer.OrdinalIgnoreCase);
        public ILookup<Guid, RecurringPattern> ByMember { get; } = result.Patterns
            .Where(p => p.Category == IncidentCategory.ApplicationCrash)
            .SelectMany(p => p.IncidentIds.Distinct().Select(id => (id, p))).ToLookup(x => x.id, x => x.p);
    }
    private static readonly ConditionalWeakTable<ScanResult, CrashIndex> Indices = new();

    public static string? Field(Incident incident, string key)
    {
        var facts = Profile(incident);
        return key switch
        {
            "DetailApplicationExecutable" => facts.App.Value,
            "DetailApplicationVersion" => facts.AppVersion.Value,
            "DetailFaultingModule" => facts.Module.Value,
            "DetailModuleVersion" => facts.ModuleVersion.Value,
            "DetailExceptionCode" => facts.Code.Value,
            _ => null
        };
    }

    private static CrashProfile Profile(Incident incident) => Profiles.GetValue(incident, static i =>
    {
        var records = i.SourceEvents.Prepend(i.AnchorEvent).Where(e => SameEpisode(i, e)).DistinctBy(e => e.Id).ToArray();
        var dumps = Confirmed(i).Select(d => d.Metadata!).ToArray();
        var modules = dumps.Select(d => d.FindExceptionModule()).OfType<DumpModule>().ToArray();
        var appVersion = Values(records.Select(e => ParseVersion(First(e, "AppVersion", "FaultingApplicationVersion", "Sig[1].Value"))));
        var a = i.AnchorEvent;
        return new CrashProfile(
            Values(records.Select(e => Name(e.Process ?? First(e, "AppName", "ApplicationName", "FaultingApplicationName")))),
            appVersion,
            Values(records.Select(e => Name(e.Module ?? First(e, "FaultModuleName", "ModuleName", "FaultingModuleName"))).Concat(modules.Select(m => Name(m.Name)))),
            Values(records.Select(e => ParseVersion(First(e, "ModuleVersion", "FaultingModuleVersion", "Sig[4].Value")))
                .Concat(modules.Select(m => m.Version?.ToString()))),
            Values(records.Select(e => HexCode(First(e, "ExceptionCode", "Sig[6].Value")))
                .Concat(dumps.Select(d => d.Exception is { } exception ? $"0x{exception.Code:X8}" : null))),
            Version.TryParse(appVersion.Value, out var build) ? build : null, a.MachineScope(),
            First(a, "AppPath"), ReportId(a), a.Field("OriginalRecordId"), a.Field("OriginalChannel"),
            i.SourceEvents.Select(e => e.Id).Append(a.Id).ToHashSet());
    });

    private static DiagnosticValue Values(IEnumerable<string?> source)
    {
        var values = source.Where(v => v is not null).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return new(values.Length == 1 ? values[0] : null, values.Length > 1);
    }

    private static bool PrecedesNewBuild(Incident a, Incident b)
    {
        var older = Profile(a.AnchorEvent.TimestampUtc < b.AnchorEvent.TimestampUtc ? a : b);
        var newer = Profile(a.AnchorEvent.TimestampUtc < b.AnchorEvent.TimestampUtc ? b : a);
        return !older.HasConflict && !newer.HasConflict && older.Build is { } first &&
            newer.Build is { } second && first < second &&
            KnownEqual(older.Module, newer.Module) && KnownEqual(older.ModuleVersion, newer.ModuleVersion) && KnownEqual(older.Code, newer.Code);
    }

    private static bool KnownEqual(DiagnosticValue a, DiagnosticValue b) => a.Value is not null && Eq(a.Value, b.Value);
    private static bool KnownDifferent(DiagnosticValue a, DiagnosticValue b) =>
        a.Value is not null && b.Value is not null && !Eq(a.Value, b.Value);

    // A group describes the scan. A comparison describes the two selected episodes only.
    private static string PairConclusion(Incident first, Incident second)
    {
        var a = Profile(first);
        var b = Profile(second);
        if (a.HasConflict || b.HasConflict) return "DxConflict";
        if (PrecedesNewBuild(first, second)) return "DxEarlierBuild";
        if (KnownDifferent(a.AppVersion, b.AppVersion) || KnownDifferent(a.Module, b.Module) ||
            KnownDifferent(a.ModuleVersion, b.ModuleVersion) || KnownDifferent(a.Code, b.Code))
            return first.Signature == second.Signature ? "CompareChanges" : "CompareSeparate";
        // A missing WER bucket or version can prevent exact grouping without proving a difference.
        if (first.Signature != second.Signature || !KnownEqual(a.AppVersion, b.AppVersion) ||
            !KnownEqual(a.Module, b.Module) || !KnownEqual(a.ModuleVersion, b.ModuleVersion) || !KnownEqual(a.Code, b.Code))
            return "ComparePartial";
        return ComparableOffset(first, second) is { } offsets && offsets.First != offsets.Second
            ? "CompareChanges" : "CompareMatch";
    }

    private static bool Eq(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string First(NormalizedEvent e, params string[] keys) =>
        keys.Select(e.Field).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";
    private static string? ParseVersion(string value) => Version.TryParse(value, out var version) ? version.ToString() : null;

    private static string? Name(string? value)
    {
        var name = value?.Trim().Trim('"').Replace('\\', '/').Split('/')[^1];
        return name is { Length: > 0 and <= 128 } && !Eq(name, "unknown") && !Eq(value, "n/a") && !Eq(name, "-") &&
            name.All(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format && c is not (':' or '<' or '>' or '[' or ']' or '?'))
            ? name : null;
    }

    private static string? HexCode(string value)
    {
        var digits = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value;
        return digits.Length == 8 && uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) &&
            code != 0 ? $"0x{code:X8}" : null;
    }

    private static bool Eligible(Incident i) => i.Category == IncidentCategory.ApplicationCrash &&
        Eq(i.AnchorEvent.Platform, "Windows") && !Eq(i.AnchorEvent.Field("TimestampBasis"), "FileWriteTime") &&
        i.Findings.Any(f => f.Disposition is not (FindingDisposition.Expected or FindingDisposition.Suppressed));

    private static bool HostConflict(NormalizedEvent a, NormalizedEvent b) => !Eq(a.MachineScope(), b.MachineScope());

    private static bool SharesRecord(Incident a, Incident b) => a.AnchorEvent.Id == b.AnchorEvent.Id ||
        a.SourceEvents.Any(e => e.Id == b.AnchorEvent.Id || b.SourceEvents.Any(o => e.Id == o.Id)) ||
        b.SourceEvents.Any(e => e.Id == a.AnchorEvent.Id);

    private static string ReportId(NormalizedEvent e)
    {
        var value = First(e, "ReportId", "ReportIdentifier", "IntegratorReportId");
        if (value.StartsWith('<') || Eq(value, "unknown")) return "";
        return Guid.TryParse(value, out var id) ? id == Guid.Empty ? "" : id.ToString("N") : value;
    }

    private static bool Mirrors(NormalizedEvent left, CrashProfile a, NormalizedEvent right, CrashProfile b) =>
        a.Report is { Length: > 0 } report && Eq(report, b.Report) ||
        a.OriginalRecord is { Length: > 0 } record && Eq(record, b.OriginalRecord) &&
        a.OriginalChannel is { Length: > 0 } channel && Eq(channel, b.OriginalChannel) &&
        Eq(left.Provider, right.Provider) && left.EventId == right.EventId &&
        (left.SourceType == SourceType.Reliability) != (right.SourceType == SourceType.Reliability);

    private static Incident[] CrashPeers(Incident selected, ScanResult result, out HashSet<Guid>? group)
    {
        group = null;
        if (!Eligible(selected) || Profile(selected).App.Value is null) return [];
        var index = Indices.GetValue(result, static scan => new(scan));
        var groups = index.ByMember[selected.Id].Take(2).ToArray();
        if (groups.Length > 1 || groups.Any(p => p.Signature != selected.Signature)) return [];
        var members = group = groups.FirstOrDefault()?.IncidentIds.ToHashSet();
        var a = selected.AnchorEvent;
        var facts = Profile(selected);
        bool Compatible(Incident i)
        {
            var b = i.AnchorEvent;
            var other = Profile(i);
            if (i.Id == selected.Id || a.TimestampUtc == b.TimestampUtc ||
                !Eq(facts.Machine, other.Machine) ||
                facts.AppPath.Length > 0 && other.AppPath.Length > 0 && !Eq(facts.AppPath, other.AppPath) ||
                Mirrors(a, facts, b, other) || facts.Records.Overlaps(other.Records))
                return false;
            return KnownEqual(facts.App, other.App) && (members?.Contains(i.Id) == true && selected.Signature == i.Signature ||
                KnownEqual(facts.Module, other.Module));
        }
        // Tied anchors cannot be selected by chronology. Repeated copies of an incident are one candidate.
        return index.ByExecutable[facts.App.Value!].Where(Compatible).DistinctBy(i => i.Id).DistinctBy(i => i.AnchorEvent.Id)
            .GroupBy(i => i.AnchorEvent.TimestampUtc)
            .Where(g => g.Count() == 1).Select(g => g.First()).OrderBy(i => i.AnchorEvent.TimestampUtc > a.TimestampUtc)
            .ThenBy(i => (i.AnchorEvent.TimestampUtc - a.TimestampUtc).Duration()).ToArray();
    }

    /// <summary>Relative addresses are comparable only for positively identified images.</summary>
    public static (string First, string Second)? ComparableOffset(Incident first, Incident second)
    {
        var a = ImageOffset(first);
        var b = ImageOffset(second);
        if (a is null || b is null || !Eq(a.Value.Image, b.Value.Image) || Profile(first).HasConflict || Profile(second).HasConflict)
            return null;
        return ($"0x{a.Value.Offset:X}", $"0x{b.Value.Offset:X}");
    }

    private static (string Image, ulong Offset)? ImageOffset(Incident incident)
    {
        var values = new List<(string Image, ulong Offset)>();
        foreach (var dump in Confirmed(incident))
        {
            var data = dump.Metadata!;
            if (data.FindExceptionModule() is not { PeTimestamp: > 0, Size: > 0 } m || Name(m.Name) is not { } module ||
                data.ProcessArchitecture is null) continue;
            values.Add(($"{module}|{m.PeTimestamp:X}|{m.Size:X}|{data.ProcessArchitecture}|{m.Version}", data.Exception!.Address - m.BaseAddress));
        }
        var unique = values.Distinct().Take(2).ToArray();
        if (unique.Length > 0) return unique.Length == 1 ? unique[0] : null;
        var facts = Profile(incident);
        if (facts.Module.Value is not { } name || facts.ModuleVersion.Value is not { } version) return null;
        foreach (var e in incident.SourceEvents.Prepend(incident.AnchorEvent).Where(e => SameEpisode(incident, e)))
        {
            var timestamp = First(e, "ModuleTimeStamp", "FaultingModuleTimeStamp", "Sig[5].Value");
            var offset = First(e, "FaultingModuleOffset", "ExceptionOffset", "FaultOffset", "Sig[7].Value");
            if (TryHex(timestamp, out var stamp) && stamp is > 0 and <= uint.MaxValue && TryHex(offset, out var address))
                values.Add(($"{name}|{version}|{stamp:X}", address));
        }
        unique = values.Distinct().Take(2).ToArray();
        return unique.Length == 1 ? unique[0] : null;
    }

    private static bool TryHex(string value, out ulong hex) => ulong.TryParse(
        value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value,
        NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hex);
}
