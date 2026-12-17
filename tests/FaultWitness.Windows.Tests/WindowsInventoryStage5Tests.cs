using System.Runtime.InteropServices;
using FaultWitness.Core;
using FaultWitness.Platform.Windows;

namespace FaultWitness.Windows.Tests;

public sealed class WindowsInventoryStage5Tests
{
    [Fact]
    public async Task MapsCoverageAndKeepsProgramDataOutsidePortableSummary()
    {
        var snapshot = await new WindowsSystemInventory(new SupplementalWmi(), new SyntheticNative()).GetAsync(default);
        var ram = snapshot.Groups.Single(group => group.Key == WindowsSystemInventory.MemoryModules);
        Assert.Equal("Win32_PhysicalMemory", ram.Source);
        Assert.Contains(ram.Devices[0].Fields, field => field is { Key: "InventoryMemoryType", Value: "DDR5" });
        Assert.Contains(ram.Devices[0].Fields, field => field is { Key: "InventoryMemoryConfiguredSpeed", Value: "6000" });
        Assert.DoesNotContain(ram.Devices[0].Fields, field => field.Key.Contains("Xmp", StringComparison.OrdinalIgnoreCase));

        var security = snapshot.Groups.Single(group => group.Key == WindowsSystemInventory.Security);
        Assert.True(security.IsPartial);
        var deviceGuard = security.Devices.Single(device => device.Source == "Win32_DeviceGuard");
        Assert.Contains(deviceGuard.Fields, field => field is { Key: "InventoryMemoryIntegrity", Value: "InventoryRunning" });
        var defender = security.Devices.Single(device => device.Source == "MSFT_MpComputerStatus");
        Assert.Equal(InventoryAvailability.AccessDenied, defender.Fields.Single().Availability);
        Assert.Contains(security.Devices, device => device.Fields.Any(field => field.Key == "InventorySecureBoot"));

        var service = snapshot.Groups.Single(group => group.Key == WindowsSystemInventory.Services).Devices.Single();
        Assert.Contains(service.Fields, field => field is { Key: "InventoryServiceState", Value: "InventoryRunning", ValueIsLocalizationKey: true });
        Assert.Contains(service.Fields, field => field is { Key: "InventoryServiceStartMode", Value: "InventoryManual", ValueIsLocalizationKey: true });

        Assert.Contains(snapshot.Groups.Single(group => group.Key == WindowsSystemInventory.Applications).Devices,
            device => device.Fields.Any(field => field.Value == "Program privacy sentinel"));
        Assert.DoesNotContain(snapshot.ToSummary().Values, value => value == "Program privacy sentinel");
        Assert.DoesNotContain(snapshot.ToSummary().Keys, key => key.Contains("InventoryGroupServices", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LargeSourcesAreCappedAndMarkedPartial()
    {
        var injection = new SupplementalWmi { ServiceCount = 2049 };
        var snapshot = await new WindowsSystemInventory(injection, new SyntheticNative()).GetAsync(default);
        var services = snapshot.Groups.Single(group => group.Key == WindowsSystemInventory.Services);
        Assert.Equal(2048, services.Devices.Count);
        Assert.True(services.IsPartial);
    }

    [Fact]
    public void Win32DisplayLayoutMatchesNativeAbiAndPreservesFractionalRefresh()
    {
        Assert.Equal(72, Marshal.SizeOf<WindowsDisplayInventory.PathInfo>());
        Assert.Equal(64, Marshal.SizeOf<WindowsDisplayInventory.ModeInfo>());
        Assert.Equal(420, Marshal.SizeOf<WindowsDisplayInventory.TargetName>());
        Assert.Equal(84, Marshal.SizeOf<WindowsDisplayInventory.SourceName>());
        Assert.Equal(36, Marshal.SizeOf<WindowsDisplayInventory.ColorInfo>());
        Assert.Equal(220, Marshal.SizeOf<WindowsDisplayInventory.DevMode>());
        Assert.Equal(840, Marshal.SizeOf<WindowsDisplayInventory.DisplayDevice>());
        Assert.Equal(324, Marshal.OffsetOf<WindowsDisplayInventory.DisplayDevice>(nameof(WindowsDisplayInventory.DisplayDevice.StateFlags)).ToInt32());
        Assert.Equal(28, Marshal.OffsetOf<WindowsDisplayInventory.ModeInfo>(nameof(WindowsDisplayInventory.ModeInfo.SourceX)).ToInt32());
        Assert.Equal(32, Marshal.OffsetOf<WindowsDisplayInventory.ModeInfo>(nameof(WindowsDisplayInventory.ModeInfo.SourceY)).ToInt32());
        Assert.Equal(16, Marshal.OffsetOf<WindowsDisplayInventory.VideoSignal>(nameof(WindowsDisplayInventory.VideoSignal.VerticalRefresh)).ToInt32());
        Assert.Equal("59.94 Hz", WindowsDisplayInventory.Rate(60_000, 1001));
        Assert.Null(WindowsDisplayInventory.Rate(60_000, 0));
        Assert.Null(WindowsDisplayInventory.Rate(0, 1001));
    }

    [Fact]
    public void DisplayRoleRequiresAnUnambiguousActiveDesktopSource()
    {
        WindowsDisplayInventory.DisplayDevice[] devices = [
            new() { Name = "A", StateFlags = 1 },
            new() { Name = "B", StateFlags = 5 },
            new() { Name = "detached", StateFlags = 4 },
            new() { Name = "mirror", StateFlags = 9 }
        ];
        var primary = WindowsDisplayInventory.DisplayRole("b", devices);
        Assert.Equal("InventoryDisplayPrimary", primary.Value);
        Assert.True(primary.ValueIsLocalizationKey);
        Assert.Equal("EnumDisplayDevices", primary.Source);
        Assert.Equal("InventoryDisplaySecondary", WindowsDisplayInventory.DisplayRole("A", devices).Value);
        foreach (var source in new[] { null, "", "missing", "detached", "mirror" })
            Assert.Equal(InventoryAvailability.Unavailable, WindowsDisplayInventory.DisplayRole(source, devices).Availability);
        Assert.Null(WindowsDisplayInventory.DisplayRole("B", [.. devices, devices[1]]).Value);
    }

    [Fact]
    public void DesktopPositionRequiresValidSourceModeAndKeepsSignedOffsets()
    {
        var mode = new WindowsDisplayInventory.ModeInfo { Type = 1, SourceWidth = 2560, SourceHeight = 1440 };
        Assert.Equal("X 0   Y 0", WindowsDisplayInventory.DesktopPosition(mode).Value);
        Assert.Equal("X -2560   Y -80", WindowsDisplayInventory.DesktopPosition(mode with { SourceX = -2560, SourceY = -80 }).Value);
        Assert.Null(WindowsDisplayInventory.DesktopPosition(null).Value);
        Assert.Null(WindowsDisplayInventory.DesktopPosition(mode with { Type = 2 }).Value);
        Assert.Null(WindowsDisplayInventory.DesktopPosition(mode with { SourceWidth = 0 }).Value);
    }

    private sealed class SupplementalWmi : IWindowsInventoryDataSource
    {
        public int ServiceCount { get; init; } = 1;

        public Task<IReadOnlyList<WindowsInventoryRow>> QueryAsync(string wmiNamespace, string query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IReadOnlyList<WindowsInventoryRow> rows = query switch
            {
                _ when query.Contains("Win32_PhysicalMemory", StringComparison.Ordinal) =>
                    [new(new Dictionary<string, object?> { ["Capacity"] = 17179869184L, ["ConfiguredClockSpeed"] = 6000, ["SMBIOSMemoryType"] = 34 })],
                _ when query.Contains("Win32_DeviceGuard", StringComparison.Ordinal) && wmiNamespace == @"root\Microsoft\Windows\DeviceGuard" =>
                    [new(new Dictionary<string, object?> { ["VirtualizationBasedSecurityStatus"] = 2, ["SecurityServicesRunning"] = new uint[] { 2 } })],
                _ when query.Contains("MSFT_MpComputerStatus", StringComparison.Ordinal) && wmiNamespace == @"root\Microsoft\Windows\Defender" =>
                    throw new UnauthorizedAccessException(),
                _ when query.Contains("Win32_Service", StringComparison.Ordinal) => Enumerable.Range(0, ServiceCount).Select(index =>
                    new WindowsInventoryRow(new Dictionary<string, object?> { ["Name"] = "Service " + index, ["State"] = "Running", ["StartMode"] = "Manual" })).ToArray(),
                _ => []
            };
            return Task.FromResult(rows);
        }

        public Task<IReadOnlyDictionary<string, object?>> ReadRegistryAsync(string subKey, IReadOnlyList<string> names, CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string, object?>>(new Dictionary<string, object?>());
    }

    private sealed class SyntheticNative : IWindowsInventoryNativeSource
    {
        public InventoryGroup ReadApplications(CancellationToken token) =>
            new(WindowsSystemInventory.Applications, [new("demo", [new("InventoryApplicationName", "Program privacy sentinel")])]);

        public InventoryGroup ReadDisplays(CancellationToken token) => new(WindowsSystemInventory.Displays, []);

        public InventoryGroup ReadGaming(CancellationToken token) => new(WindowsSystemInventory.Gaming, []);

        public InventoryGroup ReadPower(CancellationToken token) => new(WindowsSystemInventory.Power, []);

        public InventoryGroup ReadSecureBoot(CancellationToken token) =>
            new(WindowsSystemInventory.Security, [new("boot", [WindowsSystemInventory.State("InventorySecureBoot", true)])]);

        public InventoryGroup ReadStartup(CancellationToken token) => new(WindowsSystemInventory.Startup, []);
    }
}
