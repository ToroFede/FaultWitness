using System.Globalization;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.Export;

public sealed record DumpPresentation(string Format, string Status, string Association, string Limit,
    string NextStep, IReadOnlyList<string> Facts, IReadOnlyList<string> LocalFacts, IReadOnlyList<string> Modules);

internal static class DumpProjection
{
    internal static DumpPresentation Build(DumpInspection result, LocalizationService text)
    {
        var facts = new List<string>();
        var local = new List<string>();
        string Label(string key, string value) => text.Get(key) + " · " + value;
        string Hex(ulong value) => "0x" + value.ToString("X", CultureInfo.InvariantCulture);
        var next = result.Association == DumpAssociation.Confirmed ? "DumpCompareRecurrence" : "GuidedCheckDump";
        if (result.Status == DumpReadStatus.Unsupported) next = "DumpCheckFormat";
        var data = result.Association == DumpAssociation.Unrelated ? null : result.Metadata;
        if (data is not null)
        {
            if (data.Timestamp is { } stamp) facts.Add(Label("DumpTimestamp", stamp.ToLocalTime().ToString("G", text.Culture)));
            if (data.ProcessId is { } pid) local.Add(Label("DetailProcessId", pid.ToString(text.Culture)));
            if (data.ProcessStart is { } start) local.Add(Label("DumpProcessStart", start.ToLocalTime().ToString("G", text.Culture)));
            if (data.ProcessArchitecture is { } arch) facts.Add(Label("InventoryProcessArchitecture", arch.ToString()));
            if (data.SystemArchitecture is { } system) facts.Add(Label("InventoryArchitecture", system.ToString()));
            if (data.Exception is { } exception)
            {
                var code = "0x" + exception.Code.ToString("X8", CultureInfo.InvariantCulture);
                facts.Add(Label("DetailExceptionCode", code + " · " + IncidentDiagnosticSummary.ExceptionMeaning(code, text)));
                local.Add(Label("DumpExceptionAddress", Hex(exception.Address)));
                local.Add(Label("DumpThread", exception.ThreadId.ToString(text.Culture)));
                if (data.FindExceptionModule() is { } module)
                {
                    if (module.Name.Length > 0) local.Add(Label("DetailFaultingModule", module.Name));
                    facts.Add(Label("DetailFaultOffset", Hex(exception.Address - module.BaseAddress)));
                }
            }
            else facts.Add(text.Get("DumpNoException"));
            facts.Add(text.Format(data.HasModuleList ? "DumpModuleCount" : "DumpNoModuleList", data.Modules.Count));
            facts.Add(text.Get(data.HasThreadList ? "DumpThreadList" : "DumpNoThreadList"));
            facts.Add(text.Get(data.HasMemoryStreams ? "DumpMemoryStream" : "DumpNoMemoryStream"));
            local.Add(Label("DumpFlags", Hex(data.Flags)));
        }
        var modules = data?.Modules.Select(module =>
            (module.Name.Length > 0 ? module.Name : text.Get("NotAvailable")) +
            (module.Version is { } version ? " · " + version : "") + " · " +
            Hex(module.BaseAddress) + " · " + module.Size.ToString("N0", text.Culture) + " B" +
            (module.PeTimestamp != 0 ? " · PE " + Hex(module.PeTimestamp) : "")).ToArray() ?? [];
        return new(text.Get("DumpFormat" + result.Format), text.Get("DumpStatus" + result.Status),
            text.Get("DumpLink" + result.Association), data is null ? "" : text.Get("DumpLimits"),
            text.Get(next), facts, local, modules);
    }
}
