using System.Globalization;
using Microsoft.Data.Sqlite;

namespace FaultWitness.Storage;

/// <summary>Both history and the recovery journal use this single, atomic upgrade path.</summary>
internal static class DatabaseSchema
{
    private const int CurrentVersion = 4;
    private static readonly (string Name, string Type)[] Columns =
    [
        ("analysis_type", "TEXT"), ("requested_from_utc", "TEXT"), ("requested_to_utc", "TEXT"),
        ("duration_ms", "INTEGER"), ("attention_count", "INTEGER"), ("knowing_count", "INTEGER"),
        ("background_count", "INTEGER"), ("coverage_summary", "TEXT"),
        ("saved_utc", "TEXT"), ("import_fingerprint", "TEXT")
    ];

    public static async Task EnsureAsync(SqliteConnection connection, DateTimeOffset now, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (await IsCurrentAsync(connection, null, token).ConfigureAwait(false)) return;
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(token).ConfigureAwait(false);
        // Another process may have completed the upgrade while this connection waited for the lock.
        if (await IsCurrentAsync(connection, tx, token).ConfigureAwait(false)) return;
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS scans (id TEXT PRIMARY KEY, started_utc TEXT NOT NULL, finished_utc TEXT NOT NULL, rules_version TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS incidents (id TEXT PRIMARY KEY, scan_id TEXT NOT NULL, occurred_utc TEXT NOT NULL, category TEXT NOT NULL, severity TEXT NOT NULL, signature TEXT NOT NULL, summary_json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS action_journal (id TEXT PRIMARY KEY, action_key TEXT NOT NULL, before_state TEXT NOT NULL, after_state TEXT NOT NULL, recorded_utc TEXT NOT NULL);
            """;
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        command.CommandText = "PRAGMA table_info(scans)";
        await using (var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false)) existing.Add(reader.GetString(1));
        }
        foreach (var (name, type) in Columns)
        {
            token.ThrowIfCancellationRequested();
            if (existing.Contains(name)) continue;
            command.CommandText = $"ALTER TABLE scans ADD COLUMN {name} {type} NULL";
            await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }
        await CaptureJournalStore.CreateTableAsync(connection, tx, token).ConfigureAwait(false);

        // A legacy import's end time came from the file. Start a bounded retention period at
        // migration rather than trusting that time. Keep historical local dates where plausible.
        command.CommandText = """
            UPDATE scans SET saved_utc =
              CASE WHEN analysis_type = 'imported' OR julianday(finished_utc) IS NULL
                     OR julianday(finished_utc) > julianday($now) THEN $now
                   ELSE strftime('%Y-%m-%dT%H:%M:%f0000+00:00', finished_utc) END
            WHERE saved_utc IS NULL;
            CREATE INDEX IF NOT EXISTS ix_scans_saved ON scans(saved_utc DESC);
            CREATE UNIQUE INDEX IF NOT EXISTS ix_scan_import ON scans(rules_version, import_fingerprint);
            CREATE INDEX IF NOT EXISTS ix_incidents_scan ON incidents(scan_id, occurred_utc DESC);
            """;
        command.Parameters.AddWithValue("$now", now.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        command.Parameters.Clear();
        command.CommandText = $"PRAGMA user_version = {CurrentVersion}";
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        await tx.CommitAsync(token).ConfigureAwait(false);
    }

    private static async Task<bool> IsCurrentAsync(SqliteConnection connection, SqliteTransaction? tx, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(await command.ExecuteScalarAsync(token).ConfigureAwait(false), CultureInfo.InvariantCulture);
        if (version is < 0 or > CurrentVersion) throw new InvalidDataException("Unsupported history database version.");
        return version == CurrentVersion;
    }
}
