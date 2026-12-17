using System.Buffers.Binary;
using System.Text;
using FaultWitness.Core;

namespace FaultWitness.Platform.Windows;

/// <summary>Reads documented user-mode streams. Never maps the file or reads captured memory ranges.</summary>
internal sealed class MinidumpReader(Stream input)
{
    internal const long MaximumFileBytes = 1024L * 1024 * 1024;
    private const int MaxStreams = 512;
    private const int MaxModules = 1024;
    private const int MaxNameBytes = 4096;
    private const int ModuleSize = 108;
    private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);
    private readonly long length = input.Length;

    public async Task<(DumpFormat Format, DumpReadStatus Status, DumpMetadata? Metadata)> ReadAsync(
        DumpOrigin origin, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (length < 8) return (DumpFormat.Unknown, DumpReadStatus.Corrupt, null);
        var magic = new byte[8];
        await ReadAtAsync(0, magic, token).ConfigureAwait(false);
        if (magic.AsSpan(0, 4).SequenceEqual("PAGE"u8) &&
            (magic.AsSpan(4).SequenceEqual("DUMP"u8) || magic.AsSpan(4).SequenceEqual("DU64"u8)))
            return (origin == DumpOrigin.LiveKernel ? DumpFormat.LiveKernel : DumpFormat.Kernel, DumpReadStatus.Unsupported, null);
        if (!magic.AsSpan(0, 4).SequenceEqual("MDMP"u8))
            return (DumpFormat.Unknown, DumpReadStatus.Unsupported, null);
        if (length > MaximumFileBytes) return (DumpFormat.Application, DumpReadStatus.TooLarge, null);
        if (U16(magic, 4) != 0xa793) return (DumpFormat.Application, DumpReadStatus.Unsupported, null);

        try
        {
            var header = new byte[32];
            await ReadAtAsync(0, header, token).ConfigureAwait(false);
            var streams = await ReadDirectoryAsync(U32(header, 8), U32(header, 12), token).ConfigureAwait(false);
            var system = await ReadSystemAsync(streams.GetValueOrDefault(7u), token).ConfigureAwait(false);
            var (pid, start) = await ReadProcessAsync(streams.GetValueOrDefault(15u), token).ConfigureAwait(false);
            var (exception, architecture) = await ReadExceptionAsync(streams.GetValueOrDefault(6u), token).ConfigureAwait(false);
            var modules = await ReadModulesAsync(streams.GetValueOrDefault(4u), token).ConfigureAwait(false);
            return (DumpFormat.Application, DumpReadStatus.Read, new DumpMetadata(Date(U32(header, 20)), U64(header, 24),
                pid, start, system, architecture, exception, modules, streams.ContainsKey(4),
                streams.ContainsKey(3) || streams.ContainsKey(8), streams.ContainsKey(5) || streams.ContainsKey(9)));
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or DecoderFallbackException)
        {
            return (DumpFormat.Application, DumpReadStatus.Corrupt, null);
        }
    }

    private async Task<Dictionary<uint, Location>> ReadDirectoryAsync(uint count, uint offset, CancellationToken token)
    {
        if (count > MaxStreams || (count > 0 && offset < 32)) throw new InvalidDataException();
        var locations = new Dictionary<uint, Location>();
        if (count == 0) return locations;
        var directory = new byte[count * 12];
        await ReadAtAsync(offset, directory, token).ConfigureAwait(false);
        for (var i = 0; i < directory.Length; i += 12)
        {
            var type = U32(directory, i);
            var location = new Location(U32(directory, i + 8), U32(directory, i + 4));
            if (location.Size == 0)
            {
                if (type is 4 or 6 or 7 or 15) throw new InvalidDataException();
                continue;
            }
            ValidateLocation(location);
            if (location.Offset < (long)offset + directory.Length && (long)location.Offset + location.Size > offset)
                throw new InvalidDataException();
            if (!locations.TryAdd(type, location) && type is 3 or 4 or 5 or 6 or 7 or 8 or 9 or 15)
                throw new InvalidDataException();
        }
        var knownStreams = locations.Where(stream => stream.Key is 3 or 4 or 5 or 6 or 7 or 8 or 9 or 15)
            .Select(stream => stream.Value).OrderBy(stream => stream.Offset).ToArray();
        for (var index = 1; index < knownStreams.Length; index++)
        {
            if (knownStreams[index].Offset < (long)knownStreams[index - 1].Offset + knownStreams[index - 1].Size)
                throw new InvalidDataException();
        }
        return locations;
    }

    private async Task<DumpArchitecture?> ReadSystemAsync(Location location, CancellationToken token)
    {
        if (location.Size == 0) return null;
        var data = await ReadPrefixAsync(location, 56, token).ConfigureAwait(false);
        return U16(data, 0) switch { 0 => DumpArchitecture.X86, 5 => DumpArchitecture.Arm, 9 => DumpArchitecture.X64, 12 => DumpArchitecture.Arm64, _ => null };
    }

    private async Task<(uint?, DateTimeOffset?)> ReadProcessAsync(Location location, CancellationToken token)
    {
        if (location.Size == 0) return (null, null);
        var data = await ReadPrefixAsync(location, 12, token).ConfigureAwait(false);
        var size = U32(data, 0);
        var flags = U32(data, 4);
        if (size < 12 || size > location.Size) throw new InvalidDataException();
        if ((flags & 2) == 0) return ((flags & 1) != 0 ? U32(data, 8) : null, null);
        if (size < 24) throw new InvalidDataException();
        var times = new byte[4];
        await ReadAtAsync((long)location.Offset + 12, times, token).ConfigureAwait(false);
        return ((flags & 1) != 0 ? U32(data, 8) : null, Date(U32(times, 0)));
    }

    private async Task<(DumpExceptionRecord?, DumpArchitecture?)> ReadExceptionAsync(Location location, CancellationToken token)
    {
        if (location.Size == 0) return (null, null);
        var data = await ReadPrefixAsync(location, 168, token).ConfigureAwait(false);
        if (U32(data, 32) > 15) throw new InvalidDataException();
        var context = new Location(U32(data, 164), U32(data, 160));
        var exception = new DumpExceptionRecord(U32(data, 8), U64(data, 24), U32(data, 0));
        if (context.Size == 0) return (exception, null);
        ValidateLocation(context);
        if (context.Size < 4) throw new InvalidDataException();
        // Read only architecture flags from a context of the corresponding documented layout.
        var flags = new byte[4];
        await ReadAtAsync(context.Offset, flags, token).ConfigureAwait(false);
        DumpArchitecture? architecture = (U32(flags, 0) & 0x00ff0000) switch
        {
            0x00010000 when context.Size >= 716 && context.Size < 1232 => DumpArchitecture.X86,
            0x00400000 when context.Size >= 912 && context.Size < 1232 => DumpArchitecture.Arm64,
            _ => null
        };
        if (context.Size >= 1232)
        {
            await ReadAtAsync((long)context.Offset + 48, flags, token).ConfigureAwait(false);
            if ((U32(flags, 0) & 0x00ff0000) == 0x00100000) architecture = DumpArchitecture.X64;
        }
        return (exception, architecture);
    }

    private async Task<IReadOnlyList<DumpModule>> ReadModulesAsync(Location location, CancellationToken token)
    {
        if (location.Size == 0) return [];
        var countBytes = await ReadPrefixAsync(location, 4, token).ConfigureAwait(false);
        var count = U32(countBytes, 0);
        if (count > MaxModules || 4L + count * ModuleSize > location.Size) throw new InvalidDataException();
        var modules = new List<DumpModule>((int)count);
        var record = new byte[ModuleSize];
        for (var i = 0; i < count; i++)
        {
            await ReadAtAsync((long)location.Offset + 4 + i * ModuleSize, record, token).ConfigureAwait(false);
            var baseAddress = U64(record, 0);
            var size = U32(record, 8);
            if (size > ulong.MaxValue - baseAddress) throw new InvalidDataException();
            var ms = U32(record, 32);
            var ls = U32(record, 36);
            var version = U32(record, 24) == 0xfeef04bd
                ? new Version((int)(ms >> 16), (int)(ms & 0xffff), (int)(ls >> 16), (int)(ls & 0xffff)) : null;
            var name = await ReadModuleNameAsync(U32(record, 20), token).ConfigureAwait(false);
            modules.Add(new DumpModule(name, baseAddress, size, version, U32(record, 16)));
        }
        return modules;
    }

    private async Task<string> ReadModuleNameAsync(uint offset, CancellationToken token)
    {
        if (offset == 0) return "";
        if (offset < 32) throw new InvalidDataException();
        var prefix = new byte[4];
        await ReadAtAsync(offset, prefix, token).ConfigureAwait(false);
        var size = U32(prefix, 0);
        if (size > MaxNameBytes || size % 2 != 0) throw new InvalidDataException();
        var data = new byte[size];
        await ReadAtAsync((long)offset + 4, data, token).ConfigureAwait(false);
        return new string(Utf16.GetString(data).Replace('\\', '/').Split('/')[^1]
            .Where(character => !char.IsControl(character) && char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.Format)
            .Take(260).ToArray());
    }

    private async Task<byte[]> ReadPrefixAsync(Location location, int size, CancellationToken token)
    {
        if (location.Size < size) throw new InvalidDataException();
        var data = new byte[size];
        await ReadAtAsync(location.Offset, data, token).ConfigureAwait(false);
        return data;
    }

    private void ValidateLocation(Location location)
    {
        if (location.Offset < 32 || (long)location.Offset + location.Size > length) throw new InvalidDataException();
    }

    private async Task ReadAtAsync(long offset, Memory<byte> target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (offset < 0 || offset > length || target.Length > length - offset) throw new InvalidDataException();
        input.Position = offset;
        await input.ReadExactlyAsync(target, token).ConfigureAwait(false);
    }

    private static DateTimeOffset? Date(uint seconds) => seconds == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(seconds);
    private static ushort U16(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset));
    private static uint U32(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset));
    private static ulong U64(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(offset));
    private readonly record struct Location(uint Offset, uint Size);
}
