using System.Globalization;
using FaultWitness.Core;
using FaultWitness.Platform.Windows;

namespace FaultWitness.Windows.Tests;

public sealed class WerArchiveBoundaryTests
{
    private static readonly DateTimeOffset From = new(2026, 11, 10, 10, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = From.AddDays(7);

    [Fact]
    public void ScanLimitReportsOnlyTheDatesOfActuallyExaminedReports()
    {
        InIsolatedDirectory(root =>
        {
            var one = MakeDirectory(root, "first");
            var two = MakeDirectory(root, "second");
            var firstTime = From.AddDays(2);
            WriteReport(one, "First.exe", firstTime);
            WriteReport(two, "Second.exe", From.AddDays(5));

            var result = WindowsDiagnosticsProvider.ReadWerArchive([one, two], From, To, CancellationToken.None, reportLimit: 1);

            Assert.Equal("First.exe", Assert.Single(result.Events).Process);
            var coverage = Assert.Single(result.Coverage);
            Assert.Equal(CoverageState.Partial, coverage.State);
            Assert.Equal(firstTime, coverage.ExaminedFromUtc);
            Assert.Equal(firstTime, coverage.ExaminedToUtc);
        });
    }

    [Fact]
    public void MalformedReportIsIsolatedAndFileTimeDoesNotEstablishCoverage()
    {
        InIsolatedDirectory(root =>
        {
            var invalid = MakeDirectory(root, "invalid");
            var fallback = MakeDirectory(root, "fallback");
            File.WriteAllText(Path.Combine(invalid, "Report.wer"), "invalid line with no equals sign");
            var report = WriteReport(fallback, "Fallback.exe", null);
            File.SetLastWriteTimeUtc(report, From.AddDays(1).UtcDateTime);

            var result = WindowsDiagnosticsProvider.ReadWerArchive([invalid, fallback], From, To, CancellationToken.None);

            var item = Assert.Single(result.Events);
            Assert.Equal("Fallback.exe", item.Process);
            Assert.Equal("FileWriteTime", item.Field("TimestampBasis"));
            var coverage = Assert.Single(result.Coverage);
            Assert.Equal(CoverageState.Partial, coverage.State);
            Assert.Null(coverage.ExaminedFromUtc);
            Assert.Null(coverage.ExaminedToUtc);
        });
    }

    [Fact]
    public void AggregateByteLimitDoesNotClaimUnexaminedDates()
    {
        InIsolatedDirectory(root =>
        {
            WriteReport(root, "TooLargeForBudget.exe", From.AddDays(1));

            var result = WindowsDiagnosticsProvider.ReadWerArchive([root], From, To, CancellationToken.None, bytesRemaining: 5);

            Assert.Empty(result.Events);
            var coverage = Assert.Single(result.Coverage);
            Assert.Equal(CoverageState.Partial, coverage.State);
            Assert.Null(coverage.ExaminedFromUtc);
            Assert.Null(coverage.ExaminedToUtc);
        });
    }

    [Fact]
    public void ReparseDirectoriesAndLeafLinksDoNotAddRecords()
    {
        InIsolatedDirectory(root =>
        {
            var archive = MakeDirectory(root, "archive");
            var external = MakeDirectory(root, "outside-archive");
            var source = WriteReport(external, "NeverRead.exe", From.AddDays(2));
            var leaf = MakeDirectory(archive, "leaf-link");
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(archive, "directory-link"), external);
                File.CreateSymbolicLink(Path.Combine(leaf, "Report.wer"), source);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw Xunit.Sdk.SkipException.ForSkip("The test account cannot create Windows symbolic links on this volume.");
            }
            var interior = MakeDirectory(archive, "local");
            var localTime = From.AddDays(3);
            WriteReport(interior, "Local.exe", localTime);

            var result = WindowsDiagnosticsProvider.ReadWerArchive([archive], From, To, CancellationToken.None);
            var local = Assert.Single(result.Events);
            Assert.Equal("Local.exe", local.Process);
            Assert.Equal(localTime, local.TimestampUtc);
            Assert.Equal(TimeSpan.Zero, local.TimestampUtc.Offset);
        });
    }

    [Fact]
    public void CancellationIsCheckedBeforeWalkingTheArchive()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => WindowsDiagnosticsProvider.ReadWerArchive([], From, To, cancelled.Token));
    }

    private static string WriteReport(string directory, string process, DateTimeOffset? time)
    {
        var path = Path.Combine(directory, "Report.wer");
        var text = "EventType=APPCRASH\nAppName=" + process + "\n";
        if (time is { } timestamp) text += "EventTime=" + timestamp.ToFileTime().ToString(CultureInfo.InvariantCulture) + "\n";
        File.WriteAllText(path, text);
        return path;
    }

    private static string MakeDirectory(string root, string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

    private static void InIsolatedDirectory(Action<string> test)
    {
        var folder = Directory.CreateTempSubdirectory("faultwitness-wer-test-");
        try { test(folder.FullName); }
        finally { folder.Delete(recursive: true); }
    }
}
