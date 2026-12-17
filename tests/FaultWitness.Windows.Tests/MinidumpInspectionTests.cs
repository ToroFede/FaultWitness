using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using FaultWitness.Core;
using FaultWitness.Platform.Windows;

namespace FaultWitness.Windows.Tests;

public sealed class MinidumpInspectionTests
{
    private const uint EventTime = 1768046400;
    private const uint ProcessStart = EventTime - 100;
    private const uint ExceptionCode = 0x80000003;
    private const ulong ImageBase = 0x140000000;
    private const ulong ExceptionAddress = ImageBase + 0x121e;

    [Fact]
    public async Task ReadsBreakpointAndVersionWithoutTreatingAnotherLoadedModuleAsFaulting()
    {
        var bytes = BuildFixture();
        var inspection = await InspectAsync(bytes);
        Assert.Equal(DumpReadStatus.Read, inspection.Status);
        Assert.Equal(DumpFormat.Application, inspection.Format);
        Assert.Equal(DumpAssociation.Confirmed, inspection.Association);
        var data = Assert.IsType<DumpMetadata>(inspection.Metadata);
        Assert.Equal(414u, data.ProcessId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(EventTime), data.Timestamp);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(ProcessStart), data.ProcessStart);
        Assert.Equal(DumpArchitecture.X64, data.ProcessArchitecture);
        Assert.Equal(DumpArchitecture.X64, data.SystemArchitecture);
        var exception = Assert.IsType<DumpExceptionRecord>(data.Exception);
        Assert.Equal(new DumpExceptionRecord(ExceptionCode, ExceptionAddress, 37), exception);
        var module = Assert.IsType<DumpModule>(data.FindExceptionModule());
        Assert.Equal("Example.exe", module.Name);
        Assert.Equal(new Version(1, 2, 3, 4), module.Version);
        Assert.Equal(0x121eUL, ExceptionAddress - module.BaseAddress);
        Assert.Contains(data.Modules, item => item.Name == "SyntheticOverlay.dll");

        // Independent comparison with the Windows reader on trusted synthetic data only.
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            Assert.True(NativeReadStream(pinned.AddrOfPinnedObject(), 6, out _, out var stream, out var size));
            Assert.Equal(168u, size);
            Assert.Equal(exception.Code, unchecked((uint)Marshal.ReadInt32(stream, 8)));
            Assert.Equal(exception.Address, unchecked((ulong)Marshal.ReadInt64(stream, 24)));
            Assert.True(NativeReadStream(pinned.AddrOfPinnedObject(), 4, out _, out var modules, out _));
            Assert.Equal(data.Modules.Count, Marshal.ReadInt32(modules));
        }
        finally { pinned.Free(); }
    }

    [Fact]
    public async Task AbsentStreamsStayUnknown()
    {
        var bytes = BuildFixture();
        Put32(bytes, 8, 0);
        var read = await InspectAsync(bytes[..32]);
        Assert.Equal(DumpReadStatus.Read, read.Status);
        Assert.Equal(DumpAssociation.Candidate, read.Association);
        var data = Assert.IsType<DumpMetadata>(read.Metadata);
        Assert.Null(data.Exception);
        Assert.Null(data.ProcessId);
        Assert.Null(data.ProcessArchitecture);
        Assert.False(data.HasModuleList);
        Assert.False(data.HasThreadList);
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("streams")]
    [InlineData("directory")]
    [InlineData("stream-rva")]
    [InlineData("stream-size")]
    [InlineData("overlapping-stream")]
    [InlineData("modules")]
    [InlineData("module-address")]
    [InlineData("string-length")]
    [InlineData("context")]
    public async Task InvalidLayoutProducesNoMetadata(string variant)
    {
        var bytes = BuildFixture();
        switch (variant)
        {
            case "truncated": bytes = bytes[..160]; break;
            case "streams": Put32(bytes, 8, uint.MaxValue); break;
            case "directory": Put32(bytes, 12, uint.MaxValue); break;
            case "stream-rva": Put32(bytes, 40, uint.MaxValue); break;
            case "stream-size": Put32(bytes, 36, uint.MaxValue); break;
            case "overlapping-stream": Put32(bytes, 36, 57); break;
            case "modules": Put32(bytes, 344, uint.MaxValue); break;
            case "module-address": Put64(bytes, 348, ulong.MaxValue); break;
            case "string-length": Put32(bytes, 580, 4097); break;
            case "context": Put32(bytes, 332, uint.MaxValue); break;
        }
        var read = await InspectAsync(bytes);
        Assert.Equal(DumpReadStatus.Corrupt, read.Status);
        Assert.Null(read.Metadata);
    }

    [Theory]
    [InlineData("PAGEDU64", DumpOrigin.Kernel, DumpFormat.Kernel)]
    [InlineData("PAGEDUMP", DumpOrigin.LiveKernel, DumpFormat.LiveKernel)]
    [InlineData("NOTADUMP", DumpOrigin.Application, DumpFormat.Unknown)]
    public async Task RecognizesFormatFromHeader(string magic, DumpOrigin origin, DumpFormat expected)
    {
        var read = await InspectAsync(Encoding.ASCII.GetBytes(magic), origin);
        Assert.Equal(expected, read.Format);
        Assert.Equal(DumpReadStatus.Unsupported, read.Status);
        Assert.Null(read.Metadata);
    }

    [Fact]
    public async Task OversizeFileUsesOnlyHeaderAndCancellationIsExplicit()
    {
        var incident = Scenario();
        var artifact = Assert.Single(incident.DumpArtifacts);
        var inspector = new WindowsDumpInspector((_, _) => new OversizedDump(BuildFixture()));
        var read = await inspector.InspectAsync(incident, artifact, TestContextToken);
        Assert.Equal(DumpReadStatus.TooLarge, read.Status);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        Assert.Equal(DumpReadStatus.Cancelled, (await inspector.InspectAsync(incident, artifact, cancel.Token)).Status);
    }

    [Fact]
    public async Task LargeDumpOnlyReadsBoundedMetadata()
    {
        var incident = Scenario();
        var artifact = Assert.Single(incident.DumpArtifacts);
        using var stream = new LargeDump(BuildFixture(), 104L * 1024 * 1024);
        var inspector = new WindowsDumpInspector((_, _) => stream);
        var read = await inspector.InspectAsync(incident, artifact, TestContextToken);
        Assert.Equal(DumpReadStatus.Read, read.Status);
        Assert.InRange(stream.BytesRequested, 1, 1024);
    }

    [Theory]
    [InlineData(true, DumpReadStatus.AccessDenied)]
    [InlineData(false, DumpReadStatus.Missing)]
    public async Task AccessErrorsAreReportedWithoutPaths(bool denied, DumpReadStatus expected)
    {
        var incident = Scenario();
        var artifact = Assert.Single(incident.DumpArtifacts);
        var inspector = new WindowsDumpInspector((_, _) => throw (denied
            ? new UnauthorizedAccessException("private") : new FileNotFoundException("private")));
        var read = await inspector.InspectAsync(incident, artifact, TestContextToken);
        Assert.Equal(expected, read.Status);
        Assert.Null(read.Metadata);
    }

    [Fact]
    public async Task SamePidWithDifferentStartTimeAndSharedCandidateDoNotBecomeEvidence()
    {
        var bytes = BuildFixture();
        Assert.Equal(DumpAssociation.SharedCandidate, (await InspectAsync(bytes, shared: true)).Association);
        Put32(bytes, 156, ProcessStart + 1);
        Assert.Equal(DumpAssociation.Unrelated, (await InspectAsync(bytes)).Association);
    }

    [Fact]
    public async Task ProcessSnapshotWithoutExceptionDoesNotConfirmACrash()
    {
        var bytes = BuildFixture();
        Put32(bytes, 56, 0);
        var inspection = await InspectAsync(bytes);
        Assert.Equal(DumpReadStatus.Read, inspection.Status);
        Assert.Equal(DumpAssociation.Candidate, inspection.Association);
        Assert.Null(Assert.IsType<DumpMetadata>(inspection.Metadata).Exception);
    }

    [Fact]
    public async Task CancellationWhileMetadataReadIsPendingDiscardsTheResult()
    {
        var incident = Scenario();
        var artifact = Assert.Single(incident.DumpArtifacts);
        using var stream = new PendingDump(BuildFixture());
        var inspector = new WindowsDumpInspector((_, _) => stream);
        using var cancellation = new CancellationTokenSource();
        var pending = inspector.InspectAsync(incident, artifact, cancellation.Token);
        await stream.Started.Task.WaitAsync(TimeSpan.FromSeconds(4), TestContextToken);
        await cancellation.CancelAsync();
        var result = await pending;
        Assert.Equal(DumpReadStatus.Cancelled, result.Status);
        Assert.Null(result.Metadata);
    }

    [Fact]
    public async Task DiscoveredDumpMustKeepItsIdentityAndMustNotBeHardLinked()
    {
        var temporary = Directory.CreateTempSubdirectory("faultwitness-dump-");
        try
        {
            var path = Path.Combine(temporary.FullName, "sample.dmp");
            var replacement = Path.Combine(temporary.FullName, "replacement.dmp");
            var alternate = Path.Combine(temporary.FullName, "alias.dmp");
            var bytes = BuildFixture();
            await File.WriteAllBytesAsync(path, bytes, TestContextToken);
            await File.WriteAllBytesAsync(replacement, bytes, TestContextToken);
            File.SetCreationTimeUtc(replacement, File.GetCreationTimeUtc(path));
            File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(path));
            var identity = WindowsDumpFile.Discover(path, DumpOrigin.Application, TestContextToken);
            Assert.NotNull(identity);
            var artifact = new DumpArtifact(identity.Value.Id, path, DumpOrigin.Application);
            await using (var stream = WindowsDumpFile.Open(artifact, TestContextToken))
            {
                Assert.NotNull(stream);
                var result = await new MinidumpReader(stream).ReadAsync(artifact.Origin, TestContextToken);
                Assert.Equal(DumpReadStatus.Read, result.Status);
                Assert.True(WindowsDumpFile.StillMatches(stream, artifact, TestContextToken));
            }

            File.Move(replacement, path, overwrite: true);
            await using var oldHandle = WindowsDumpFile.Open(artifact, TestContextToken);
            Assert.Null(oldHandle);
            var replacedIdentity = WindowsDumpFile.Discover(path, DumpOrigin.Application, TestContextToken);
            Assert.NotNull(replacedIdentity);
            Assert.NotEqual(identity.Value.Id, replacedIdentity.Value.Id);
            Assert.True(CreateHardLink(alternate, path, IntPtr.Zero));
            Assert.Null(WindowsDumpFile.Discover(path, DumpOrigin.Application, TestContextToken));
            await using var linkedHandle = WindowsDumpFile.Open(artifact with { Id = replacedIdentity.Value.Id }, TestContextToken);
            Assert.Null(linkedHandle);
        }
        finally { temporary.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReparsePointIsRejectedAtLeafAndInAncestor(bool directoryLink)
    {
        var temporary = Directory.CreateTempSubdirectory("faultwitness-dump-link-");
        try
        {
            var inner = Directory.CreateDirectory(Path.Combine(temporary.FullName, "target"));
            var path = Path.Combine(inner.FullName, "sample.dmp");
            await File.WriteAllBytesAsync(path, BuildFixture(), TestContextToken);
            var observed = WindowsDumpFile.Discover(path, DumpOrigin.Application, TestContextToken);
            Assert.NotNull(observed);
            var alias = Path.Combine(temporary.FullName, directoryLink ? "redirected" : "linked.dmp");
            try
            {
                if (directoryLink) Directory.CreateSymbolicLink(alias, inner.FullName);
                else File.CreateSymbolicLink(alias, path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw Xunit.Sdk.SkipException.ForSkip("The test account cannot create Windows symbolic links on this volume.");
            }
            var redirected = directoryLink ? Path.Combine(alias, "sample.dmp") : alias;
            Assert.Null(WindowsDumpFile.Discover(redirected, DumpOrigin.Application, TestContextToken));
            await using var redirectedHandle = WindowsDumpFile.Open(new(observed.Value.Id, redirected, DumpOrigin.Application), TestContextToken);
            Assert.Null(redirectedHandle);
        }
        finally { temporary.Delete(recursive: true); }
    }

    private static async Task<DumpInspection> InspectAsync(byte[] bytes, DumpOrigin origin = DumpOrigin.Application, bool shared = false)
    {
        var incident = Scenario(origin, shared);
        var reader = new WindowsDumpInspector((_, _) => new MemoryStream(bytes, false));
        return await reader.InspectAsync(incident, Assert.Single(incident.DumpArtifacts), TestContextToken);
    }

    private static Incident Scenario(DumpOrigin origin = DumpOrigin.Application, bool shared = false)
    {
        var time = DateTimeOffset.FromUnixTimeSeconds(EventTime);
        var record = new NormalizedEvent(Guid.NewGuid(), SourceType.EventLog, "Windows", time, "Application",
            "Application Error", 1000, null, IncidentSeverity.Medium, "Example.exe", 414, "Example.exe", null,
            new Dictionary<string, string>
            {
                ["ProcessCreationTime"] = "0x" + DateTimeOffset.FromUnixTimeSeconds(ProcessStart).ToFileTime().ToString("X", CultureInfo.InvariantCulture),
                ["ExceptionCode"] = "80000003", ["FaultOffset"] = "121e"
            }, "synthetic:event");
        return new Incident(Guid.NewGuid(), time, time, IncidentCategory.ApplicationCrash, IncidentSeverity.Medium,
            record, [], [], [record], [], "synthetic-signature")
        {
            DumpArtifacts = [new DumpArtifact(Guid.NewGuid(), "synthetic.dat", origin, shared)]
        };
    }

    private static byte[] BuildFixture()
    {
        var bytes = new byte[2064];
        "MDMP"u8.CopyTo(bytes);
        Put32(bytes, 4, 0xa793);
        Put32(bytes, 8, 4);
        Put32(bytes, 12, 32);
        Put32(bytes, 20, EventTime);
        DirectoryEntry(32, 7, 56, 88);
        DirectoryEntry(44, 15, 24, 144);
        DirectoryEntry(56, 6, 168, 168);
        DirectoryEntry(68, 4, 220, 344);
        bytes[88] = 9;
        Put32(bytes, 144, 24);
        Put32(bytes, 148, 3);
        Put32(bytes, 152, 414);
        Put32(bytes, 156, ProcessStart);
        Put32(bytes, 168, 37);
        Put32(bytes, 176, ExceptionCode);
        Put64(bytes, 192, ExceptionAddress);
        Put32(bytes, 328, 1232);
        Put32(bytes, 332, 800);
        Put32(bytes, 848, 0x00100003);
        Put32(bytes, 344, 2);
        Module(348, ImageBase, 580, @"C:\Users\synthetic-private\Example.exe");
        Module(456, ImageBase + 0x20000, 670, @"C:\Users\synthetic-private\SyntheticOverlay.dll");
        return bytes;

        void DirectoryEntry(int index, uint type, uint size, uint offset)
        {
            Put32(bytes, index, type);
            Put32(bytes, index + 4, size);
            Put32(bytes, index + 8, offset);
        }

        void Module(int index, ulong address, int nameOffset, string name)
        {
            Put64(bytes, index, address);
            Put32(bytes, index + 8, 0x10000);
            Put32(bytes, index + 20, (uint)nameOffset);
            Put32(bytes, index + 24, 0xfeef04bd);
            Put32(bytes, index + 32, 0x10002);
            Put32(bytes, index + 36, 0x30004);
            var text = Encoding.Unicode.GetBytes(name);
            Put32(bytes, nameOffset, (uint)text.Length);
            text.CopyTo(bytes, nameOffset + 4);
        }
    }

    private static void Put32(byte[] data, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
    private static void Put64(byte[] data, int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(offset), value);
    private static CancellationToken TestContextToken => CancellationToken.None;

    private sealed class OversizedDump(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override long Length => MinidumpReader.MaximumFileBytes + 1;
    }

    private sealed class PendingDump(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }
    }

    private sealed class LargeDump(byte[] bytes, long length) : MemoryStream(bytes, writable: false)
    {
        public override long Length => length;
        public int BytesRequested { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            BytesRequested += buffer.Length;
            return base.ReadAsync(buffer, cancellationToken);
        }
    }

#pragma warning disable SYSLIB1054 // Native comparison only. The production reader is managed.
    [DllImport("dbghelp.dll", EntryPoint = "MiniDumpReadDumpStream")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeReadStream(IntPtr dump, uint streamType, out IntPtr directory, out IntPtr stream, out uint size);

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newPath, string existingPath, IntPtr security);
#pragma warning restore SYSLIB1054
}
