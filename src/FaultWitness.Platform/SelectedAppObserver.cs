using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using FaultWitness.Core;
using Microsoft.Win32.SafeHandles;

namespace FaultWitness.Platform;

public enum ObservationStage { Waiting, Running }

/// <summary>Waits for a newly started process of one name. The deadline covers both launch and exit.</summary>
public static class SelectedAppObserver
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(30);

    public static Task<TrialSession> ObserveAsync(string appName, TrialScenario scenario, TimeSpan limit,
        CancellationToken token, IProgress<ObservationStage>? progress = null)
    {
        if (!FollowUpCase.ValidAppName(appName) || !Enum.IsDefined(scenario))
            throw new ArgumentException("Expected a single application name and scenario.", nameof(appName));
        if (limit <= TimeSpan.Zero || limit > MaximumDuration) throw new ArgumentOutOfRangeException(nameof(limit));
        var name = OperatingSystem.IsWindows() && appName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? appName[..^4] : appName;
        if (!FollowUpCase.ValidAppName(name)) throw new ArgumentException("Invalid process name.", nameof(appName));
        return Task.Run(() => ObserveCoreAsync(scenario, limit, progress, TimeProvider.System,
            () => NewProcesses(name), Interval, token), token);
    }

    internal interface IObservedProcess : IDisposable
    {
        DateTimeOffset StartedUtc { get; }
        string? Version { get; }
        bool HasExited { get; }
        int? ExitCode { get; }
        DateTimeOffset? ExitUtc { get; }
    }

    internal static async Task<TrialSession> ObserveCoreAsync(TrialScenario scenario, TimeSpan limit,
        IProgress<ObservationStage>? progress, TimeProvider clock, Func<IObservedProcess[]> snapshot, TimeSpan interval, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var since = clock.GetUtcNow();
        var deadline = clock.GetTimestamp();
        IObservedProcess? target = null;
        var started = since;
        var selectedLaunch = false;
        string? version = null;
        TrialSession Finish(TrialObservation state, DateTimeOffset end) => new(started, end > started ? end : started.AddTicks(1),
            scenario, TrialMode.Process, state, TrialDeclaration.Unknown) { AppVersion = version, LaunchUnverified = !selectedLaunch };
        try
        {
            progress?.Report(ObservationStage.Waiting);
            while (clock.GetElapsedTime(deadline) < limit)
            {
                token.ThrowIfCancellationRequested();
                if (target == null)
                {
                    var candidates = snapshot();
                    try
                    {
                        foreach (var candidate in candidates)
                        {
                            if (candidate.StartedUtc <= since || candidate.StartedUtc > clock.GetUtcNow()) continue;
                            if (target != null) return Finish(TrialObservation.Incomplete, clock.GetUtcNow());
                            target = candidate;
                            started = candidate.StartedUtc;
                        }
                    }
                    finally
                    {
                        foreach (var candidate in candidates)
                            if (!ReferenceEquals(candidate, target)) candidate.Dispose();
                    }
                    if (target != null)
                    {
                        selectedLaunch = true;
                        progress?.Report(ObservationStage.Running);
                        version = target.Version;
                    }
                }
                if (target?.HasExited == true)
                {
                    var end = target.ExitUtc;
                    if (end == null || end <= started || end > clock.GetUtcNow() || end - since > limit)
                        return Finish(TrialObservation.Incomplete, clock.GetUtcNow());
                    var state = target.ExitCode switch { null => TrialObservation.Incomplete,
                        0 => TrialObservation.RegularExit, _ => TrialObservation.NonzeroExit };
                    return Finish(state, end.Value);
                }
                var remaining = limit - clock.GetElapsedTime(deadline);
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining < interval ? remaining : interval, clock, token).ConfigureAwait(false);
            }
            return Finish(TrialObservation.Incomplete, clock.GetUtcNow());
        }
        catch (Exception e) when (Expected(e))
        {
            token.ThrowIfCancellationRequested();
            return Finish(TrialObservation.Incomplete, clock.GetUtcNow());
        }
        finally { target?.Dispose(); }
    }

    private static IObservedProcess[] NewProcesses(string name)
    {
        var processes = Process.GetProcessesByName(name);
        return processes.Select(static p => (IObservedProcess)new NamedProcess(p)).ToArray();
    }

    private static bool Expected(Exception e) => e is Win32Exception or InvalidOperationException or
        NotSupportedException or UnauthorizedAccessException or IOException;

    private sealed class NamedProcess(Process process) : IObservedProcess
    {
        private SafeProcessHandle? queryHandle;
        private SafeProcessHandle QueryHandle
        {
            get
            {
                queryHandle ??= OpenProcess(0x101000 /* SYNCHRONIZE | QUERY_LIMITED_INFORMATION */, false, process.Id);
                if (queryHandle.IsInvalid) throw new Win32Exception();
                return queryHandle;
            }
        }

        private (long Start, long End) Times()
        {
            if (!GetProcessTimes(QueryHandle, out var start, out var end, out _, out _)) throw new Win32Exception();
            return (start, end);
        }

        public DateTimeOffset StartedUtc => OperatingSystem.IsWindows()
            ? DateTimeOffset.FromFileTime(Times().Start).ToUniversalTime() : process.StartTime.ToUniversalTime();
        public bool HasExited => OperatingSystem.IsWindows() ? WaitForSingleObject(QueryHandle, 0) switch
        { 0 => true, 258 => false, _ => throw new Win32Exception() } : process.HasExited;
        // Unix only guarantees an exit code for a child of the observing process.
        public int? ExitCode => OperatingSystem.IsWindows() && GetExitCodeProcess(QueryHandle, out var exitCode) ? unchecked((int)exitCode) : null;
        public DateTimeOffset? ExitUtc => OperatingSystem.IsWindows() && Times().End is var end && end != 0
            ? DateTimeOffset.FromFileTime(end).ToUniversalTime() : null;
        public string? Version
        {
            get
            {
                if (!OperatingSystem.IsWindows()) return null;
                try
                {
                    var path = new char[1024];
                    var length = (uint)path.Length;
                    if (!QueryFullProcessImageNameW(QueryHandle, 0, path, ref length)) return null;
                    var image = new string(path, 0, (int)length);
                    if (!Path.IsPathFullyQualified(image) || image.StartsWith(@"\\", StringComparison.Ordinal)) return null;
                    // Reuse the local-file boundary so version metadata never follows a link or remote mount.
                    if (!ReportReader.IsLocalFile(new FileInfo(image), long.MaxValue)) return null;
                    var info = FileVersionInfo.GetVersionInfo(image);
                    if (string.IsNullOrEmpty(info.FileVersion)) return null;
                    return string.Create(CultureInfo.InvariantCulture, $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}");
                }
                catch (Exception e) when (Expected(e)) { return null; }
            }
        }
        public void Dispose()
        {
            queryHandle?.Dispose();
            process.Dispose();
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint timeout);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle handle, out uint exitCode);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle handle, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle handle, uint flags, [Out] char[] buffer, ref uint size);
}
