using System.Text.Json;
using System.Security.Cryptography;
using FaultWitness.Core;
using Microsoft.Data.Sqlite;
using System.Globalization;

namespace FaultWitness.Storage;

public sealed record StoredAssessment(string Version, string ConclusionKey);
public sealed record ScanHistoryMetadata(string AnalysisType, DateTimeOffset? RequestedFromUtc, DateTimeOffset? RequestedToUtc,
    long? DurationMilliseconds, int? NeedsAttention, int? WorthKnowing, int? Background, string? CoverageSummary)
{
    public IReadOnlyDictionary<Guid, StoredAssessment>? Assessments { get; init; }
    public string? ImportFingerprint { get; init; }
}
public sealed record StoredScan(string Id, DateTimeOffset StartedUtc, DateTimeOffset FinishedUtc, string RulesVersion,
    ScanHistoryMetadata? Metadata, IReadOnlyList<StoredIncident> Incidents)
{
    public DateTimeOffset SavedUtc { get; init; } = FinishedUtc;
}
public sealed record StoredIncident(string Id, DateTimeOffset OccurredUtc, string Category, string Severity, string Signature, string SummaryJson);

/// <summary>Stores compact scan results only; raw event log data is intentionally not retained.</summary>
public sealed class FaultWitnessStore(string databasePath, TimeProvider clock)
{
    public FaultWitnessStore(string databasePath) : this(databasePath, TimeProvider.System) { }

    /// <summary>Order-independent content identity. Local paths, generated IDs and raw payloads are excluded.</summary>
    public static string ImportFingerprint(IEnumerable<NormalizedEvent> events)
    {
        var records = events.Select(item => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            item.SourceType, item.Platform, item.TimestampUtc.UtcTicks, item.Channel, item.Provider,
            item.EventId, item.EventVersion, item.Severity, item.Process, item.ProcessId, item.Module,
            item.Device, Fields = item.Fields.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        })))).Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(records)));
    }

    private readonly string connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await DatabaseSchema.EnsureAsync(connection, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    public Task SaveScanAsync(ScanResult result, string ruleVersion, CancellationToken cancellationToken) => SaveScanAsync(result, ruleVersion, null, cancellationToken);

    public async Task SaveScanAsync(ScanResult result, string ruleVersion, ScanHistoryMetadata? metadata, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (result.Coverage.Any(source => source.SourceType == SourceType.Imported))
            metadata = metadata is null ? new("imported", result.StartedUtc, result.FinishedUtc, null, null, null, null, null)
                : metadata with { AnalysisType = "imported" };
        string? fingerprint = null;
        if (metadata?.AnalysisType == "imported")
        {
            fingerprint = metadata.ImportFingerprint;
            if (fingerprint is not null && (fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigit)))
                throw new ArgumentException("Expected SHA-256 import identity.", nameof(metadata));
            if (fingerprint is null && result.Incidents.Count > 0)
                fingerprint = ImportFingerprint(result.Incidents.SelectMany(item => item.SourceEvents.Append(item.AnchorEvent)).DistinctBy(item => item.Id));
        }
        var scanId = Guid.NewGuid().ToString("N");
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await DatabaseSchema.EnsureAsync(connection, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var saved = clock.GetUtcNow().ToString("O");
        var inserted = await ExecuteAsync(connection, transaction, """
            INSERT INTO scans (id,started_utc,finished_utc,rules_version,analysis_type,requested_from_utc,requested_to_utc,duration_ms,attention_count,knowing_count,background_count,coverage_summary,saved_utc,import_fingerprint)
            VALUES ($id,$started,$finished,$rules,$type,$from,$to,$duration,$attention,$knowing,$background,$coverage,$saved,$fingerprint)
            ON CONFLICT(rules_version,import_fingerprint) DO NOTHING
            """, [("$saved", saved), ("$fingerprint", fingerprint), ("$id", scanId), ("$started", result.StartedUtc.ToString("O")), ("$finished", result.FinishedUtc.ToString("O")), ("$rules", ruleVersion),
                ("$type", metadata?.AnalysisType), ("$from", metadata?.RequestedFromUtc?.ToString("O")), ("$to", metadata?.RequestedToUtc?.ToString("O")),
                ("$duration", metadata?.DurationMilliseconds?.ToString(CultureInfo.InvariantCulture)), ("$attention", metadata?.NeedsAttention?.ToString(CultureInfo.InvariantCulture)), ("$knowing", metadata?.WorthKnowing?.ToString(CultureInfo.InvariantCulture)),
                ("$background", metadata?.Background?.ToString(CultureInfo.InvariantCulture)), ("$coverage", metadata?.CoverageSummary)], cancellationToken).ConfigureAwait(false);
        if (inserted == 0)
        {
            // An explicit reopen renews the retention period without creating a second occurrence.
            await ExecuteAsync(connection, transaction,
                "UPDATE scans SET saved_utc=$saved WHERE rules_version=$rules AND import_fingerprint=$fingerprint",
                [("$saved", saved), ("$rules", ruleVersion), ("$fingerprint", fingerprint)], cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        foreach (var incident in result.Incidents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var compact = new
            {
                incident.Id, incident.StartTimeUtc, incident.EndTimeUtc, incident.Category, incident.Severity, incident.Signature,
                Assessment = metadata?.Assessments?.GetValueOrDefault(incident.Id),
                Findings = incident.Findings.Select(finding => new { finding.RuleId, finding.Strength }),
                ChangeContext = incident.ChangeContext is { } context
                    ? context with { TotalChangeCount = Math.Max(context.TotalChangeCount, incident.RelatedChanges.Count) } : null,
                RelatedChanges = incident.RelatedChanges.OrderBy(related => related.Relevance)
                    .ThenBy(related => related.OffsetFromFirstObservation.Duration()).Take(12)
                    .Select(related => related with { Change = SystemChangePrivacy.Sanitize(related.Change) }).ToArray()
            };
            // Legacy databases use a global primary key. A repeat analysis under another rules
            // version can reuse an incident ID. Preserve the source ID in the compact summary.
            await ExecuteAsync(connection, transaction, """
                INSERT INTO incidents (id,scan_id,occurred_utc,category,severity,signature,summary_json)
                VALUES (CASE WHEN EXISTS (SELECT 1 FROM incidents WHERE id=$id AND scan_id<>$scan)
                        THEN lower(hex(randomblob(16))) ELSE $id END, $scan,$time,$category,$severity,$signature,$json)
                """, [("$id", incident.Id.ToString("N")), ("$scan", scanId), ("$time", incident.StartTimeUtc.ToString("O")),
                ("$category", incident.Category.ToString()), ("$severity", incident.Severity.ToString()),
                ("$signature", incident.Signature), ("$json", JsonSerializer.Serialize(compact))], cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StoredScan>> LoadScansAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await DatabaseSchema.EnsureAsync(connection, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        var scans = new List<StoredScan>();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id,started_utc,finished_utc,rules_version,analysis_type,requested_from_utc,requested_to_utc,duration_ms,attention_count,knowing_count,background_count,coverage_summary,COALESCE(saved_utc,finished_utc),import_fingerprint
            FROM scans ORDER BY saved_utc DESC, rowid DESC LIMIT $limit
            """;
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = reader.GetString(0);
            scans.Add(new(id, DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture), DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture), reader.GetString(3),
                Metadata(reader), await LoadIncidentsAsync(connection, id, cancellationToken).ConfigureAwait(false))
                { SavedUtc = DateTimeOffset.Parse(reader.GetString(12), CultureInfo.InvariantCulture) });
        }
        return scans;
    }

    /// <summary>Returns exact retained occurrences eligible for first-observation enrichment.</summary>
    public async Task<IReadOnlyList<RetainedOccurrence>> LoadRetainedOccurrencesAsync(DateTimeOffset cutoffUtc, string rulesVersion, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await DatabaseSchema.EnsureAsync(connection, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.signature,i.category,i.occurred_utc,i.summary_json
            FROM incidents i JOIN scans s ON s.id=i.scan_id
            WHERE COALESCE(s.saved_utc,s.finished_utc) >= $cutoff AND s.rules_version=$rules
              AND s.analysis_type IN ('recent','around')
            ORDER BY i.occurred_utc ASC
            """;
        command.Parameters.AddWithValue("$cutoff", cutoffUtc.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$rules", rulesVersion);
        var result = new List<RetainedOccurrence>();
        var seen = new HashSet<(string Signature, IncidentCategory Category, DateTimeOffset Timestamp)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var signature = reader.GetString(0);
            if (!Enum.TryParse<IncidentCategory>(reader.GetString(1), out var category)) continue;
            if (!DateTimeOffset.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var occurred)) continue;
            var timestamp = occurred;
            try
            {
                using var summary = JsonDocument.Parse(reader.GetString(3));
                if (summary.RootElement.ValueKind == JsonValueKind.Object && summary.RootElement.TryGetProperty("ChangeContext", out var context) && context.ValueKind == JsonValueKind.Object &&
                    context.TryGetProperty("FirstObservedUtc", out var observed) && observed.ValueKind == JsonValueKind.String &&
                    observed.TryGetDateTimeOffset(out var first) && first <= occurred) timestamp = first;
            }
            catch (JsonException) { }
            if (seen.Add((signature, category, occurred))) result.Add(new(signature, category, occurred));
            if (seen.Add((signature, category, timestamp))) result.Add(new(signature, category, timestamp));
        }
        return result;
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await DatabaseSchema.EnsureAsync(connection, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, tx, "DELETE FROM incidents; DELETE FROM scans;", [], cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task PruneAsync(DateTimeOffset beforeUtc, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await DatabaseSchema.EnsureAsync(connection, clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction,
            "DELETE FROM incidents WHERE scan_id IN (SELECT id FROM scans WHERE COALESCE(saved_utc,finished_utc) < $before); DELETE FROM scans WHERE COALESCE(saved_utc,finished_utc) < $before;",
            [("$before", beforeUtc.ToUniversalTime().ToString("O"))], cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ScanHistoryMetadata? Metadata(SqliteDataReader reader)
    {
        if (reader.IsDBNull(4)) return null;
        DateTimeOffset? Date(int i) => reader.IsDBNull(i) ? null : DateTimeOffset.Parse(reader.GetString(i), CultureInfo.InvariantCulture);
        long? Long(int i) => reader.IsDBNull(i) ? null : reader.GetInt64(i);
        int? Int(int i) => reader.IsDBNull(i) ? null : reader.GetInt32(i);
        return new(reader.GetString(4), Date(5), Date(6), Long(7), Int(8), Int(9), Int(10), reader.IsDBNull(11) ? null : reader.GetString(11))
            { ImportFingerprint = reader.IsDBNull(13) ? null : reader.GetString(13) };
    }

    private static async Task<IReadOnlyList<StoredIncident>> LoadIncidentsAsync(SqliteConnection connection, string scanId, CancellationToken token)
    {
        await using var command = connection.CreateCommand(); command.CommandText = "SELECT id,occurred_utc,category,severity,signature,summary_json FROM incidents WHERE scan_id=$scan ORDER BY occurred_utc DESC";
        command.Parameters.AddWithValue("$scan", scanId); var result = new List<StoredIncident>();
        await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false)) result.Add(new(reader.GetString(0), DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        return result;
    }

    private static async Task<int> ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, (string Name, string? Value)[] parameters, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value is null ? DBNull.Value : value);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

}
