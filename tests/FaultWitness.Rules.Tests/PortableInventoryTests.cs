using System.Text;
using FaultWitness.Core;
using FaultWitness.Platform;

namespace FaultWitness.Rules.Tests;

public sealed class PortableInventoryTests
{
    private static readonly PortableInventory.RuntimeFacts Facts = new("Synthetic OS", "Arm64", "Arm64", 3);

    private static InventoryField Field(SystemInventorySnapshot snapshot, string key)
        => Assert.Single(snapshot.Groups.SelectMany(group => group.Devices).SelectMany(device => device.Fields),
            field => field.Key == key);

    [Fact]
    public void LinuxUsesOnlyNamedPropertiesAndAttributesEachValue()
    {
        var snapshot = PortableInventory.Collect(Facts, false, path => path switch
        {
            "/proc/sys/kernel/osrelease" => "6.12.0-test\n"u8.ToArray(),
            "/proc/cpuinfo" => "processor : 0\nmodel name\t: Sample Chip\nSerial: ignored\n"u8.ToArray(),
            "/proc/meminfo" => "MemFree: 500 kB\nMemTotal:    7864320 kB\n"u8.ToArray(),
            "/sys/class/dmi/id/board_name" => "Test Board\n"u8.ToArray(),
            "/sys/class/dmi/id/bios_version" => "F.02\n"u8.ToArray(),
            "/sys/class/dmi/id/sys_vendor" or "/sys/class/dmi/id/board_vendor" or "/sys/class/dmi/id/product_name"
                or "/sys/class/dmi/id/bios_vendor" or "/sys/class/dmi/id/bios_date"
                or "/sys/firmware/devicetree/base/model" => null,
            _ => throw new InvalidOperationException(path)
        }, CancellationToken.None);

        Assert.Equal(3, snapshot.Groups.Count);
        Assert.Equal("Synthetic OS", Field(snapshot, "InventoryOperatingSystem").Value);
        Assert.Equal("6.12.0-test", Field(snapshot, "InventoryBuildNumber").Value);
        Assert.Equal("Sample Chip", Field(snapshot, "InventoryProcessor").Value);
        Assert.Equal("3", Field(snapshot, "InventoryProcessorLogical").Value);
        Assert.Equal("7.5", Field(snapshot, "InventoryMemoryGiB").Value);
        Assert.Equal("/proc/meminfo", Field(snapshot, "InventoryMemoryGiB").Source);
        Assert.Equal("Test Board", Field(snapshot, "InventoryBoardModel").Value);
        Assert.Equal("F.02", Field(snapshot, "InventoryBiosVersion").Value);
        Assert.DoesNotContain("ignored", snapshot.ToSummary().Values);
    }

    [Fact]
    public void LinuxArmUsesPartCodesAndDeviceTreeWhenDmiIsMissing()
    {
        var snapshot = PortableInventory.Collect(Facts, false, path => path switch
        {
            "/proc/cpuinfo" => "CPU implementer : 0x41\nCPU part : 0xd03\n\nCPU part : 0xd04\n"u8.ToArray(),
            "/sys/firmware/devicetree/base/model" => "Board A\0"u8.ToArray(),
            _ => throw new FileNotFoundException()
        }, CancellationToken.None);

        Assert.Equal("ARM 0x41 / 0xd03", Field(snapshot, "InventoryProcessor").Value);
        Assert.Equal("Board A", Field(snapshot, "InventoryComputerModel").Value);
        Assert.Equal("/sys/firmware/devicetree/base/model", Field(snapshot, "InventoryComputerModel").Source);
        Assert.Equal(InventoryAvailability.Unavailable, Field(snapshot, "InventoryMemoryGiB").Availability);
    }

    [Fact]
    public void MacDecodesNativeIntegerWidthsAndTerminatedStrings()
    {
        var snapshot = PortableInventory.Collect(Facts, true, name => name switch
        {
            "kern.osversion" => "25A001\0"u8.ToArray(),
            "machdep.cpu.brand_string" => "Sample CPU\0"u8.ToArray(),
            "hw.physicalcpu" => BitConverter.GetBytes(6),
            "hw.logicalcpu" => BitConverter.GetBytes(12),
            "hw.memsize" => BitConverter.GetBytes(16L << 30),
            "hw.model" => "Sample1,1\0"u8.ToArray(),
            "hw.targettype" => null,
            _ => throw new InvalidOperationException(name)
        }, CancellationToken.None);

        Assert.Equal("25A001", Field(snapshot, "InventoryBuildNumber").Value);
        Assert.Equal("Sample CPU", Field(snapshot, "InventoryProcessor").Value);
        Assert.Equal("6", Field(snapshot, "InventoryProcessorCores").Value);
        Assert.Equal("12", Field(snapshot, "InventoryProcessorLogical").Value);
        Assert.Equal("16", Field(snapshot, "InventoryMemoryGiB").Value);
        Assert.Equal("sysctl hw.memsize", Field(snapshot, "InventoryMemoryGiB").Source);
        Assert.Equal("Sample1,1", Field(snapshot, "InventoryComputerModel").Value);
    }

    [Fact]
    public void MacInvalidOrDeniedSourcesPreserveOnlyAvailableSummaryValues()
    {
        var snapshot = PortableInventory.Collect(Facts, true, name => name switch
        {
            "kern.osversion" => throw new EntryPointNotFoundException(),
            "machdep.cpu.brand_string" => [0xff],
            "hw.physicalcpu" => BitConverter.GetBytes(-1),
            "hw.logicalcpu" => BitConverter.GetBytes(8L),
            "hw.memsize" => BitConverter.GetBytes(8),
            _ => throw new UnauthorizedAccessException()
        }, CancellationToken.None);
        Assert.Equal(InventoryAvailability.AccessDenied, snapshot.Groups[2].Availability);
        Assert.Equal(InventoryAvailability.Unavailable, Field(snapshot, "InventoryProcessor").Availability);
        Assert.Equal("3", Field(snapshot, "InventoryProcessorLogical").Value);
        Assert.Equal(".NET Environment.ProcessorCount", Field(snapshot, "InventoryProcessorLogical").Source);
        Assert.Equal(4, snapshot.ToSummary().Count);
    }

    [Theory]
    [InlineData("MemTotal: 1048576 MB")]
    [InlineData("MemTotal: 9223372036854775807 kB")]
    [InlineData("MemTotal: -1 kB")]
    [InlineData("MemTotal: 0 kB")]
    public void LinuxRejectsMalformedValues(string meminfo)
    {
        var snapshot = PortableInventory.Collect(Facts, false, path => path switch
        {
            "/proc/meminfo" => Encoding.UTF8.GetBytes(meminfo),
            "/proc/cpuinfo" => Encoding.UTF8.GetBytes("model name: " + new string('x', 201)),
            _ => "invalid\0field"u8.ToArray()
        }, CancellationToken.None);
        Assert.Null(Field(snapshot, "InventoryMemoryGiB").Value);
        Assert.Null(Field(snapshot, "InventoryProcessor").Value);
        Assert.Equal(InventoryAvailability.Unavailable, snapshot.Groups[2].Availability);
    }

    [Fact]
    public void OversizeSourceStopsAfterBoundedPrefixWithoutPartialLines()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("ok\n" + new string('x', 100000)));
        Assert.Equal("ok\n", Encoding.UTF8.GetString(PortableInventory.ReadPrefix(stream, CancellationToken.None)));
        Assert.Equal(65537L, stream.Position);
    }

    [Fact]
    public void CancellationStopsFurtherProbes()
    {
        using var source = new CancellationTokenSource();
        int reads = 0;
        Assert.Throws<OperationCanceledException>(() => PortableInventory.Collect(Facts, false, _ =>
        {
            reads++;
            source.Cancel();
            return null;
        }, source.Token));
        Assert.Equal(1, reads);
    }
}
