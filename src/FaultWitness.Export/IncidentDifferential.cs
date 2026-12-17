using System.Globalization;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export;

public sealed record EpisodeTimelineRow(string Time, string Offset, string Source, string Reason, Guid EventId);
public sealed record EpisodeHypothesis(string Explanation, string Supporting, string Contrary, string Coverage, string NextCheck)
{
    public IReadOnlyList<Guid> SourceIds { get; init; } = [];
}
public sealed record EpisodeAssessment(string Conclusion, string PriorityCheck, string CheckRationale, string CheckResult,
    IReadOnlyList<Incident> Peers, IReadOnlyList<EpisodeTimelineRow> Timeline, IReadOnlyList<EpisodeHypothesis> Hypotheses, string Mechanism)
{
    public bool HasRecordedStopCode { get; init; }
    public bool HasCallbackException { get; init; }
    public string ConclusionKey { get; init; } = "";
    public Incident? ComparisonPeer { get; init; }
    /// <summary>Size of the selected episode's recurring group when comparing outside that group.</summary>
    public int PatternSize { get; init; }
    public IReadOnlyList<Guid> SourceIds { get; init; } = [];
}

/// <summary>Evidence within one scan only. Each comparison operates on episodes, never record counts.</summary>
public static partial class IncidentDifferential
{
    public const string RuleVersion = "1.1";

    public static EpisodeAssessment Evaluate(Incident selected, ScanResult result, LocalizationService text, Incident? preferredPeer = null)
    {
        var anchor = selected.AnchorEvent;
        var timeline = Timeline(selected, text);
        var primary = selected.Findings.Where(f => f.Disposition != FindingDisposition.Suppressed)
            .OrderBy(f => f.Disposition).ThenBy(f => f.Strength).FirstOrDefault();
        var conclusionKey = primary?.NotEstablishedKey ?? "ComparePartial";
        var check = text.Get(primary?.RecommendedActionKeys is { Count: > 0 } actions ? actions[0] : "NoActionAvailable");
        var rationale = text.Get(selected.Category switch
        {
            IncidentCategory.Power or IncidentCategory.BugCheck => "DxPowerWhy",
            IncidentCategory.ApplicationHang => "DxHangWhy",
            IncidentCategory.Graphics => "DxGraphicsWhy",
            _ => "DxReviewWhy"
        });
        var checkResult = "";
        var hasRecordedStopCode = false;
        var hypotheses = new List<EpisodeHypothesis>(2);
        var sources = new List<Guid> { anchor.Id };
        var peers = CrashPeers(selected, result, out var group);
        var patternSize = 0;
        var chosen = preferredPeer is null ? null : Array.Find(peers, p => p.Id == preferredPeer.Id);
        chosen ??= peers.Length > 0 ? peers[0] : null;
        var facts = selected.Category == IncidentCategory.ApplicationCrash ? Profile(selected) : null;
        var mechanism = text.Get(primary?.InterpretationKey ?? "NotAvailable");
        if (facts?.Code.Value is { } code)
        {
            mechanism = code + " · " + IncidentDiagnosticSummary.ExceptionMeaning(code, text);
            sources.AddRange(Confirmed(selected).Where(d => d.Metadata?.Exception is not null).Select(d => d.ArtifactId));
        }

        if (facts?.HasConflict == true)
        {
            conclusionKey = "DxConflict";
            check = text.Get("CompareCheckSources");
            mechanism = text.Get("CompareUnknown");
            var conflicts = selected.SourceEvents.Prepend(anchor).Where(e => SameEpisode(selected, e)).Select(e => e.Id)
                .Concat(Confirmed(selected).Select(d => d.ArtifactId)).ToHashSet();
            sources.AddRange(conflicts);
            checkResult = string.Join(Environment.NewLine, timeline.Where(r => conflicts.Contains(r.EventId)).Select(r => r.Source + " · " + r.Time));
        }
        else if (chosen is not null && facts is not null)
        {
            // For an overall assessment, a newer same-build peer must not hide an older counterexample.
            // A user-selected pair keeps its own chronology and conclusion.
            if (preferredPeer is null)
                chosen = peers.FirstOrDefault(peer => PrecedesNewBuild(selected, peer)) ?? chosen;
            sources.Add(chosen.AnchorEvent.Id);
            if (group is { Count: > 1 } && !group.Contains(chosen.Id) && selected.Signature != chosen.Signature)
                patternSize = group.Count;
            conclusionKey = PairConclusion(selected, chosen);
            var precedes = conclusionKey == "DxEarlierBuild";
            check = text.Get(conclusionKey switch
            {
                "DxEarlierBuild" => "DxCompareRuns",
                "DxConflict" or "ComparePartial" or "CompareChanges" => "CompareCheckSources",
                "CompareSeparate" when KnownDifferent(facts.Code, Profile(chosen).Code) => "CompareCheckChange",
                _ => "CompareCheckContext"
            });
            if (precedes) rationale = text.Get("DxBuildWhy");
            checkResult = text.Format("DxCompared", peers.Length) + " · " + Source(chosen.AnchorEvent, text) + " · " + Stamp(chosen.AnchorEvent.TimestampUtc, text);
            if (precedes)
                hypotheses.Add(new(text.Get("DxBuildEffect"), text.Get("DetailApplicationVersion") + " · " + Citation(anchor, text) + " · " + Citation(chosen.AnchorEvent, text),
                    text.Get(conclusionKey) + " " + Citation(chosen.AnchorEvent, text), Coverage(anchor, result, text), check) { SourceIds = sources.ToArray() });
        }
        else if (facts?.Code.Value == "0x80000003" && KnownEqual(facts.App, facts.Module) &&
            Confirmed(selected).Any(d => d.Metadata is { HasModuleList: true, Modules.Count: > 1 } metadata &&
                metadata.Exception?.Code == 0x80000003 && Eq(Name(metadata.FindExceptionModule()?.Name), facts.App.Value)))
        {
            conclusionKey = "DxBreakpointApp";
            checkResult = Citation(anchor, text);
            check = text.Get("DxReviewNextRun");
            rationale = text.Get("TrackNoRead");
        }
        else if (selected.Category == IncidentCategory.ApplicationCrash)
        {
            checkResult = text.Get("DxNoPeer") + " " + Coverage(anchor, result, text);
            check = text.Get("DxReviewNextRun");
        }
        else if (selected.Category == IncidentCategory.Graphics)
        {
            checkResult = text.Get("DxNoControls");
            var other = GraphicsPeer(selected, result);
            if (other is not null)
            {
                sources.Add(other.AnchorEvent.Id);
                var appEvents = CrashRecords(selected).Concat(CrashRecords(other)).ToArray();
                sources.AddRange(appEvents.Select(e => e.Id));
                conclusionKey = "DxSharedGraphics";
                check = text.Get("DxCheckGraphics");
                checkResult = Citation(anchor, text) + " · " + Citation(other.AnchorEvent, text);
                hypotheses.Add(new(text.Get("DxGraphicsHypothesis"), checkResult + " · " + string.Join(" · ", appEvents.Select(e => Citation(e, text))), text.Get("DxNoControls"),
                    Coverage(anchor, result, text), check) { SourceIds = sources.ToArray() });
                rationale = text.Get("DxGraphicsWhy");
            }
        }
        if (selected.Category == IncidentCategory.ApplicationHang) check = text.Get("DxHangCheck");
        var callback = facts?.Code.Value == "0xC000041D" && Eq(anchor.Platform, "Windows") && conclusionKey != "DxConflict";
        if (callback)
        {
            check = text.Get("DxCallbackCheck");
            rationale = text.Get("DxCallbackWhy");
        }
        if (selected.Category == IncidentCategory.Power && IsStartup(anchor))
        {
            var codes = StopCodes(selected);
            if (codes.Length > 0)
            {
                hasRecordedStopCode = true;
                sources.AddRange(codes.Select(c => c.Record.Id));
                checkResult = string.Join(Environment.NewLine, codes.Select(c =>
                    text.Get("DxStopCode") + $" · 0x{c.Code:X8} · " + Citation(c.Record, text)));
                if (codes.Select(c => c.Code).Distinct().Skip(1).Any())
                {
                    conclusionKey = "DxStopConflict";
                    check = text.Get("DxBeforeRestart");
                }
                else
                {
                    var second = result.Incidents.FirstOrDefault(i => i.Id != selected.Id && i.Category == IncidentCategory.Power &&
                        IsStartup(i.AnchorEvent) && !HostConflict(anchor, i.AnchorEvent) && !SharesRecord(selected, i) &&
                        i.AnchorEvent.TimestampUtc != anchor.TimestampUtc && StopCodes(i).Select(c => c.Code).Distinct().Count() == 1);
                    check = text.Get(second == null ? "DxStopSingle" : "action.BugCheck.investigate");
                    rationale = text.Get("DxStopWhy");
                    if (second != null)
                    {
                        var peerCode = StopCodes(second)[0];
                        sources.Add(peerCode.Record.Id);
                        checkResult += Environment.NewLine + text.Get("TrackPeer") + $" · 0x{peerCode.Code:X8} · " + Citation(peerCode.Record, text);
                    }
                    var hardware = selected.SourceEvents.Where(e => Eq(e.Provider, "Microsoft-Windows-WHEA-Logger") &&
                        e.Channel == "System" && !HostConflict(e, anchor) &&
                        (e.TimestampUtc - anchor.TimestampUtc).Duration() <= TimeSpan.FromMinutes(2))
                        .MinBy(e => (e.TimestampUtc - anchor.TimestampUtc).Duration());
                    if (hardware != null)
                    {
                        conclusionKey = "DxBootGap";
                        sources.Add(hardware.Id);
                        checkResult += Environment.NewLine + Citation(hardware, text) + " · " + Offset(hardware.TimestampUtc - anchor.TimestampUtc);
                    }
                }
            }
            else if (selected.Findings.Any(f => f.RuleId == "power.abrupt_restart_no_bugcheck" &&
                f.Disposition != FindingDisposition.Suppressed))
            {
                checkResult = text.Get("rule.power.abrupt_restart_no_bugcheck.observed");
                check = text.Get("DxBeforeRestart");
            }
        }
        if (selected.Category is IncidentCategory.ApplicationCrash or IncidentCategory.ApplicationHang &&
            !Eq(anchor.Field("TimestampBasis"), "FileWriteTime") && MemoryWarning(selected) is { } warning)
        {
            var next = text.Get("DxResourceCheck");
            var hypothesis = new EpisodeHypothesis(text.Get("DxResourceHypothesis"), Citation(warning, text),
                text.Get("DxNoControls"), Coverage(warning, result, text), next) { SourceIds = [warning.Id, anchor.Id] };
            hypotheses.Add(hypothesis);
            if (chosen is null && facts?.HasConflict != true)
            {
                sources.Add(warning.Id);
                check = next;
                rationale = text.Get("DxResourceWhy");
                checkResult = text.Get("rule.resources.memory_exhaustion.observed") + " · " + Citation(warning, text);
            }
        }
        if (selected.UnassignedReportCount > 0)
        {
            check = text.Get("GuidedCheckReport");
            rationale = text.Format("GuidedUnassignedReports", selected.UnassignedReportCount);
        }
        else if (selected.ArtifactCandidateCount > selected.DumpInspections.Count(d => d.Association == DumpAssociation.Confirmed))
        {
            check = text.Get("GuidedCheckDump");
            rationale = text.Get("DumpLinkCandidate");
        }

        if (selected.FromImportedReport || anchor.SourceType == SourceType.Imported || result.Coverage.Any(c => c.SourceType == SourceType.Imported))
            check = ForReport(check, text);
        return new(text.Get(conclusionKey), check, rationale, checkResult, peers, timeline, hypotheses, mechanism)
        {
            HasRecordedStopCode = hasRecordedStopCode, HasCallbackException = callback, ConclusionKey = conclusionKey,
            ComparisonPeer = chosen, PatternSize = patternSize, SourceIds = sources.Distinct().ToArray()
        };
    }

    public static string ForReport(string check, LocalizationService text) =>
        check == text.Get("DxCallbackCheck") ? text.Get("DxCallbackOrigin") :
        check == text.Get("CompareCheckContext") ? text.Get("DxOriginPair") :
        check == text.Get("DxCompareRuns") || check == text.Get("DxReviewNextRun") ||
        check == text.Get("DxHangCheck")
            ? text.Get("DxOriginAsk") : check;

    private static bool IsStartup(NormalizedEvent e) => Eq(e.Platform, "Windows") && Eq(e.Channel, "System") &&
        Eq(e.Provider, "Microsoft-Windows-Kernel-Power") && e.EventId == 41;

    internal static (NormalizedEvent Record, uint Code)[] StopCodes(Incident incident)
    {
        var codes = new List<(NormalizedEvent, uint)>();
        foreach (var e in incident.SourceEvents.Prepend(incident.AnchorEvent).DistinctBy(e => e.Id))
        {
            if (e.Id != incident.AnchorEvent.Id && !(Eq(e.Platform, "Windows") && Eq(e.Channel, "System") && e.EventId == 1001 &&
                (Eq(e.Provider, "Microsoft-Windows-WER-SystemErrorReporting") || Eq(e.Provider, "BugCheck")) &&
                !HostConflict(e, incident.AnchorEvent) && (e.TimestampUtc - incident.AnchorEvent.TimestampUtc).Duration() <= TimeSpan.FromMinutes(2)))
                continue;
            var raw = e.Field("BugcheckCode").Trim();
            var hex = raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (uint.TryParse(hex ? raw.AsSpan(2) : raw.AsSpan(), hex ? NumberStyles.HexNumber : NumberStyles.None,
                CultureInfo.InvariantCulture, out var value) && value != 0) codes.Add((e, value));
        }
        return codes.ToArray();
    }

    private static NormalizedEvent? MemoryWarning(Incident selected) => selected.SourceEvents
        .Where(e => Eq(e.Platform, "Windows") && Eq(e.Channel, "System") && e.EventId == 2004 &&
            Eq(e.Provider, "Microsoft-Windows-Resource-Exhaustion-Detector") && !HostConflict(e, selected.AnchorEvent) &&
            e.TimestampUtc < selected.AnchorEvent.TimestampUtc && selected.AnchorEvent.TimestampUtc - e.TimestampUtc <= TimeSpan.FromMinutes(2) &&
            selected.Evidence.Any(v => v.Kind == EvidenceKind.Positive && v.SourceEvent?.Id == e.Id))
        .MaxBy(e => e.TimestampUtc);

    private static string Coverage(NormalizedEvent source, ScanResult result, LocalizationService text)
    {
        var states = result.Coverage.Where(c => c.SourceType == source.SourceType && Eq(c.Channel, source.Channel) &&
            (c.State is CoverageState.Unavailable or CoverageState.NotSupported or CoverageState.AccessDenied ||
             c.ExaminedFromUtc <= source.TimestampUtc && c.ExaminedToUtc >= source.TimestampUtc)).Select(c => c.State).Distinct().ToArray();
        var label = text.Get("SourceType" + source.SourceType);
        return states.Length == 1 ? label + " · " + text.Get("Coverage" + states[0]) : label + " · " + text.Get("IncidentCoverageUnknown");
    }

    internal static string Stamp(DateTimeOffset time, LocalizationService text) =>
        time.ToLocalTime().ToString("G", text.Culture) + " " + time.ToLocalTime().ToString("zzz", CultureInfo.InvariantCulture);

    private static string Source(NormalizedEvent e, LocalizationService text) =>
        string.Join(" · ", text.Get("SourceType" + e.SourceType), e.Provider, e.EventId.ToString(CultureInfo.InvariantCulture));

    private static string Citation(NormalizedEvent e, LocalizationService text) => Source(e, text) + " · " + Stamp(e.TimestampUtc, text);

    private static EpisodeTimelineRow[] Timeline(Incident incident, LocalizationService text)
    {
        var anchor = incident.AnchorEvent;
        var records = new List<(int Rank, DateTimeOffset Time, Guid Id, string Source, string Reason)>();
        foreach (var e in incident.SourceEvents.Prepend(anchor).DistinctBy(e => e.Id))
        {
            if (e.SourceType == SourceType.CrashArtifact) continue;
            bool linked = SameEpisode(incident, e);
            bool anchorRecord = e.Id == anchor.Id;
            var bootContext = incident.Category == IncidentCategory.Power && IsStartup(anchor) &&
                Eq(e.Provider, "Microsoft-Windows-WHEA-Logger") && Eq(e.Channel, "System") &&
                !HostConflict(e, anchor) && (e.TimestampUtc - anchor.TimestampUtc).Duration() <= TimeSpan.FromMinutes(2);
            if (!linked && !bootContext && !incident.Evidence.Any(v => v.Kind == EvidenceKind.Positive && v.SourceEvent?.Id == e.Id)) continue;
            var reason = Eq(e.Field("TimestampBasis"), "FileWriteTime") ? "DxFileTime" :
                Eq(e.Field("TimestampBasis"), "EventTime") ? "DxEventTime" :
                anchorRecord && incident.Category == IncidentCategory.Power && IsStartup(e) ? "rule.power.unclean_shutdown.interpretation" :
                bootContext ? "DxBootGap" :
                e.SourceType == SourceType.Reliability && linked ? "DxDerived" :
                linked && Eq(e.Provider, "Windows Error Reporting") && !Eq(e.Field("TimestampBasis"), "EventTime") ? "DxReportTime" :
                anchorRecord ? "DxAnchor" : linked ? "DxLinked" : ContextReason(e);
            records.Add((anchorRecord ? 0 : linked ? 2 : 3, e.TimestampUtc, e.Id, Source(e, text), text.Get(reason)));
        }
        foreach (var dump in Confirmed(incident).Where(d => d.Metadata?.Timestamp is not null))
            records.Add((1, dump.Metadata!.Timestamp!.Value, dump.ArtifactId, text.Get("SourceArtifacts"), text.Get("DxDumpTime")));
        return records.OrderBy(r => r.Rank).ThenBy(r => (r.Time - anchor.TimestampUtc).Duration()).ThenBy(r => r.Id)
            .DistinctBy(r => (r.Time, r.Source, r.Reason)).Take(6).OrderBy(r => r.Time).ThenBy(r => r.Rank)
            .Select(r => new EpisodeTimelineRow(Stamp(r.Time, text), Offset(r.Time - anchor.TimestampUtc), r.Source, r.Reason, r.Id)).ToArray();
    }

    private static string ContextReason(NormalizedEvent e)
    {
        if (!Eq(e.Platform, "Windows") || !Eq(e.Channel, "System")) return "DxContext";
        if (Eq(e.Provider, "Microsoft-Windows-Resource-Exhaustion-Detector") && e.EventId == 2004)
            return "rule.resources.memory_exhaustion.observed";
        if (Eq(e.Provider, "Disk") && e.EventId is 51 or 153)
            return e.EventId == 51 ? "rule.storage.io_warning.observed" : "rule.storage.io_retry.observed";
        if (Eq(e.Provider, "Microsoft-Windows-WHEA-Logger"))
            return "CategoryHardware";
        return "DxContext";
    }

    private static string Offset(TimeSpan span) => (span < TimeSpan.Zero ? "−" : "+") +
        span.Duration().ToString(span.Duration().Days > 0 ? @"d\.hh\:mm\:ss" : @"hh\:mm\:ss", CultureInfo.InvariantCulture);

    internal static bool SameEpisode(Incident incident, NormalizedEvent e) => incident.AnchorEvent.Id == e.Id ||
        incident.Relations.Any(r => r.From == e.Id && r.To == incident.AnchorEvent.Id &&
            r.Kind is RelationKind.SameReport or RelationKind.DerivedFrom or RelationKind.SameSignature);

    private static IEnumerable<DumpInspection> Confirmed(Incident i) =>
        i.DumpInspections.Where(d => d is { Association: DumpAssociation.Confirmed, Status: DumpReadStatus.Read, Metadata: not null });

    private static Incident? GraphicsPeer(Incident selected, ScanResult result)
    {
        var a = selected.AnchorEvent;
        var signal = GraphicsSignal(a);
        var process = AffectedApp(selected);
        if (signal is null || process is null) return null;
        return result.Incidents.Where(i => i.Category == IncidentCategory.Graphics && i.Id != selected.Id &&
            GraphicsSignal(i.AnchorEvent) == signal && !HostConflict(a, i.AnchorEvent) && !SharesRecord(selected, i) &&
            (a.TimestampUtc - i.AnchorEvent.TimestampUtc).Duration() > TimeSpan.FromMinutes(5) &&
            AffectedApp(i) is { } other && !Eq(process, other)).MinBy(i => (a.TimestampUtc - i.AnchorEvent.TimestampUtc).Duration());
    }

    private static (string Code, string Vendor)? GraphicsSignal(NormalizedEvent e)
    {
        var code = First(e, "LiveKernelCode", "P1", "Sig[0].Value").ToUpperInvariant();
        if (code.StartsWith("0X", StringComparison.Ordinal)) code = code[2..];
        code = code.TrimStart('0');
        var vendor = First(e, "Vendor", "DriverProvider").ToUpperInvariant();
        return code is "117" or "141" && vendor is "NVIDIA" or "AMD" or "INTEL" && Eq(e.Platform, "Windows") &&
            !Eq(e.Field("TimestampBasis"), "FileWriteTime") &&
            Eq(e.Provider, "Windows Error Reporting") && e.EventId == 1001 && Eq(First(e, "EventName", "EventType"), "LiveKernelEvent")
            ? (code, vendor) : null;
    }

    private static string? AffectedApp(Incident incident)
    {
        if (!incident.Findings.Any(f => f.RuleId == "graphics.tdr_with_app_crash" && f.Disposition != FindingDisposition.Suppressed)) return null;
        var apps = CrashRecords(incident).Select(e => Name(e.Process)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return apps.Length == 1 ? apps[0] : null;
    }

    private static IEnumerable<NormalizedEvent> CrashRecords(Incident incident) =>
        incident.SourceEvents.Where(e => Eq(e.Platform, "Windows") && Eq(e.Channel, "Application") &&
            Eq(e.Provider, "Application Error") && e.EventId == 1000 && !HostConflict(e, incident.AnchorEvent)).DistinctBy(e => e.Id);
}
