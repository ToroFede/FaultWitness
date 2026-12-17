using FaultWitness.Core;
using FaultWitness.Storage;
using Microsoft.Data.Sqlite;

namespace FaultWitness.UI.Tests;

internal sealed class HistoryClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

[Trait("Suite", "Persistence")]
public sealed class HistoryMigrationTests : IDisposable
{
    private static readonly DateTimeOffset Today = new(2026, 12, 17, 15, 0, 0, TimeSpan.Zero);
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("fw-history-v4-");
    private readonly HistoryClock clock = new(Today);
    private string Database => Path.Combine(folder.FullName, "test.db");
    private FaultWitnessStore Store => new(Database, clock);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string Legacy = """
        CREATE TABLE scans(id TEXT PRIMARY KEY,started_utc TEXT NOT NULL,finished_utc TEXT NOT NULL,rules_version TEXT NOT NULL,analysis_type TEXT);
        CREATE TABLE incidents(id TEXT PRIMARY KEY,scan_id TEXT NOT NULL,occurred_utc TEXT NOT NULL,category TEXT NOT NULL,severity TEXT NOT NULL,signature TEXT NOT NULL,summary_json TEXT NOT NULL);
        INSERT INTO scans VALUES ('future','2100-01-01T00:00:00Z','2100-01-02T00:00:00Z','rules','imported');
        INSERT INTO scans VALUES ('past','2010-01-01T00:00:00Z','2010-01-02T00:00:00Z','rules','imported');
        INSERT INTO scans VALUES ('local','2020-04-01T00:00:00Z','2020-04-02T00:00:00Z','rules','recent');
        INSERT INTO incidents VALUES ('old','past','2010-01-01T12:00:00Z','Graphics','Medium','old','{}');
        PRAGMA user_version=3;
        """;

    [Fact]
    public async Task LegacyImportsHaveOneBoundedMigrationPeriodAndKeepTheirReportedTimes()
    {
        await SqlAsync(Legacy);
        await Store.InitializeAsync(Token);
        var saved = await Store.LoadScansAsync(10, Token);
        Assert.Equal(3, saved.Count);
        Assert.Equal(2100, saved.Single(row => row.Id == "future").FinishedUtc.Year);
        Assert.Single(saved.Single(row => row.Id == "past").Incidents);
        Assert.All(saved.Where(row => row.Id != "local"), row => Assert.Equal(Today, row.SavedUtc));
        clock.Now = Today.AddDays(40);
        await Store.InitializeAsync(Token);
        await Store.PruneAsync(Today, Token);
        Assert.Equal(2, (await Store.LoadScansAsync(10, Token)).Count);
        await Store.PruneAsync(Today.AddTicks(1), Token);
        Assert.Empty(await Store.LoadScansAsync(10, Token));
        Assert.Equal(0L, await SqlAsync("SELECT count(*) FROM incidents"));
    }

    [Fact]
    public async Task InterruptedMigrationRollsBackColumnsTablesAndVersionThenRetries()
    {
        await SqlAsync(Legacy + """

            CREATE TRIGGER interrupt BEFORE UPDATE ON scans BEGIN SELECT RAISE(ABORT,'synthetic interruption'); END;
            """);
        await Assert.ThrowsAsync<SqliteException>(() => Store.InitializeAsync(Token));
        Assert.Equal(3L, await SqlAsync("PRAGMA user_version"));
        Assert.Equal(0L, await SqlAsync("SELECT count(*) FROM pragma_table_info('scans') WHERE name='saved_utc'"));
        Assert.Equal(0L, await SqlAsync("SELECT count(*) FROM sqlite_master WHERE name='crash_capture_actions'"));
        Assert.Equal(3L, await SqlAsync("SELECT count(*) FROM scans"));
        await SqlAsync("DROP TRIGGER interrupt");
        await Store.InitializeAsync(Token);
        Assert.Equal(4L, await SqlAsync("PRAGMA user_version"));
        Assert.Equal(3, (await Store.LoadScansAsync(10, Token)).Count);
    }

    [Fact]
    public async Task CancellationPreservesPreviousSchemaAndData()
    {
        await SqlAsync(Legacy);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.InitializeAsync(new CancellationToken(true)));
        Assert.Equal(3L, await SqlAsync("PRAGMA user_version"));
        Assert.Equal(3L, await SqlAsync("SELECT count(*) FROM scans"));
    }

    [Fact]
    public async Task FutureSchemaIsNotModifiedByHistoryOrCaptureJournal()
    {
        await SqlAsync(Legacy + "PRAGMA user_version=99;");
        await Assert.ThrowsAsync<InvalidDataException>(() => Store.InitializeAsync(Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => Store.ClearAsync(Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => Store.PruneAsync(Today, Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => Store.SaveScanAsync(SyntheticResults.Create(1), "rules", Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => new CaptureJournalStore(Database).LoadAsync(Token));
        Assert.Equal(99L, await SqlAsync("PRAGMA user_version"));
        Assert.Equal(3L, await SqlAsync("SELECT count(*) FROM scans"));
        Assert.Equal(2L, await SqlAsync("SELECT count(*) FROM sqlite_master WHERE type='table'"));
    }

    [Fact]
    public async Task FailedClearAndSaveDoNotLeavePartialRows()
    {
        await Store.InitializeAsync(Token);
        var scan = SyntheticResults.Create(2);
        await SqlAsync("CREATE TRIGGER interrupted BEFORE INSERT ON incidents WHEN (SELECT count(*) FROM incidents)=1 BEGIN SELECT RAISE(ABORT,'stop'); END");
        await Assert.ThrowsAsync<SqliteException>(() => Store.SaveScanAsync(scan, "rules", Token));
        Assert.Equal(0L, await SqlAsync("SELECT count(*) FROM scans"));
        Assert.Equal(0L, await SqlAsync("SELECT count(*) FROM incidents"));
        await SqlAsync("DROP TRIGGER interrupted");
        await Store.SaveScanAsync(scan, "rules", Token);
        await SqlAsync("CREATE TRIGGER interrupted BEFORE DELETE ON scans BEGIN SELECT RAISE(ABORT,'stop'); END");
        await Assert.ThrowsAsync<SqliteException>(() => Store.ClearAsync(Token));
        await Assert.ThrowsAsync<SqliteException>(() => Store.PruneAsync(Today.AddDays(1), Token));
        Assert.Equal(2, Assert.Single(await Store.LoadScansAsync(10, Token)).Incidents.Count);
    }

    [Fact]
    public async Task ImportedEventDatesCannotShortenOrExtendRetention()
    {
        var metadata = new ScanHistoryMetadata("imported", null, null, null, null, null, null, null);
        foreach (var date in new[] { Today.AddYears(-20), Today.AddYears(20) })
        {
            var scan = SyntheticResults.Create(1);
            var source = scan.Incidents[0].AnchorEvent with { TimestampUtc = date };
            var incident = scan.Incidents[0] with { StartTimeUtc = date, EndTimeUtc = date, AnchorEvent = source, SourceEvents = [source] };
            await Store.SaveScanAsync(scan with { StartedUtc = date, FinishedUtc = date, Incidents = [incident] }, "rules", metadata, Token);
        }
        await Store.PruneAsync(Today.AddDays(-30), Token);
        var saved = await Store.LoadScansAsync(10, Token);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, row => Assert.Equal(Today, row.SavedUtc));
        await Store.PruneAsync(Today.AddTicks(1).ToOffset(TimeSpan.FromHours(-8)), Token);
        Assert.Empty(await Store.LoadScansAsync(10, Token));
        Assert.Equal(0L, await SqlAsync("SELECT count(*) FROM incidents"));
    }

    [Fact]
    public async Task ReopeningSameInputRenewsOneRowWithoutLeakingIntoLocalRecurrence()
    {
        var scan = SyntheticResults.Create(2);
        var imported = scan with { Coverage = [new(SourceType.Imported, CoverageState.Partial, null, null, "sample")] };
        var metadata = new ScanHistoryMetadata("recent", scan.StartedUtc, scan.FinishedUtc, 123, 1, 0, 1, "summary");
        await Store.SaveScanAsync(imported, "rules", metadata, Token);
        clock.Now = Today.AddDays(5);
        var reopened = SyntheticResults.Create(2) with { Coverage = imported.Coverage };
        await Store.SaveScanAsync(reopened, "rules", metadata with { AnalysisType = "imported" }, Token);
        var saved = Assert.Single(await Store.LoadScansAsync(10, Token));
        Assert.Equal(clock.Now, saved.SavedUtc);
        Assert.Equal("imported", saved.Metadata?.AnalysisType);
        Assert.Equal(123, saved.Metadata?.DurationMilliseconds);
        Assert.Equal(scan.FinishedUtc, saved.Metadata?.RequestedToUtc);
        Assert.Equal(2, saved.Incidents.Count);
        Assert.Empty(await Store.LoadRetainedOccurrencesAsync(Today.AddYears(-1), "rules", Token));
        await Store.SaveScanAsync(imported, "other-rules", metadata, Token);
        await Store.SaveScanAsync(scan, "rules", metadata, Token);
        Assert.Equal(3, (await Store.LoadScansAsync(10, Token)).Count);
        Assert.Equal(2, (await Store.LoadRetainedOccurrencesAsync(Today, "rules", Token)).Count);
    }

    [Fact]
    public async Task InputFingerprintIgnoresOrderAndGeneratedIdsButDistinguishesUnclassifiedEvents()
    {
        var scan = SyntheticResults.Create(2);
        var rows = scan.Incidents.Select(item => item.AnchorEvent).ToArray();
        var digest = FaultWitnessStore.ImportFingerprint(rows);
        Assert.Equal(digest, FaultWitnessStore.ImportFingerprint(rows.Reverse().Select(row => row with { Id = Guid.NewGuid() })));
        Assert.NotEqual(digest, FaultWitnessStore.ImportFingerprint([rows[0], rows[0]]));
        var metadata = new ScanHistoryMetadata("imported", Today, Today, 0, 0, 0, 0, null) { ImportFingerprint = digest };
        await Store.SaveScanAsync(ScanResult.Empty(Today), "rules", metadata, Token);
        await Store.SaveScanAsync(ScanResult.Empty(Today), "rules", metadata, Token);
        Assert.Equal(metadata, Assert.Single(await Store.LoadScansAsync(10, Token)).Metadata);
        await Store.SaveScanAsync(ScanResult.Empty(Today), "rules",
            metadata with { ImportFingerprint = FaultWitnessStore.ImportFingerprint([rows[0]]) }, Token);
        Assert.Equal(2, (await Store.LoadScansAsync(10, Token)).Count);
    }

    private async Task<object?> SqlAsync(string sql)
    {
        await using var db = OpenConnection();
        await db.OpenAsync(Token);
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }

    private SqliteConnection OpenConnection() =>
        new(new SqliteConnectionStringBuilder { DataSource = Database, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());

    public void Dispose()
    {
        using var db = OpenConnection();
        SqliteConnection.ClearPool(db);
        folder.Delete(true);
    }
}
