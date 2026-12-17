using System.Diagnostics.Eventing.Reader;
using System.Text;
using System.Text.Json;
using FaultWitness.Core;

namespace FaultWitness.Platform.Windows;

public sealed record ImportLimits(long FileBytes = 64 * 1024 * 1024, long WerBytes = 1024 * 1024,
    int WerLines = 2000, int LineCharacters = 8192, int Entries = 8,
    long EntryBytes = 8 * 1024 * 1024, long ExpandedBytes = 16 * 1024 * 1024, int Events = 20000);

/// <summary>All paths inside imported data remain references, never filesystem instructions.</summary>
public static class WindowsImportService
{

    public static async Task<ImportResult> ImportAsync(IEnumerable<string> paths, CancellationToken cancellationToken,
        ImportLimits? limits = null)
    {
        limits ??= new ImportLimits();
        var events = new List<NormalizedEvent>();
        var coverage = new List<SourceCoverage>();
        var errors = new List<string>();
        var files = paths.Distinct(StringComparer.OrdinalIgnoreCase).Take(21).ToArray();
        if (files.Length > 20) throw new InvalidDataException("Too many input files.");
        foreach (var path in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(path);
                var imported = info.Extension.ToLowerInvariant() switch
                {
                    ".evtx" => await ReadEvtxAsync(info.FullName, limits, cancellationToken).ConfigureAwait(false),
                    ".wer" => await Task.Run(() => ReadWer(info.FullName, limits, cancellationToken), cancellationToken).ConfigureAwait(false),
                    ".zip" or ".json" => await ReportReader.ReadAsync(info.FullName,
                        new ReportLimits(limits.FileBytes, limits.WerBytes, limits.WerLines, limits.LineCharacters, limits.Entries,
                            limits.EntryBytes, limits.ExpandedBytes, limits.Events), cancellationToken).ConfigureAwait(false),
                    _ => throw new InvalidDataException("Unsupported input format.")
                };
                if (events.Count + imported.Count > limits.Events) throw new InvalidDataException("Record limit exceeded.");
                events.AddRange(imported);
                // A file is a sample, not proof of complete coverage of the originating machine.
                coverage.Add(new(SourceType.Imported, CoverageState.Partial,
                    imported.Count == 0 ? null : imported.Min(static item => item.TimestampUtc),
                    imported.Count == 0 ? null : imported.Max(static item => item.TimestampUtc), "coverage.import_sample"));
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
            {
                errors.Add("Access to the selected diagnostic file was denied.");
                coverage.Add(new(SourceType.Imported, CoverageState.AccessDenied, null, null, "coverage.import_access_denied"));
            }
            catch (Exception exception) when (exception is EventLogException or InvalidDataException or JsonException or IOException or DecoderFallbackException or ArgumentException or NotSupportedException or System.Xml.XmlException or InvalidOperationException or OverflowException or FormatException)
            {
                errors.Add("The selected diagnostic file could not be read safely.");
                coverage.Add(new(SourceType.Imported, CoverageState.Unavailable, null, null, "coverage.import_unavailable"));
            }
        }
        return new ImportResult(new EventBatch(events, coverage), errors);
    }

    private static List<NormalizedEvent> ReadWer(string path, ImportLimits limits, CancellationToken cancellationToken)
    {
        using var stream = OpenSelectedFile(path, limits, cancellationToken, out var observation);
        var report = WerParser.Parse(stream, observation.WriteUtc, $"import:{Path.GetFileName(path)}", limits, cancellationToken);
        VerifySelectedFile(stream, path, observation, cancellationToken);
        return [report];
    }

    private static Task<List<NormalizedEvent>> ReadEvtxAsync(string path, ImportLimits limits, CancellationToken cancellationToken) => Task.Run(() =>
    {
        // EventLogReader opens by path. Keep both the verified file and its parent chain in place during that open and read.
        using var parents = new WindowsDumpFile.ImportDirectoryGuard(path, cancellationToken);
        using var input = OpenSelectedFile(path, limits, cancellationToken, out var observation);
        Span<byte> signature = stackalloc byte[8];
        input.ReadExactly(signature);
        if (!signature.SequenceEqual("ElfFile\0"u8)) throw new InvalidDataException("Invalid EVTX header.");
        var events = new List<NormalizedEvent>();
        using (var reader = new EventLogReader(new EventLogQuery(path, PathType.FilePath)))
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var record = reader.ReadEvent();
                if (record is null) break;
                if (events.Count >= limits.Events) throw new InvalidDataException("EVTX record limit exceeded.");
                events.Add(WindowsDiagnosticsProvider.NormalizeImportedEventRecord(record, path));
            }
        }
        VerifySelectedFile(input, path, observation, cancellationToken);
        return events;
    }, cancellationToken);

    private static FileStream OpenSelectedFile(string path, ImportLimits limits, CancellationToken token,
        out WindowsDumpFile.FileObservation observation)
    {
        var stream = WindowsDumpFile.OpenReport(path, token, out observation, allowRemovable: true) ?? throw new InvalidDataException();
        try
        {
            if (stream.Length > limits.FileBytes) throw new InvalidDataException("Input size limit exceeded.");
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static void VerifySelectedFile(FileStream stream, string path, WindowsDumpFile.FileObservation observation,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!WindowsDumpFile.ReportStillMatches(stream, path, observation, token, allowRemovable: true))
            throw new InvalidDataException("Input changed during import.");
    }
}
