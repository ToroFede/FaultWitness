using System.Globalization;
using System.Runtime.InteropServices;
using FaultWitness.Core;
using FaultWitness.Platform;
using FaultWitness.Rules;
#if WINDOWS
using FaultWitness.Platform.Windows;
#endif

namespace FaultWitness.NativeProbe;

internal static class Program
{
    private static readonly DateTimeOffset Capture = new(2026, 11, 16, 20, 0, 0, TimeSpan.Zero);

    private static async Task<int> Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("FW_PROBE_RUNNER") != "github-hosted" ||
            Environment.GetEnvironmentVariable("RUNNER_TEMP") is not { Length: > 0 } temp ||
            !Path.IsPathFullyQualified(temp) || !Directory.Exists(temp) ||
            args is not [string rid] || rid is not ("linux-x64" or "linux-arm64" or "osx-x64" or "osx-arm64" or "win-arm64" or "win-x64") ||
            RuntimeInformation.RuntimeIdentifier != rid || RuntimeInformation.OSArchitecture != RuntimeInformation.ProcessArchitecture)
        {
            Console.Error.WriteLine("Expected a hosted GitHub Actions runner with a native SDK matching the requested RID.");
            return 2;
        }

        // Do not invoke live collection or the Windows software and startup inventory.
        // On Windows this inventory path returns only .NET runtime and processor metadata.
        var stage = "inventory";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var groups = CheckInventory(timeout.Token);
            stage = "synthetic input";
            await CheckImportAsync(temp, timeout.Token).ConfigureAwait(false);
            Console.WriteLine($"{rid} passed. Inventory groups {groups}, synthetic crashes 1, rejected malformed inputs 1.");
            return 0;
        }
        catch (Exception error)
        {
            // Exception messages, paths, record contents and inventory values stay off the job log.
            Console.Error.WriteLine($"{rid} failed during {stage} ({error.GetType().Name}).");
            return 1;
        }
    }

    private static int CheckInventory(CancellationToken token)
    {
        var snapshot = PortableInventory.Read(token);
        var fields = snapshot.Groups.SelectMany(group => group.Devices).SelectMany(device => device.Fields);
        string Required(string key, string? source = null) =>
            fields.Single(field => field.Key == key && field.Availability == InventoryAvailability.Available &&
                (source is null || field.Source == source)).Value is { Length: > 0 } value ? value : throw new InvalidDataException();

        if (Required("InventoryArchitecture") != RuntimeInformation.OSArchitecture.ToString() ||
            Required("InventoryProcessArchitecture") != RuntimeInformation.ProcessArchitecture.ToString() ||
            !int.TryParse(Required("InventoryProcessorLogical"), CultureInfo.InvariantCulture, out var logical) || logical < 1)
            throw new InvalidDataException();

        if (!OperatingSystem.IsWindows())
        {
            var mac = OperatingSystem.IsMacOS();
            _ = Required("InventoryBuildNumber", mac ? "sysctl kern.osversion" : "/proc/sys/kernel/osrelease");
            var memory = Required("InventoryMemoryGiB", mac ? "sysctl hw.memsize" : "/proc/meminfo");
            if (!decimal.TryParse(memory, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var size) || size <= 0)
                throw new InvalidDataException();
        }
        return snapshot.Groups.Count;
    }

    private static async Task CheckImportAsync(string temp, CancellationToken token)
    {
        var sample = Sample();
        var directory = Directory.CreateDirectory(Path.Combine(temp, "fw-probe-" + Guid.NewGuid().ToString("N")));
        var path = Path.Combine(directory.FullName, "synthetic" + sample.Extension);
        try
        {
            await File.WriteAllTextAsync(path, sample.Data, token).ConfigureAwait(false);
            var result = await ImportAsync(path, token).ConfigureAwait(false);
            if (result.Errors.Count != 0 || result.Batch.Coverage.Single() is not
                { SourceType: SourceType.Imported, State: CoverageState.Partial })
                throw new InvalidDataException();

            var record = result.Batch.Events.Single();
            if (record.Platform != sample.Platform || record.Field("ExceptionCode") != sample.Code ||
                record.TimestampUtc != Capture || record.Process != "SyntheticProbe.exe" || record.RawData is not null)
                throw new InvalidDataException();
            var scan = new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(result.Batch, Capture.AddMinutes(-1), Capture.AddMinutes(1), token);
            if (scan.Incidents.Single() is not { Category: IncidentCategory.ApplicationCrash, FromImportedReport: true, IsHeadline: true })
                throw new InvalidDataException();

            await File.WriteAllTextAsync(path, "invalid", token).ConfigureAwait(false);
            var invalid = await ImportAsync(path, token).ConfigureAwait(false);
            if (invalid.Errors.Count == 0 || invalid.Batch.Events.Count != 0) throw new InvalidDataException();
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    private static Task<ImportResult> ImportAsync(string path, CancellationToken token) =>
#if WINDOWS
        WindowsImportService.ImportAsync([path], token);
#else
        PortableCrashReader.ImportAsync(path, token);
#endif

    private static (string Extension, string Platform, string Code, string Data) Sample()
    {
        if (OperatingSystem.IsWindows())
            return (".wer", "Windows", "0xC0000005", "EventType=APPCRASH\nAppName=SyntheticProbe.exe\n" +
                "FaultModuleName=Synthetic.dll\nSig[6].Value=0xC0000005\nEventTime=" +
                Capture.ToFileTime().ToString(CultureInfo.InvariantCulture));
        if (OperatingSystem.IsMacOS())
            return (".ips", "macOS", "EXC_BAD_ACCESS", """
                {"bug_type":"309","incident_id":"abc00000-0000-0000-0000-000000000001"}
                {"captureTime":"2026-11-16 21:00:00 +0100","procName":"SyntheticProbe.exe","pid":77,"exception":{"type":"EXC_BAD_ACCESS"}}
                """);
        return (".jsonl", "Linux", "11", """
            {"MESSAGE_ID":"fc2e22bc6ee647b6b90729ab34a250b1","_EXE":"/usr/lib/systemd/systemd-coredump","COREDUMP_SIGNAL":"11","COREDUMP_PID":"77","COREDUMP_EXE":"/synthetic/SyntheticProbe.exe","COREDUMP_TIMESTAMP":"1794859200000000","__REALTIME_TIMESTAMP":"1794859205000000"}
            """);
    }
}
