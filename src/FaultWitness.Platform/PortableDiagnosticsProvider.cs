using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using FaultWitness.Core;
using FaultWitness.Platform.Disk;

namespace FaultWitness.Platform;

/// <summary>Local, unprivileged sources. Retention and visibility are never assumed complete.</summary>
public sealed class PortableDiagnosticsProvider : IPlatformDiagnosticsProvider, IDiagnosticCapabilityProvider, IChangeHistoryProvider
{
    private const string Journal = "/usr/bin/journalctl";
    private const string Reports = "DiagnosticReports";

    public Task<EventBatch> ReadAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                if (OperatingSystem.IsLinux())
                    return await ReadJournalAsync(fromUtc, toUtc, timeout.Token).ConfigureAwait(false);
                if (OperatingSystem.IsMacOS())
                    return await ReadReportsAsync(ReportFolders(), fromUtc, toUtc, timeout.Token).ConfigureAwait(false);
                return Batch([], CoverageState.NotSupported, fromUtc, toUtc);
            }
            catch (Exception error) when (PortableCrashReader.IsInputError(error) || error is Win32Exception or OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Batch([], error is UnauthorizedAccessException or Win32Exception { NativeErrorCode: 13 }
                    ? CoverageState.AccessDenied : CoverageState.Unavailable, fromUtc, toUtc);
            }
        }, cancellationToken);

    public Task<IReadOnlyList<DiagnosticReadinessItem>> GetReadinessAsync(CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<DiagnosticReadinessItem>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = CoverageState.NotSupported;
            if (OperatingSystem.IsLinux())
            {
                try { state = JournalAvailability(); }
                catch (UnauthorizedAccessException) { state = CoverageState.AccessDenied; }
                catch (IOException) { state = CoverageState.Unavailable; }
            }
            if (OperatingSystem.IsMacOS())
            {
                state = CoverageState.Unavailable;
                foreach (var path in ReportFolders())
                {
                    try
                    {
                        var physical = ReportReader.LocalPath(new DirectoryInfo(path));
                        using var guard = new DiskMetadata.DirectoryGuard(physical);
                        using var entries = Directory.EnumerateFiles(physical, "*.ips").GetEnumerator();
                        _ = entries.MoveNext();
                        state = CoverageState.Partial;
                        break;
                    }
                    catch (UnauthorizedAccessException) { state = CoverageState.AccessDenied; }
                    catch (Exception error) when (DiskMetadata.Expected(error) || error is InvalidDataException) { }
                }
            }
            return [new(OperatingSystem.IsLinux() ? "PortableJournal" : "PortableReports", state, Detail(state))];
        }, cancellationToken);

    // Keep recurrence from retained scans, with no claims about OS change history.
    public Task<ChangeHistoryBatch> GetChangesAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ChangeHistoryBatch([], [new(SourceType.ChangeHistory, CoverageState.NotSupported,
            fromUtc, toUtc, "PortableUnsupported", "ChangeSourceLocalHistory")]));
    }

    private static CoverageState JournalAvailability()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(Journal)) return CoverageState.NotSupported;
        if (!Directory.Exists("/run/systemd/system") && !Directory.Exists("/run/log/journal") &&
            !Directory.Exists("/var/log/journal")) return CoverageState.Unavailable;
        var mode = File.GetUnixFileMode(Journal);
        return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0
            ? CoverageState.AccessDenied : CoverageState.Partial;
    }

    private static async Task<EventBatch> ReadJournalAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken token)
    {
        var state = JournalAvailability();
        if (state != CoverageState.Partial) return Batch([], state, from, to);
        // No shell, pager, raw core, command line, stack trace, environment or free-text message.
        var start = new ProcessStartInfo(Journal)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList =
            {
                "--no-pager", "--output=json", "--lines=4096",
                "--output-fields=MESSAGE_ID,_EXE,_BOOT_ID,COREDUMP_SIGNAL,COREDUMP_PID,COREDUMP_EXE,COREDUMP_COMM,COREDUMP_TIMESTAMP",
                "--since=@" + from.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                "--until=@" + (to.ToUnixTimeSeconds() + 1).ToString(CultureInfo.InvariantCulture),
                "MESSAGE_ID=" + PortableCrashReader.MessageId
            }
        };
        start.Environment["LC_ALL"] = "C";
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        try
        {
            var errors = new byte[16384];
            var stderr = process.StandardError.BaseStream.ReadAtLeastAsync(errors, errors.Length, false, token).AsTask();
            var buffer = new byte[PortableCrashReader.MaximumBytes + 1];
            var count = await process.StandardOutput.BaseStream.ReadAtLeastAsync(buffer, buffer.Length, false, token).ConfigureAwait(false);
            if (count == buffer.Length) throw new InvalidDataException();
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            var warning = System.Text.Encoding.UTF8.GetString(errors, 0, await stderr.ConfigureAwait(false));
            if (count == 0 && (warning.Contains("permission", StringComparison.OrdinalIgnoreCase) ||
                              warning.Contains("access denied", StringComparison.OrdinalIgnoreCase)))
                return Batch([], CoverageState.AccessDenied, from, to);
            if (process.ExitCode != 0 || count == 0 && warning.Contains("No journal files", StringComparison.Ordinal))
                return Batch([], CoverageState.Unavailable, from, to);
            return Batch(count == 0 ? [] : PortableCrashReader.ReadJournal(buffer.AsMemory(0, count), token, live: true),
                CoverageState.Partial, from, to);
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
    }

    private static IEnumerable<string> ReportFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (Path.IsPathFullyQualified(home)) yield return Path.Combine(home, "Library/Logs/DiagnosticReports");
        yield return "/Library/Logs/DiagnosticReports";
    }

    internal static async Task<EventBatch> ReadReportsAsync(IEnumerable<string> folders, DateTimeOffset from,
        DateTimeOffset to, CancellationToken token)
    {
        long remaining = 128 * 1024 * 1024;
        var events = new Dictionary<Guid, NormalizedEvent>();
        var state = CoverageState.Unavailable;
        foreach (var path in folders)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var directory = new DirectoryInfo(ReportReader.LocalPath(new DirectoryInfo(path)));
                using var guard = new DiskMetadata.DirectoryGuard(directory.FullName);
                // Prefer recent files under the byte limit. Filter by captureTime, never by file timestamp.
                var files = directory.EnumerateFiles("*.ips").Take(4096).OrderByDescending(file => file.LastWriteTimeUtc).Take(1024);
                var seen = false;
                foreach (var file in files)
                {
                    seen = true;
                    token.ThrowIfCancellationRequested();
                    if (remaining <= 0) break;
                    try
                    {
                        var bytes = await PortableCrashReader.ReadFileAsync(file, remaining, token).ConfigureAwait(false);
                        remaining -= bytes.Length;
                        state = CoverageState.Partial;
                        var item = PortableCrashReader.ReadIps(bytes);
                        if (item.TimestampUtc >= from && item.TimestampUtc <= to) events.TryAdd(item.Id, item);
                    }
                    catch (UnauthorizedAccessException) when (state != CoverageState.Partial) { state = CoverageState.AccessDenied; }
                    catch (Exception error) when (PortableCrashReader.IsInputError(error)) { }
                }
                if (!seen && state == CoverageState.Unavailable) state = CoverageState.Partial;
            }
            catch (UnauthorizedAccessException) when (state != CoverageState.Partial) { state = CoverageState.AccessDenied; }
            catch (Exception error) when (PortableCrashReader.IsInputError(error) || DiskMetadata.Expected(error)) { }
        }
        return Batch(events.Values, state, from, to, Reports);
    }

    private static EventBatch Batch(IEnumerable<NormalizedEvent> items, CoverageState state, DateTimeOffset from,
        DateTimeOffset to, string? channel = null) =>
        new(items.Where(item => item.TimestampUtc >= from && item.TimestampUtc <= to),
            [new(SourceType.EventLog, state, from, to, Detail(state), channel ?? (OperatingSystem.IsLinux() ? "journal" : Reports))]);

    private static string Detail(CoverageState state) => state switch
    {
        CoverageState.AccessDenied => "PortableDenied",
        CoverageState.Partial => "PortableLimited",
        CoverageState.NotSupported => "PortableUnsupported",
        _ => "PortableUnavailable"
    };
}
