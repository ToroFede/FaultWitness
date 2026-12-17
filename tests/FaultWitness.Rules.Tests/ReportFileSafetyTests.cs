using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using FaultWitness.Platform;
using FaultWitness.Platform.Disk;

namespace FaultWitness.Rules.Tests;

public sealed class ReportFileSafetyTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"input-{Guid.NewGuid():N}"));
    private string Child(string name) => Path.Combine(folder.FullName, name);

    [Fact]
    public void SameSizeAndDateReplacementCannotSubstituteTheInspectedObject()
    {
        var path = Child("input.json");
        File.WriteAllText(path, "[]");
        var expected = DiskMetadata.Read(path);
        var original = Child("first.json");
        File.Move(path, original);
        File.Copy(original, path);
        Assert.Equal(File.GetLastWriteTimeUtc(original), File.GetLastWriteTimeUtc(path));
        Assert.Throws<IOException>(() => { using var handle = DiskMetadata.OpenVerifiedRead(path, expected); });
    }

    [Fact]
    public async Task HardLinkRejectsBothAliases()
    {
        var path = Child("input.json");
        File.WriteAllText(path, "[]");
        var other = Child("copy.json");
        if (OperatingSystem.IsWindows()) Assert.True(CreateHardLinkW(other, path, 0));
        else Assert.Equal(0, Link(path, other));
        Assert.False(ReportReader.IsLocalFile(new FileInfo(path), 100));
        Assert.NotEmpty((await ReportReader.ImportAsync(other, CancellationToken.None)).Errors);
    }

    [Theory]
    [InlineData(".ips")]
    [InlineData(".jsonl")]
    public async Task PortableFilesEnforceTheRemainingBudgetAndRejectAliases(string extension)
    {
        var path = Child("report" + extension);
        await File.WriteAllTextAsync(path, "test");
        Assert.Equal("test"u8.ToArray(), await PortableCrashReader.ReadFileAsync(new(path), 4, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PortableCrashReader.ReadFileAsync(new(path), 3, CancellationToken.None));
        var alias = Child("linked" + extension);
        if (OperatingSystem.IsWindows()) Assert.True(CreateHardLinkW(alias, path, 0));
        else Assert.Equal(0, Link(path, alias));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PortableCrashReader.ReadFileAsync(new(path), 4, CancellationToken.None));
        Assert.NotEmpty((await PortableCrashReader.ImportAsync(alias, CancellationToken.None)).Errors);
    }

    [Fact]
    public async Task LocalReportEnumerationDoesNotImportHardLinkedCrashData()
    {
        var path = Child("report.ips");
        await File.WriteAllTextAsync(path, """
            {"bug_type":"309"}
            {"captureTime":"2026-11-16 20:00:00 +0000","procName":"Draw","pid":207,"exception":{"type":"EXC_BAD_ACCESS"}}
            """);
        var start = new DateTimeOffset(2026, 11, 16, 20, 0, 0, TimeSpan.Zero);
        var batch = await PortableDiagnosticsProvider.ReadReportsAsync([folder.FullName], start, start, CancellationToken.None);
        Assert.Single(batch.Events);
        var alias = Child("copy.ips");
        if (OperatingSystem.IsWindows()) Assert.True(CreateHardLinkW(alias, path, 0));
        else Assert.Equal(0, Link(path, alias));
        var linked = await PortableDiagnosticsProvider.ReadReportsAsync([folder.FullName], start, start, CancellationToken.None);
        Assert.Empty(linked.Events);
        Assert.NotEmpty((await PortableCrashReader.ImportAsync(path, CancellationToken.None)).Errors);
    }

    [Fact]
    public async Task UnixFifoAndSymbolicLinksAreRejectedBeforeOpening()
    {
        if (OperatingSystem.IsWindows()) return;
        var path = Child("fifo.json");
        Assert.Equal(0, MakeFifo(path, 384));
        Assert.False(ReportReader.IsLocalFile(new FileInfo(path), 100));
        Assert.NotEmpty((await ReportReader.ImportAsync(path, CancellationToken.None)).Errors);
        Assert.Equal(0, MakeFifo(Child("fifo.ips"), 384));
        Assert.NotEmpty((await PortableCrashReader.ImportAsync(Child("fifo.ips"), CancellationToken.None)).Errors);
        var target = Child("report.json");
        File.WriteAllText(target, "[]");
        File.CreateSymbolicLink(Child("alias.json"), target);
        Assert.NotEmpty((await ReportReader.ImportAsync(Child("alias.json"), CancellationToken.None)).Errors);
        Directory.CreateSymbolicLink(Child("loop"), folder.FullName);
        Assert.NotEmpty((await ReportReader.ImportAsync(Child("loop/report.json"), CancellationToken.None)).Errors);
        var redirected = await PortableDiagnosticsProvider.ReadReportsAsync([Child("loop")],
            DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue, CancellationToken.None);
        Assert.Empty(redirected.Events);
    }

    [Fact]
    public async Task StandardSummaryAndReportsRemainReadableAndObserveLimits()
    {
        var path = Child("sample.zip");
        File.WriteAllBytes(path, Bundle());
        Assert.Empty((await ReportReader.ImportAsync(path, CancellationToken.None)).Errors);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReportReader.ReadAsync(path, new(Entries: 1), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReportReader.ReadAsync(path, new(ExpandedBytes: 2), CancellationToken.None));
        var json = Child("report.json");
        File.WriteAllText(json, "[]");
        Assert.Empty((await ReportReader.ImportAsync(json, CancellationToken.None)).Errors);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReportReader.ReadAsync(json, new(FileBytes: 1), CancellationToken.None));
    }

    [Fact]
    public async Task LargeStoredEntryReadsTheSameCheckedIndexAndUnchangedPrefix()
    {
        var path = Child("large.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var summary = zip.CreateEntry("support-summary.md", CompressionLevel.NoCompression).Open())
                summary.Write(new byte[512 * 1024]);
            using var events = zip.CreateEntry("events.json").Open();
            events.Write("[]"u8);
        }
        Assert.Empty((await ReportReader.ImportAsync(path, CancellationToken.None)).Errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void CentralDirectoryRejectsCountAndSpanMismatchesBeforeMaterialization(int scenario)
    {
        var data = Bundle();
        var footer = data.AsSpan(data.Length - 22);
        if (scenario == 2) BinaryPrimitives.WriteUInt32LittleEndian(footer[12..], uint.MaxValue);
        else
        {
            var count = scenario == 0 ? (ushort)1 : ushort.MaxValue;
            BinaryPrimitives.WriteUInt16LittleEndian(footer[8..], count);
            BinaryPrimitives.WriteUInt16LittleEndian(footer[10..], count);
        }
        Assert.Throws<InvalidDataException>(() => ReportReader.CheckBundleIndex(data, 8));
    }

    private static byte[] Bundle()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var stream = zip.CreateEntry("events.json").Open()) stream.Write("[]"u8);
            using (var stream = zip.CreateEntry("support-summary.md").Open()) stream.Write("summary"u8);
        }
        return buffer.ToArray();
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateHardLinkW(string name, string target, nint security);

    [DllImport("libc", EntryPoint = "link", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int Link(string source, string destination);

    [DllImport("libc", EntryPoint = "mkfifo", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int MakeFifo(string path, uint permissions);

    public void Dispose() => folder.Delete(true);
}
