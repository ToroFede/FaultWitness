using System.Diagnostics;

namespace FaultWitness.Platform.Disk;

public sealed record LocalVolume(string Root, long Total, long Available);
public enum FileGroup { Documents, Media, Archives, Applications, Other }
public sealed record StorageItem(string RelativePath, FileGroup Group, long Logical, long Allocated);
public sealed record SurveyProgress(int Files, long Logical, long Allocated, int Excluded, int Skipped, int Duplicates);
public sealed record SurveyResult(IReadOnlyList<StorageItem> Items, SurveyProgress Totals, bool Cancelled, bool Limited);

public static class StorageSurvey
{
    public const int EntryLimit = 50_000;

    public static IReadOnlyList<LocalVolume> Volumes()
    {
        var result = new List<LocalVolume>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                DiskMetadata.LocalRoot(drive.Name);
                if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                    result.Add(new(drive.Name, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (Exception error) when (DiskMetadata.Expected(error)) { }
        }
        return result;
    }

    public static SurveyResult Measure(string path, IEnumerable<string> exclusions, IProgress<SurveyProgress>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(exclusions);
        var excludedNames = exclusions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = new List<StorageItem>();
        var seen = new HashSet<FileKey>();
        var pending = new Stack<(string Path, FileKey Key)>();
        var timer = Stopwatch.StartNew();
        long logical = 0, allocated = 0;
        int skipped = 0, excluded = 0, duplicates = 0, visited = 0;
        bool limited = false;
        SurveyProgress Snapshot() => new(items.Count, logical, allocated, excluded, skipped, duplicates);

        try
        {
            token.ThrowIfCancellationRequested();
            using var root = new DiskMetadata.DirectoryGuard(path);
            pending.Push((path, root.Key));
            seen.Add(root.Key);
            while (!limited && pending.TryPop(out var folder))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var guard = new DiskMetadata.DirectoryGuard(folder.Path);
                    if (guard.Key != folder.Key) throw new IOException();

                    foreach (var child in Directory.EnumerateFileSystemEntries(folder.Path))
                    {
                        token.ThrowIfCancellationRequested();
                        if (++visited > EntryLimit) { limited = true; break; }
                        if (timer.ElapsedMilliseconds >= 150)
                        {
                            progress?.Report(Snapshot());
                            timer.Restart();
                        }
                        if (excludedNames.Contains(Path.GetFileName(child))) { excluded++; continue; }
                        try
                        {
                            var file = DiskMetadata.Read(child);
                            if (file.Key.Volume != root.Key.Volume) { skipped++; continue; }
                            if (!seen.Add(file.Key)) { duplicates++; continue; }
                            if (file.Directory) pending.Push((child, file.Key));
                            else
                            {
                                if (file.Length > long.MaxValue - logical || file.Allocated > long.MaxValue - allocated)
                                {
                                    limited = true;
                                    break;
                                }
                                items.Add(new(Path.GetRelativePath(path, child), Classify(child), file.Length, file.Allocated));
                                logical += file.Length;
                                allocated += file.Allocated;
                            }
                        }
                        catch (Exception error) when (DiskMetadata.Expected(error)) { skipped++; }
                    }
                }
                catch (Exception error) when (DiskMetadata.Expected(error)) { skipped++; }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (DiskMetadata.Expected(error)) { skipped++; }
        return new(items, Snapshot(), token.IsCancellationRequested, limited);
    }

    private static FileGroup Classify(string path) => Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".PDF" or ".TXT" or ".DOC" or ".DOCX" or ".XLSX" or ".CSV" or ".ODT" or ".PPTX" => FileGroup.Documents,
        ".MP4" or ".MOV" or ".MP3" or ".MKV" or ".FLAC" or ".WAV" or ".JPEG" or ".JPG" or ".PNG" or ".HEIC" or ".WEBP" => FileGroup.Media,
        ".ZIP" or ".TAR" or ".GZ" or ".XZ" or ".7Z" or ".RAR" or ".ISO" => FileGroup.Archives,
        ".EXE" or ".MSI" or ".APK" or ".DEB" or ".RPM" or ".DLL" or ".SO" or ".DYLIB" or ".DMG" => FileGroup.Applications,
        _ => FileGroup.Other
    };
}
