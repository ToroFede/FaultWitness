using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using FaultWitness.Core;

namespace FaultWitness.Platform;

public static class InventoryGroups
{
    public const string InventoryGroupOperatingSystem = nameof(InventoryGroupOperatingSystem);
    public const string InventoryGroupProcessorMemory = nameof(InventoryGroupProcessorMemory);
    public const string InventoryGroupGraphics = nameof(InventoryGroupGraphics);
    public const string InventoryGroupFirmware = nameof(InventoryGroupFirmware);
    public const string InventoryGroupStorage = nameof(InventoryGroupStorage);
    public const string InventoryGroupDrivers = nameof(InventoryGroupDrivers);
}

public static class PortableInventory
{
    internal sealed record RuntimeFacts(string System, string Architecture, string Process, int Logical);

    public static SystemInventorySnapshot Read(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var facts = new RuntimeFacts(RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.ProcessArchitecture.ToString(), Environment.ProcessorCount);
        if (OperatingSystem.IsLinux())
            return Collect(facts, false, path =>
            {
                using var stream = File.OpenRead(path);
                return ReadPrefix(stream, token);
            }, token);
        if (OperatingSystem.IsMacOS()) return Collect(facts, true, ReadMac, token);
        return new([SystemGroup(facts), Group(InventoryGroups.InventoryGroupProcessorMemory, "processor",
            ".NET Environment", [LogicalCount(facts)])]);
    }

    private const int Limit = 65536;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    // procfs often reports a zero file length. Stop at a complete line in large CPU listings.
    internal static byte[] ReadPrefix(Stream stream, CancellationToken token)
    {
        byte[] buffer = new byte[Limit + 1];
        int length = 0;
        while (length < buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            int count = stream.Read(buffer, length, Math.Min(4096, buffer.Length - length));
            if (count == 0) break;
            length += count;
        }
        if (length > Limit) length = Array.LastIndexOf(buffer, (byte)'\n', Limit - 1) + 1;
        return buffer[..length];
    }

    private static byte[]? ReadMac(string name)
    {
        byte[] buffer = new byte[512];
        nuint size = (nuint)buffer.Length;
        if (Sysctl(name, buffer, ref size, 0, 0) != 0)
        {
            if (Marshal.GetLastPInvokeError() is 1 or 13) throw new UnauthorizedAccessException();
            return null;
        }
        return size <= (nuint)buffer.Length ? buffer[..(int)size] : null;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2101", Justification = "Darwin sysctlbyname takes fixed ASCII identifiers encoded as UTF-8.")]
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "sysctlbyname", ExactSpelling = true, SetLastError = true)]
    private static extern int Sysctl([MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [Out] byte[] value, ref nuint size, nint newValue, nuint newSize);

    internal static SystemInventorySnapshot Collect(RuntimeFacts facts, bool mac, Func<string, byte[]?> read,
        CancellationToken token)
    {
        InventoryField Probe(string key, string source, Func<byte[], string?> parse)
        {
            token.ThrowIfCancellationRequested();
            string? value = null;
            var status = InventoryAvailability.Unavailable;
            try
            {
                if (read(source) is { Length: > 0 and <= Limit } data)
                {
                    var text = parse(data)?.Trim();
                    if (text is { Length: > 0 and <= 200 } && !text.Any(char.IsControl)
                        && !text.Any(c => char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                    {
                        value = text;
                        status = InventoryAvailability.Available;
                    }
                }
            }
            catch (UnauthorizedAccessException) { status = InventoryAvailability.AccessDenied; }
            catch (Exception ex) when (ex is IOException or DecoderFallbackException or DllNotFoundException
                or EntryPointNotFoundException or BadImageFormatException) { }
            token.ThrowIfCancellationRequested();
            return new(key, value, status) { Source = mac ? "sysctl " + source : source };
        }

        var system = SystemGroup(facts, mac ? Probe("InventoryBuildNumber", "kern.osversion", Text)
            : Probe("InventoryBuildNumber", "/proc/sys/kernel/osrelease", Text));
        var logical = LogicalCount(facts);
        List<InventoryField> processor;
        List<InventoryField> firmware;
        if (mac)
        {
            var count = Probe("InventoryProcessorLogical", "hw.logicalcpu", Count);
            processor = [
                Probe("InventoryProcessor", "machdep.cpu.brand_string", Text),
                Probe("InventoryProcessorCores", "hw.physicalcpu", Count),
                count.Value is null ? logical : count,
                Probe("InventoryMemoryGiB", "hw.memsize", bytes => bytes.Length == 8 ? GiB(BitConverter.ToInt64(bytes)) : null)
            ];
            firmware = [
                Probe("InventoryComputerModel", "hw.model", Text),
                Probe("InventoryBoardModel", "hw.targettype", Text)
            ];
        }
        else
        {
            processor = [
                Probe("InventoryProcessor", "/proc/cpuinfo", LinuxProcessor),
                logical,
                Probe("InventoryMemoryGiB", "/proc/meminfo", LinuxMemory)
            ];
            const string dmi = "/sys/class/dmi/id/";
            firmware = [
                Probe("InventoryComputerManufacturer", dmi + "sys_vendor", Text),
                Probe("InventoryComputerModel", dmi + "product_name", Text),
                Probe("InventoryBoardManufacturer", dmi + "board_vendor", Text),
                Probe("InventoryBoardModel", dmi + "board_name", Text),
                Probe("InventoryBiosVendor", dmi + "bios_vendor", Text),
                Probe("InventoryBiosVersion", dmi + "bios_version", Text),
                Probe("InventoryBiosDate", dmi + "bios_date", Text)
            ];
            if (firmware[1].Value is null)
            {
                var model = Probe("InventoryComputerModel", "/sys/firmware/devicetree/base/model", Text);
                if (model.Value is not null) firmware[1] = model;
            }
        }
        return new([system,
            Group(InventoryGroups.InventoryGroupProcessorMemory, "processor", mac ? "sysctl" : "procfs / .NET", processor),
            Group(InventoryGroups.InventoryGroupFirmware, "firmware", mac ? "sysctl" : "sysfs", firmware)]);
    }

    private static InventoryGroup SystemGroup(RuntimeFacts facts, InventoryField? build = null)
    {
        List<InventoryField> fields =
        [
            new("InventoryOperatingSystem", facts.System),
            new("InventoryArchitecture", facts.Architecture),
            new("InventoryProcessArchitecture", facts.Process)
        ];
        if (build is not null) fields.Add(build);
        return Group(InventoryGroups.InventoryGroupOperatingSystem, "os", ".NET RuntimeInformation", fields);
    }

    private static InventoryField LogicalCount(RuntimeFacts facts)
        => new("InventoryProcessorLogical", facts.Logical.ToString(CultureInfo.InvariantCulture))
            { Source = ".NET Environment.ProcessorCount" };

    private static InventoryGroup Group(string key, string id, string source, List<InventoryField> fields)
        => new(key, [new InventoryDevice(id, fields)])
        {
            Source = source,
            IsPartial = true,
            Availability = fields.Exists(f => f.Value is not null) ? InventoryAvailability.Available
                : fields.Exists(f => f.Availability == InventoryAvailability.AccessDenied)
                    ? InventoryAvailability.AccessDenied : InventoryAvailability.Unavailable
        };

    private static string Text(byte[] bytes) => Utf8.GetString(bytes).TrimEnd('\0');

    private static string? Count(byte[] bytes)
    {
        int count = bytes.Length == 4 ? BitConverter.ToInt32(bytes) : 0;
        return count > 0 ? count.ToString(CultureInfo.InvariantCulture) : null;
    }

    private static string? GiB(long bytes)
        => bytes > 0 ? (bytes / 1073741824d).ToString(bytes < 1073741824 ? "0.##########" : "0.##", CultureInfo.InvariantCulture) : null;

    private static string? LinuxMemory(byte[] bytes)
    {
        foreach (var line in Text(bytes).AsSpan().EnumerateLines())
        {
            if (!line.StartsWith("MemTotal:", StringComparison.Ordinal)) continue;
            var number = line[9..].Trim();
            if (number.EndsWith(" kB", StringComparison.Ordinal)
                && long.TryParse(number[..^3].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long kb)
                && kb <= long.MaxValue / 1024)
                return GiB(kb * 1024);
        }
        return null;
    }

    private static string? LinuxProcessor(byte[] bytes)
    {
        string? vendor = null, part = null;
        foreach (var line in Text(bytes).AsSpan().EnumerateLines())
        {
            if (line.IsEmpty && (vendor != null || part != null)) break;
            int separator = line.IndexOf(':');
            if (separator <= 0) continue;
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (key is "model name" or "Processor") return value.ToString();
            if (key is "CPU implementer") vendor = value.ToString();
            if (key is "CPU part") part = value.ToString();
        }
        return vendor != null && part != null ? $"ARM {vendor} / {part}" : null;
    }
}
