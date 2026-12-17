using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export.Tests;

public sealed class IncidentDifferentialTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 12, 21, 0, 0, TimeSpan.Zero);

    private static NormalizedEvent Event(string process, DateTimeOffset at, string version = "1.0") =>
        new(Guid.NewGuid(), SourceType.EventLog, "Windows", at, "Application", "Application Error", 1000, null,
            IncidentSeverity.Medium, process, null, "Engine.dll", null, new Dictionary<string, string>
            {
                ["AppVersion"] = version, ["ModuleVersion"] = "2.0", ["ExceptionCode"] = "C0000005",
            }, "synthetic");

    private static NormalizedEvent Set(NormalizedEvent e, string key, string value) =>
        e with { Fields = new Dictionary<string, string>(e.Fields) { [key] = value } };

    private static Incident Episode(NormalizedEvent e, IncidentCategory category = IncidentCategory.ApplicationCrash,
        string rule = "application.crash") =>
        new(Guid.NewGuid(), e.TimestampUtc, e.TimestampUtc, category, IncidentSeverity.Medium, e, [],
            [new(rule, "1", FindingDisposition.Significant, EvidenceStrength.Moderate, $"rule.{rule}.observed",
                $"rule.{rule}.interpretation", $"rule.{rule}.not_established", [], [$"action.{category}.investigate"], [])],
            [e], [], $"{e.Process}|{e.Field("AppVersion")}|{e.Module}");

    private static ScanResult Report(params Incident[] incidents) => new(incidents, [], Start.AddDays(-4), Start.AddDays(4));
    private static EpisodeAssessment Assess(Incident incident, params Incident[] peers) =>
        IncidentDifferential.Evaluate(incident, Report([incident, .. peers]), new LocalizationService());

    [Fact]
    public void EarlierBuildSurvivesIntermediateCrashesDuplicatesAndUnrelatedSignals()
    {
        var current = Episode(Event("Studio.exe", Start, "2.0"));
        var latest = Episode(Event("Studio.exe", Start.AddDays(-1), "2.0"));
        var older = Episode(Event("Studio.exe", Start.AddDays(-2)));
        var noise = Episode(Event("Other.exe", Start.AddMinutes(-3)));
        var report = Report(current, latest, latest, older, noise);
        var text = new LocalizationService();
        var dx = IncidentDifferential.Evaluate(current, report, text);
        Assert.Equal("DxEarlierBuild", dx.ConclusionKey);
        Assert.Equal([latest.Id, older.Id], dx.Peers.Select(p => p.Id));
        Assert.Single(dx.Hypotheses);
        Assert.Equal(text.Get("DxBuildWhy"), dx.CheckRationale);
        Assert.Equal(older, dx.ComparisonPeer);
        Assert.Equal("CompareMatch", IncidentDifferential.Evaluate(current, report, text, latest).ConclusionKey);
        Assert.Equal("DxEarlierBuild", IncidentDifferential.Evaluate(current, report, text, older).ConclusionKey);
        Assert.DoesNotContain(text.Get("DxEarlierBuild"), ReportExporter.ToMarkdown(Report(current), new()), StringComparison.Ordinal);
        Assert.Contains(dx.Conclusion, ReportExporter.ToMarkdown(report, new()), StringComparison.Ordinal);
    }

    [Fact]
    public void OlderVersionWithOtherExceptionGivesNoOnsetConclusion()
    {
        var latest = Episode(Event("Brush.exe", Start, "2.0"));
        var older = Episode(Set(Event("Brush.exe", Start.AddDays(-1)), "ExceptionCode", "80000003"));
        Assert.Equal("CompareSeparate", Assess(latest, older).ConclusionKey);
        Assert.Empty(Assess(latest, older).Hypotheses);
    }

    [Fact]
    public void CallbackMeaningAndNextCheckDoNotAssumeWhatAnExecutableWasDoing()
    {
        var app = Set(Event("Setup%20Canvas.exe", Start), "ExceptionCode", "c000041d") with { Module = "Setup%20Canvas.exe" };
        var selected = Episode(app);
        var regular = Episode(app with { Process = "Canvas.exe", Module = "Canvas.exe" });
        var text = new LocalizationService();
        foreach (var culture in text.SupportedCultures)
        {
            text.SetCulture(culture.Name);
            var meaning = text.Get("DiagnosticExceptionCallback");
            Assert.NotEqual("DiagnosticExceptionCallback", meaning);
            var facts = IncidentDiagnosticSummary.Build(selected, [], text);
            var code = Assert.Single(facts.EssentialFacts, f => f.Value == "0xC000041D");
            Assert.Equal(meaning, code.Meaning);
            var report = Report(selected);
            var dx = IncidentDifferential.Evaluate(selected, report, text);
            Assert.Equal(code.Value + " · " + meaning, dx.Mechanism);
            Assert.Equal(text.Get("DxCallbackCheck"), dx.PriorityCheck);
            Assert.Equal(text.Get("DxCallbackWhy"), dx.CheckRationale);
            Assert.Equal(dx.PriorityCheck, IncidentDifferential.Evaluate(regular, Report(regular), text).PriorityCheck);
            Assert.Empty(dx.Hypotheses);
            var minimal = ReportExporter.ToMarkdown(report, new(), text);
            Assert.Contains(meaning, minimal, StringComparison.Ordinal);
            Assert.Contains(dx.PriorityCheck, minimal, StringComparison.Ordinal);
            Assert.DoesNotContain("Setup%20Canvas", minimal, StringComparison.Ordinal);
            var imported = ReportExporter.ToMarkdown(report, new(), text, true);
            Assert.Contains(text.Get("DxCallbackOrigin"), imported, StringComparison.Ordinal);
            Assert.DoesNotContain(dx.PriorityCheck, imported, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AFieldAbsentFromAnAnchorDoesNotProveDifferentCrashes()
    {
        var first = Episode(Event("Canvas.exe", Start));
        var other = Episode(Event("Canvas.exe", Start.AddDays(-1))) with { Signature = first.Signature + "|bucket" };
        Assert.Equal("ComparePartial", Assess(first, other).ConclusionKey);
        var missing = Episode(Set(other.AnchorEvent, "AppVersion", ""));
        Assert.Equal("ComparePartial", Assess(first, missing).ConclusionKey);
    }

    [Fact]
    public void InconsistentEventAndConfirmedDumpLeaveTheMechanismOpen()
    {
        var incident = Episode(Event("App.exe", Start));
        var metadata = new DumpMetadata(Start, 0, null, null, null, DumpArchitecture.X64,
            new(0x80000003, 0x4010, 2), [new("Engine.dll", 0x4000, 256, new Version("2.0"), 56),
                new("Optional.dll", 0x8000, 256, null, 0)], true, false, false);
        var inspection = new DumpInspection(Guid.NewGuid(), DumpFormat.Application, DumpReadStatus.Read, DumpAssociation.Confirmed, metadata);
        var inspected = incident with { DumpInspections = [inspection] };
        var dx = Assess(inspected);
        Assert.Equal("DxConflict", dx.ConclusionKey);
        Assert.Equal(new LocalizationService().Get("CompareUnknown"), dx.Mechanism);
        Assert.Null(IncidentDifferential.Field(inspected, "DetailExceptionCode"));
        Assert.Empty(dx.Hypotheses);
        var shared = incident with { ArtifactCandidateCount = 1, DumpInspections = [inspection with { Association = DumpAssociation.SharedCandidate }] };
        Assert.Equal(new LocalizationService().Get("GuidedCheckDump"), Assess(shared).PriorityCheck);
        Assert.DoesNotContain("80000003", Assess(shared).Mechanism, StringComparison.Ordinal);
        Assert.Single(Assess(shared).Timeline);
        var agrees = Set(incident.AnchorEvent, "ExceptionCode", "80000003");
        inspected = inspected with { AnchorEvent = agrees, SourceEvents = [agrees] };
        Assert.Contains("breakpoint", Assess(inspected).Mechanism, StringComparison.OrdinalIgnoreCase);
        var report = ReportExporter.ToMarkdown(Report(inspected), new(false, Detailed: true));
        Assert.Contains("0x80000003", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Optional.dll", report, StringComparison.Ordinal);
        Assert.DoesNotContain("0x4010", report, StringComparison.Ordinal);
        var executable = agrees with { Module = "App.exe" };
        var snapshot = metadata with { Modules = [metadata.Modules[0] with { Name = "App.exe" }, metadata.Modules[1]] };
        var inApp = inspected with { AnchorEvent = executable, SourceEvents = [executable],
            DumpInspections = [inspection with { Metadata = snapshot }] };
        Assert.Equal("DxBreakpointApp", Assess(inApp).ConclusionKey);
        Assert.Empty(Assess(inApp).Hypotheses);
        Assert.DoesNotContain("Optional.dll", ReportExporter.ToMarkdown(Report(inApp), new()), StringComparison.Ordinal);
    }

    [Fact]
    public void ReportTimeDerivedCopyAndFileWriteTimeHaveDistinctRoles()
    {
        var anchor = Event("Type.exe", Start);
        var wer = anchor with { Id = Guid.NewGuid(), TimestampUtc = Start.AddHours(7), Provider = "Windows Error Reporting", EventId = 1001 };
        var mirror = anchor with { Id = Guid.NewGuid(), SourceType = SourceType.Reliability, TimestampUtc = Start.AddSeconds(5) };
        var unrelated = Event("Other.exe", Start.AddSeconds(7));
        var episode = Episode(anchor) with { SourceEvents = [wer, mirror, unrelated, anchor, wer], Relations =
            [new(wer.Id, anchor.Id, RelationKind.SameReport), new(mirror.Id, anchor.Id, RelationKind.DerivedFrom)] };
        var dx = Assess(episode);
        Assert.Empty(dx.Peers);
        Assert.Equal([anchor.Id, mirror.Id, wer.Id], dx.Timeline.Select(r => r.EventId));
        Assert.Equal("+07:00:00", dx.Timeline[^1].Offset);
        var language = new LocalizationService();
        Assert.Equal(language.Get("DxReportTime"), dx.Timeline[^1].Reason);
        Assert.Equal(language.Get("DxDerived"), dx.Timeline[1].Reason);
        var file = Episode(Set(wer, "TimestampBasis", "FileWriteTime"));
        Assert.Equal(language.Get("DxFileTime"), Assert.Single(Assess(file, episode).Timeline).Reason);
        Assert.Empty(Assess(file, episode).Peers);
    }

    [Fact]
    public void RelativeOffsetRequiresCompatibleImages()
    {
        var first = Set(Event("App.exe", Start), "FaultOffset", "00001A");
        var second = Set(Event("App.exe", Start.AddDays(1)), "FaultOffset", "00001B");
        Assert.Null(IncidentDifferential.ComparableOffset(Episode(first), Episode(second)));
        first = Set(first, "ModuleTimeStamp", "abc");
        second = Set(second, "ModuleTimeStamp", "abd");
        Assert.Null(IncidentDifferential.ComparableOffset(Episode(first), Episode(second)));
        second = Set(second, "ModuleTimeStamp", "00abc");
        Assert.Equal(("0x1A", "0x1B"), IncidentDifferential.ComparableOffset(Episode(first), Episode(second)));
    }

    [Fact]
    public void GraphicsComparisonRequiresSeparateEpisodesDifferentAppsAndMatchingStructuredSignal()
    {
        static Incident Graphics(string process, DateTimeOffset at, string vendor)
        {
            var app = Event(process, at.AddSeconds(5));
            var signal = app with { Id = Guid.NewGuid(), Provider = "Windows Error Reporting", EventId = 1001,
                Process = null, Module = null, TimestampUtc = at, Fields = new Dictionary<string, string> {
                    ["LiveKernelCode"] = "141", ["EventName"] = "LiveKernelEvent", ["Vendor"] = vendor } };
            return Episode(signal, IncidentCategory.Graphics, "graphics.tdr_with_app_crash") with { SourceEvents = [app, signal] };
        }
        var a = Graphics("One.exe", Start, "AMD");
        var b = Graphics("Two.exe", Start.AddHours(1), "AMD");
        var dx = Assess(a, b);
        Assert.Equal("DxSharedGraphics", dx.ConclusionKey);
        Assert.Single(dx.Hypotheses);
        foreach (var other in new[] { Graphics("One.exe", Start.AddHours(1), "AMD"),
            Graphics("Two.exe", Start.AddHours(1), "Intel"), Graphics("Two.exe", Start.AddSeconds(1), "AMD"), a })
        {
            Assert.NotEqual(dx.PriorityCheck, Assess(a, other).PriorityCheck);
            Assert.Empty(Assess(a, other).Hypotheses);
        }
    }

    [Fact]
    public void MemoryPressureIsOnlyContextBeforeTheSymptomAndCoverageCanBeUnavailable()
    {
        var anchor = Event("Paint.exe", Start);
        var warning = anchor with { Id = Guid.NewGuid(), TimestampUtc = Start.AddSeconds(-5),
            Provider = "Microsoft-Windows-Resource-Exhaustion-Detector", EventId = 2004, Channel = "System", Process = "Other.exe" };
        Incident WithWarning(NormalizedEvent w) => Episode(anchor) with
        {
            Evidence = [new(EvidenceKind.Positive, "EventLog.System", "evidence.recorded", "synthetic", w)],
            SourceEvents = [w, anchor]
        };
        var match = WithWarning(warning);
        var text = new LocalizationService();
        var report = Report(match) with { Coverage = [new(SourceType.EventLog, CoverageState.AccessDenied, null, null, "test", "System")] };
        var hypothesis = Assert.Single(IncidentDifferential.Evaluate(match, report, text).Hypotheses);
        Assert.Contains(text.Get("CoverageAccessDenied"), hypothesis.Coverage, StringComparison.Ordinal);
        Assert.Contains(warning.Id, hypothesis.SourceIds);
        Assert.Equal(text.Get("DxResourceCheck"), hypothesis.NextCheck);
        Assert.Empty(Assess(WithWarning(warning with { TimestampUtc = Start.AddSeconds(1) })).Hypotheses);
        Assert.Empty(Assess(WithWarning(warning with { Provider = "Other provider" })).Hypotheses);
        var fileTime = match with { AnchorEvent = Set(anchor, "TimestampBasis", "FileWriteTime") };
        Assert.Empty(Assess(fileTime).Hypotheses);
        var summary = IncidentDiagnosticSummary.Build(match, report.Coverage, text);
        Assert.DoesNotContain(summary.EssentialFacts, f => f.Value == "Other.exe");
    }

    [Fact]
    public void ASharedEventOtherHostOrCommonFilenameAloneCannotCreateAPeer()
    {
        var a = Set(Event("Map.exe", Start), "Computer", "fixture-a");
        var b = Set(Event("Map.exe", Start.AddDays(-1)), "Computer", "fixture-b");
        var selected = Episode(a);
        Assert.Empty(Assess(selected, Episode(b)).Peers);
        b = Set(b, "Computer", "fixture-a");
        Assert.Empty(Assess(selected, Episode(b) with { SourceEvents = [b, a] }).Peers);
        Assert.Empty(Assess(selected, Episode(b with { Module = "Unrelated.dll" })).Peers);
        Assert.Single(Assess(selected, Episode(b)).Peers);
        var sameReport = Set(a, "ReportId", "b7191828-6145-4086-b8e3-d6c90b054144");
        var mirror = Set(b, "ReportIdentifier", "{B7191828-6145-4086-B8E3-D6C90B054144}");
        Assert.Empty(Assess(Episode(sameReport), Episode(mirror)).Peers);
    }

    [Fact]
    public void ReadableReportGroupsFactsAndExplainsKnownStopCodeOnce()
    {
        var anchor = Set(Event("App.exe", Start), "BugcheckCode", "126") with
            { Provider = "Microsoft-Windows-Kernel-Power", EventId = 41, Channel = "System", Process = null };
        var power = Episode(anchor, IncidentCategory.Power, "power.unclean_shutdown");
        var text = new LocalizationService();
        var dx = Assess(power);
        Assert.Equal(text.Get("DxStopSingle"), dx.PriorityCheck);
        var earlier = Episode(anchor with { Id = Guid.NewGuid(), TimestampUtc = Start.AddDays(-1) },
            IncidentCategory.Power, "power.unclean_shutdown");
        Assert.Equal(text.Get("action.BugCheck.investigate"), Assess(power, earlier).PriorityCheck);
        Assert.Contains("0x0000007E", dx.CheckResult, StringComparison.Ordinal);
        Assert.Equal(text.Get("DxStopWhy"), dx.CheckRationale);
        var second = Set(anchor, "BugcheckCode", "0x124") with { Id = Guid.NewGuid(), EventId = 1001, Provider = "BugCheck" };
        var conflict = power with { SourceEvents = [anchor, second] };
        Assert.Equal("DxStopConflict", Assess(conflict).ConclusionKey);
        Assert.Contains(second.Id, Assess(conflict).SourceIds);
        var report = ReportExporter.ToMarkdown(Report(power), new(), text);
        Assert.Equal(2, report.Split("### " + text.Get("WhatHappened"), StringSplitOptions.None).Length);
        Assert.Contains(dx.PriorityCheck, report, StringComparison.Ordinal);
        Assert.DoesNotContain(text.Get("action.Power.investigate"), report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(IncidentCategory.ApplicationHang, "application.hang", "DxHangWhy")]
    [InlineData(IncidentCategory.Power, "power.unclean_shutdown", "DxPowerWhy")]
    public void IsolatedRecordPreservesUncertainty(IncidentCategory category, string rule, string why)
    {
        var e = Event("Sample.exe", Start);
        if (category == IncidentCategory.Power) e = e with { Process = null, EventId = 41, Channel = "System", Provider = "Microsoft-Windows-Kernel-Power" };
        var dx = Assess(Episode(e, category, rule));
        var text = new LocalizationService();
        Assert.Equal(text.Get(why), dx.CheckRationale);
        Assert.Equal($"rule.{rule}.not_established", dx.ConclusionKey);
        Assert.Empty(dx.Hypotheses);
    }
}
