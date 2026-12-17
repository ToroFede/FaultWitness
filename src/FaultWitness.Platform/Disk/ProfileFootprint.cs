namespace FaultWitness.Platform.Disk;

public enum ProfileCategory { HistoryDatabase, HistoryWal, ActiveSettings, RecentCopies, OlderCopies, ParkedCopies, RecoveryJournal }

public sealed record ProfileSize(ProfileCategory Category, int Count, long Logical, long Allocated);

/// <summary>Logical totals. Unknown history size is distinct from an absent database.</summary>
public sealed record ProfileFootprint(long? HistoryBytes, int OldTemporaryCopies, long OldTemporaryBytes, bool Partial)
{
    internal const int EntryLimit = 4096;
    private const string Database = "faultwitness.db";
    private const string Wal = Database + "-wal";
    private const string Prefix = "settings.json.";
    private const string Suffix = ".tmp";
    private const string ParkedSuffix = ".faultwitness-parked";

    public static ProfileFootprint Inspect(string directory) => Inspect(directory, out _);

    /// <summary>Only include verified file metadata. An incomplete category is unknown, never a zero estimate.</summary>
    public static ProfileFootprint Inspect(string directory, out IReadOnlyList<ProfileSize> categories)
    {
        categories = [];
        var totals = Enum.GetValues<ProfileCategory>().ToDictionary(key => key, key => new ProfileSize(key, 0, 0, 0));
        var unknown = new HashSet<ProfileCategory>();
        int visited = 0;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-7);
        try
        {
            if (Path.GetPathRoot(directory) == directory) return new(null, 0, 0, true);
            using var guard = new DiskMetadata.DirectoryGuard(directory);
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                if (++visited > EntryLimit)
                {
                    unknown.UnionWith(totals.Keys);
                    break;
                }
                if (CategoryOf(Path.GetFileName(path)) is not { } category) continue;
                try
                {
                    var item = DiskMetadata.Read(path);
                    if (item.Directory || item.Key.Volume != guard.Key.Volume || item.Links != 1)
                        throw new IOException();
                    if (category == ProfileCategory.RecentCopies)
                    {
                        var modified = OperatingSystem.IsWindows()
                            ? DateTimeOffset.FromFileTime(item.Modified)
                            : DateTimeOffset.FromUnixTimeSeconds(item.Modified);
                        if (modified <= cutoff) category = ProfileCategory.OlderCopies;
                    }
                    var previous = totals[category];
                    if (previous.Count > 0 && category is not (ProfileCategory.OlderCopies or ProfileCategory.RecentCopies
                        or ProfileCategory.ParkedCopies)) throw new IOException();
                    totals[category] = new(category, previous.Count + 1, checked(previous.Logical + item.Length),
                        checked(previous.Allocated + item.Allocated));
                }
                catch (Exception error) when (DiskMetadata.Expected(error) || error is OverflowException)
                {
                    unknown.Add(category);
                    if (category == ProfileCategory.RecentCopies) unknown.Add(ProfileCategory.OlderCopies);
                }
            }
            using var verified = new DiskMetadata.DirectoryGuard(directory);
            if (guard.Key != verified.Key) return new(null, 0, 0, true);
        }
        catch (Exception error) when (DiskMetadata.Expected(error))
        {
            return new(null, 0, 0, true);
        }

        var database = totals[ProfileCategory.HistoryDatabase];
        var wal = totals[ProfileCategory.HistoryWal];
        if ((wal.Count > 0 && database.Count == 0) || database.Logical > long.MaxValue - wal.Logical)
            unknown.Add(ProfileCategory.HistoryDatabase);
        categories = totals.Values.Where(row => !unknown.Contains(row.Category)).OrderBy(row => row.Category).ToArray();
        var old = totals[ProfileCategory.OlderCopies];
        var historyKnown = !unknown.Contains(ProfileCategory.HistoryDatabase) && !unknown.Contains(ProfileCategory.HistoryWal);
        return new(historyKnown ? database.Logical + wal.Logical : null, old.Count, old.Logical, unknown.Count > 0);
    }

    private static ProfileCategory? CategoryOf(string name)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (name.Equals(Database, comparison)) return ProfileCategory.HistoryDatabase;
        if (name.Equals(Wal, comparison)) return ProfileCategory.HistoryWal;
        if (name.Equals("settings.json", comparison)) return ProfileCategory.ActiveSettings;
        if (name.Equals(MaintenanceJournal.FileName, comparison)) return ProfileCategory.RecoveryJournal;
        if (IsTemporary(name)) return ProfileCategory.RecentCopies;
        if (name.EndsWith(ParkedSuffix, StringComparison.Ordinal) && IsTemporary(name[..^ParkedSuffix.Length]))
            return ProfileCategory.ParkedCopies;
        return null;
    }

    internal static bool IsTemporary(string name)
    {
        if (name == SettingsMaintenance.Temporary) return true;
        if (name.Length != Prefix.Length + 32 + Suffix.Length ||
            !name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(Suffix, StringComparison.Ordinal)) return false;
        foreach (var c in name.AsSpan(Prefix.Length, 32))
            if (!char.IsAsciiHexDigit(c)) return false;
        return true;
    }
}
