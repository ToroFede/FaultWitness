using System.Buffers.Binary;
using System.Runtime.InteropServices;
using FaultWitness.Core;
using FaultWitness.Platform.Windows;

namespace FaultWitness.Windows.Tests;

public sealed class WindowsImportPathBoundaryTests
{
    [Fact]
    public async Task Evtx_SyntheticEmptyArchiveIsReadableWithoutAccessingAnyLiveLog()
    {
        var temporary = Directory.CreateTempSubdirectory("faultwitness-import-empty-");
        try
        {
            var path = Path.Combine(temporary.FullName, "échantillon.evtx");
            await File.WriteAllBytesAsync(path, EmptyEvtx());

            var result = await WindowsImportService.ImportAsync([path], CancellationToken.None);

            Assert.Empty(result.Errors);
            Assert.Empty(result.Batch.Events);
            Assert.Equal(CoverageState.Partial, Assert.Single(result.Batch.Coverage).State);
        }
        finally { temporary.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(".wer")]
    [InlineData(".evtx")]
    public async Task HardLinkedInputIsRejectedAtEitherName(string extension)
    {
        var temporary = Directory.CreateTempSubdirectory("faultwitness-import-hardlink-");
        try
        {
            var path = Path.Combine(temporary.FullName, "selected" + extension);
            await WriteFixture(path, extension);
            var alias = Path.Combine(temporary.FullName, "alias" + extension);
            Assert.True(CreateHardLink(alias, path, IntPtr.Zero));

            AssertRejected(await WindowsImportService.ImportAsync([path], CancellationToken.None));
            AssertRejected(await WindowsImportService.ImportAsync([alias], CancellationToken.None));
        }
        finally { temporary.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(".wer", false)]
    [InlineData(".wer", true)]
    [InlineData(".evtx", false)]
    [InlineData(".evtx", true)]
    public async Task ReparsePointIsRejectedAtLeafAndInAncestor(string extension, bool directoryLink)
    {
        var temporary = Directory.CreateTempSubdirectory("faultwitness-import-reparse-");
        try
        {
            var target = Directory.CreateDirectory(Path.Combine(temporary.FullName, "target"));
            var path = Path.Combine(target.FullName, "input" + extension);
            await WriteFixture(path, extension);
            var alias = Path.Combine(temporary.FullName, directoryLink ? "redirected" : "linked" + extension);
            try
            {
                if (directoryLink) Directory.CreateSymbolicLink(alias, target.FullName);
                else File.CreateSymbolicLink(alias, path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw Xunit.Sdk.SkipException.ForSkip("The test account cannot create Windows symbolic links on this volume.");
            }

            var redirected = directoryLink ? Path.Combine(alias, "input" + extension) : alias;
            AssertRejected(await WindowsImportService.ImportAsync([redirected], CancellationToken.None));
        }
        finally { temporary.Delete(recursive: true); }
    }

    [Fact]
    public async Task EvtxPathGuardBlocksParentRenameAndAReplacementWithTheSameTimestampAndSize()
    {
        var temporary = Directory.CreateTempSubdirectory("faultwitness-import-switch-");
        try
        {
            var directory = Directory.CreateDirectory(Path.Combine(temporary.FullName, "selected"));
            var selected = Path.Combine(directory.FullName, "input.evtx");
            var replacement = Path.Combine(temporary.FullName, "replacement.evtx");
            await File.WriteAllBytesAsync(selected, EmptyEvtx());
            await File.WriteAllBytesAsync(replacement, EmptyEvtx());
            File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(selected));
            File.SetCreationTimeUtc(replacement, File.GetCreationTimeUtc(selected));

            WindowsDumpFile.FileObservation observed;
            using (var guard = new WindowsDumpFile.ImportDirectoryGuard(selected, CancellationToken.None))
            {
                var moveError = Record.Exception(() => Directory.Move(directory.FullName, Path.Combine(temporary.FullName, "moved")));
                Assert.True(moveError is IOException or UnauthorizedAccessException);

                await using var handle = WindowsDumpFile.OpenReport(selected, CancellationToken.None, out observed, allowRemovable: true);
                Assert.NotNull(handle);
                var replaceError = Record.Exception(() => File.Move(replacement, selected, overwrite: true));
                Assert.True(replaceError is IOException or UnauthorizedAccessException);
                Assert.True(WindowsDumpFile.ReportStillMatches(handle, selected, observed, CancellationToken.None, allowRemovable: true));
            }

            File.Move(replacement, selected, overwrite: true);
            await using var changed = WindowsDumpFile.OpenReport(selected, CancellationToken.None, out var updated, allowRemovable: true);
            Assert.NotNull(changed);
            Assert.NotEqual(observed.Id, updated.Id);
            Assert.False(WindowsDumpFile.ReportStillMatches(changed, selected, observed, CancellationToken.None, allowRemovable: true));
        }
        finally { temporary.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(".wer")]
    [InlineData(".evtx")]
    public async Task OpenFileLengthLimitIsEnforced(string extension)
    {
        var temporary = Directory.CreateTempSubdirectory("faultwitness-import-limit-");
        try
        {
            var selected = Path.Combine(temporary.FullName, "input" + extension);
            await WriteFixture(selected, extension);
            AssertRejected(await WindowsImportService.ImportAsync([selected], CancellationToken.None, new ImportLimits(FileBytes: 16)));
        }
        finally { temporary.Delete(recursive: true); }
    }

    private static Task WriteFixture(string path, string extension) => extension == ".wer"
        ? File.WriteAllTextAsync(path, "EventType=APPCRASH\nAppName=Synthetic.exe\nEventTime=133000000000000000")
        : File.WriteAllBytesAsync(path, EmptyEvtx());

    // EVTX file header with one empty chunk, generated entirely in the test.
    private static byte[] EmptyEvtx()
    {
        var bytes = new byte[4096 + 65536];
        "ElfFile\0"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32), 128);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(36), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(38), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(40), 4096);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(42), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(124), Checksum(bytes.AsSpan(0, 120)));

        var chunk = bytes.AsSpan(4096);
        "ElfChnk\0"u8.CopyTo(chunk);
        BinaryPrimitives.WriteUInt64LittleEndian(chunk[8..], 1);
        BinaryPrimitives.WriteUInt64LittleEndian(chunk[24..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk[40..], 128);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk[48..], 512);
        Span<byte> checksumData = stackalloc byte[504];
        chunk[..120].CopyTo(checksumData);
        chunk[128..512].CopyTo(checksumData[120..]);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk[124..], Checksum(checksumData));
        return bytes;
    }

    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        var checksum = uint.MaxValue;
        foreach (var value in bytes)
        {
            checksum ^= value;
            for (var bit = 0; bit < 8; bit++)
                checksum = (checksum >> 1) ^ ((checksum & 1) != 0 ? 0xedb88320u : 0u);
        }
        return ~checksum;
    }

    private static void AssertRejected(ImportResult result)
    {
        Assert.Empty(result.Batch.Events);
        Assert.NotEmpty(result.Errors);
        Assert.Equal(CoverageState.Unavailable, Assert.Single(result.Batch.Coverage).State);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newPath, string existingPath, IntPtr security);
}
