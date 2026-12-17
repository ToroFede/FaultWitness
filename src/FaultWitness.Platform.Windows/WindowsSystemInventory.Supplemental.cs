using System.Globalization;
using FaultWitness.Core;

namespace FaultWitness.Platform.Windows;

public sealed partial class WindowsSystemInventory
{
    internal const string MemoryModules = "InventoryGroupMemoryModules";
    internal const string Displays = "InventoryGroupDisplays";
    internal const string Power = "InventoryGroupPower";
    internal const string Gaming = "InventoryGroupGaming";
    internal const string Security = "InventoryGroupSecurity";
    internal const string Updates = "InventoryGroupUpdates";
    internal const string Applications = "InventoryGroupApplications";
    internal const string Services = "InventoryGroupServices";
    internal const string Startup = "InventoryGroupStartup";

    private async Task<InventoryGroup[]> ReadSupplementalAsync(CancellationToken token)
    {
        var ram = SupplementalQueryAsync(MemoryModules, "InventoryMemoryNote",
            "SELECT DeviceLocator,Manufacturer,PartNumber,Capacity,ConfiguredClockSpeed,SMBIOSMemoryType FROM Win32_PhysicalMemory",
            row => [
                V("InventoryMemorySlot", row, "DeviceLocator"), V("InventoryMemoryManufacturer", row, "Manufacturer"),
                V("InventoryMemoryPart", row, "PartNumber"), Size("InventoryMemoryGiB", row, "Capacity"),
                Positive("InventoryMemoryConfiguredSpeed", row, "ConfiguredClockSpeed"),
                RamType(S(row, "SMBIOSMemoryType"))
            ], token);

        var updates = SupplementalQueryAsync(Updates, "InventoryUpdatesNote",
            "SELECT HotFixID,Description,InstalledOn FROM Win32_QuickFixEngineering",
            row => [
                V("InventoryUpdateIdentifier", row, "HotFixID"),
                V("InventoryUpdateDescription", row, "Description"),
                InstallationDate(S(row, "InstalledOn"))
            ], token, limit: InventoryRowLimit);

        var services = SupplementalQueryAsync(Services, "InventoryServicesNote",
            "SELECT Name,DisplayName,State,StartMode FROM Win32_Service",
            row => [
                V("InventoryServiceDisplayName", row, "DisplayName"),
                V("InventoryServiceName", row, "Name"),
                ServiceState(S(row, "State")),
                ServiceStartMode(S(row, "StartMode"))
            ], token, limit: InventoryRowLimit, sortByName: true);

        var virtualizationSecurity = SupplementalQueryAsync(Security, null,
            "SELECT VirtualizationBasedSecurityStatus,SecurityServicesRunning FROM Win32_DeviceGuard",
            row => [
                S(row, "VirtualizationBasedSecurityStatus") switch
                {
                    "0" => Label("InventoryVbs", "InventoryDisabled"),
                    "1" => Label("InventoryVbs", "InventoryEnabledNotRunning"),
                    "2" => Label("InventoryVbs", "InventoryRunning"),
                    _ => Missing("InventoryVbs")
                },
                SecurityService(row, 1, "InventoryCredentialGuard"),
                SecurityService(row, 2, "InventoryMemoryIntegrity")
            ], token, @"root\Microsoft\Windows\DeviceGuard");

        var defender = SupplementalQueryAsync(Security, null,
            "SELECT AntivirusEnabled,RealTimeProtectionEnabled FROM MSFT_MpComputerStatus",
            row => [
                ObservedBoolean("InventoryDefenderAntivirus", row, "AntivirusEnabled"),
                ObservedBoolean("InventoryDefenderRealTime", row, "RealTimeProtectionEnabled")
            ], token, @"root\Microsoft\Windows\Defender");

        var boot = CollectNativeAsync(Security, @"HKLM\SYSTEM\CurrentControlSet\Control\SecureBoot\State", "InventorySecurityNote",
            (provider, innerToken) => provider.ReadSecureBoot(innerToken), token);
        var displays = CollectNativeAsync(Displays, "QueryDisplayConfig", "InventoryDisplaysNote",
            (provider, innerToken) => provider.ReadDisplays(innerToken), token);
        var power = CollectNativeAsync(Power, "PowerGetActiveScheme", "InventoryPowerNote",
            (provider, innerToken) => provider.ReadPower(innerToken), token);
        var gaming = CollectNativeAsync(Gaming, "Game Bar / Game DVR", "InventoryGamingNote",
            (provider, innerToken) => provider.ReadGaming(innerToken), token);
        var applications = CollectNativeAsync(Applications, @"...\CurrentVersion\Uninstall", "InventoryApplicationsNote",
            (provider, innerToken) => provider.ReadApplications(innerToken), token);
        var startup = CollectNativeAsync(Startup, "Run / RunOnce / Startup", "InventoryStartupNote",
            (provider, innerToken) => provider.ReadStartup(innerToken), token);

        await Task.WhenAll(ram, updates, services, virtualizationSecurity, defender, boot, displays, power, gaming, applications, startup)
            .ConfigureAwait(false);

        var securitySources = new[] { await virtualizationSecurity, await defender, await boot };
        var security = Combine(Security, "InventorySecurityNote", securitySources);
        return nativeSource is null
            ? [await ram, security, await updates, await services]
            : [await ram, await displays, await power, await gaming, security, await updates, await applications, await services, await startup];
    }

    private async Task<InventoryGroup> SupplementalQueryAsync(string key, string? note, string query,
        Func<WindowsInventoryRow, IReadOnlyList<InventoryField>> map, CancellationToken token,
        string wmiNamespace = @"root\CIMV2", int limit = 64, bool sortByName = false)
    {
        var result = await Query(query, token, wmiNamespace, limit).ConfigureAwait(false);
        var sourceName = WmiClass(query);
        var devices = result.Rows.Select((row, index) => new InventoryDevice(sourceName + index, map(row))).ToArray();
        if (sortByName) Array.Sort(devices, (left, right) =>
            StringComparer.OrdinalIgnoreCase.Compare(left.Fields[0].Value, right.Fields[0].Value));

        return new(key, devices)
        {
            IncludeInSummary = false, Source = sourceName, NoteKey = note,
            Availability = result.State, IsPartial = result.IsPartial
        };
    }

    private async Task<InventoryGroup> CollectNativeAsync(string key, string sourceName, string? note,
        Func<IWindowsInventoryNativeSource, CancellationToken, InventoryGroup> collect, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            if (nativeSource is null) throw new PlatformNotSupportedException();
            var group = await Task.Run(() => collect(nativeSource, timeout.Token), timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            return group with { IncludeInSummary = false, Source = sourceName, NoteKey = note };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception) when (Expected(exception))
        {
            return new(key, [])
            {
                IncludeInSummary = false, Source = sourceName, NoteKey = note, Availability = FailureState(exception)
            };
        }
    }

    internal static InventoryGroup Combine(string key, string? note, IReadOnlyList<InventoryGroup> sources)
    {
        var sourceNames = sources.Select(source => source.Source).Where(source => !string.IsNullOrEmpty(source)).Distinct().ToArray();
        var devices = sources.SelectMany(source => source.Availability == InventoryAvailability.Available
            ? source.Devices.Select(device => device with { Source = device.Source ?? source.Source })
            : [new InventoryDevice(source.Source ?? key, [new InventoryField("InventorySourceStatus", null, source.Availability)])
                { Source = source.Source }]).ToArray();
        var hasAvailableSource = sources.Any(source => source.Availability == InventoryAvailability.Available);
        return new(key, devices)
        {
            IncludeInSummary = false,
            Source = string.Join(" · ", sourceNames),
            NoteKey = note,
            Availability = hasAvailableSource ? InventoryAvailability.Available : sources[0].Availability,
            IsPartial = sources.Any(source => source.IsPartial || source.Availability != InventoryAvailability.Available)
        };
    }

    private static string WmiClass(string query) => query[(query.IndexOf(" FROM ", StringComparison.Ordinal) + 6)..].Split(' ', 2)[0];

    internal static InventoryField Missing(string key) => new(key, null, InventoryAvailability.Unavailable);
    internal static InventoryField Label(string key, string valueKey) => new(key, valueKey) { ValueIsLocalizationKey = true };
    internal static InventoryField State(string key, bool active) => Label(key, active ? "InventoryEnabled" : "InventoryDisabled");

    private static InventoryField Positive(string key, WindowsInventoryRow row, string property) =>
        uint.TryParse(S(row, property), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? new(key, value.ToString(CultureInfo.InvariantCulture)) : Missing(key);

    private static InventoryField RamType(string? type) => type switch
    {
        "20" => new("InventoryMemoryType", "DDR"), "21" => new("InventoryMemoryType", "DDR2"),
        "24" => new("InventoryMemoryType", "DDR3"), "26" => new("InventoryMemoryType", "DDR4"),
        "27" => new("InventoryMemoryType", "LPDDR"), "28" => new("InventoryMemoryType", "LPDDR2"),
        "29" => new("InventoryMemoryType", "LPDDR3"), "30" => new("InventoryMemoryType", "LPDDR4"),
        "34" => new("InventoryMemoryType", "DDR5"), "35" => new("InventoryMemoryType", "LPDDR5"),
        _ => Missing("InventoryMemoryType")
    };

    private static InventoryField ObservedBoolean(string key, WindowsInventoryRow row, string property) =>
        bool.TryParse(S(row, property), out var active) ? State(key, active) : Missing(key);

    private static InventoryField SecurityService(WindowsInventoryRow row, int service, string key) =>
        row.Values.TryGetValue("SecurityServicesRunning", out var value) && value is Array observed && observed.Length > 0
            ? Label(key, observed.Cast<object>().Any(item => item is uint code && code == service) ? "InventoryRunning" : "InventoryNotRunning")
            : Missing(key);

    private static InventoryField ServiceState(string? state) => state switch
    {
        "Stopped" => Label("InventoryServiceState", "InventoryNotRunning"),
        "Running" => Label("InventoryServiceState", "InventoryRunning"),
        "Paused" => Label("InventoryServiceState", "InventoryPaused"),
        "Start Pending" or "Stop Pending" or "Continue Pending" or "Pause Pending" =>
            Label("InventoryServiceState", "InventoryPending"),
        _ => Missing("InventoryServiceState")
    };

    private static InventoryField ServiceStartMode(string? mode) => mode switch
    {
        "Auto" => Label("InventoryServiceStartMode", "InventoryAutomatic"),
        "Manual" => Label("InventoryServiceStartMode", "InventoryManual"),
        "Disabled" => Label("InventoryServiceStartMode", "InventoryDisabled"),
        "Boot" or "System" => Label("InventoryServiceStartMode", "InventoryAtBoot"),
        _ => Missing("InventoryServiceStartMode")
    };

    private static InventoryField InstallationDate(string? date) =>
        string.IsNullOrWhiteSpace(date) ? Missing("InventoryUpdateInstalledOn")
            : new("InventoryUpdateInstalledOn", date.Trim());
}
