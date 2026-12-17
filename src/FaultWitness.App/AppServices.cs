using System.Text.Json;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;
using FaultWitness.Platform;
#if WINDOWS
using FaultWitness.Platform.Windows;
#endif
using FaultWitness.Rules;
using FaultWitness.Storage;

namespace FaultWitness.App;

public enum AppWindowState { Normal, Maximized }

public sealed record UserSettings(string Language = "system", AppTheme Theme = AppTheme.System,
    AnalysisPeriod Period = AnalysisPeriod.Week, int RetentionDays = 30,
    double WindowWidth = WindowLifecyclePolicy.FirstLaunchWidth, double WindowHeight = WindowLifecyclePolicy.FirstLaunchHeight,
    AppWindowState WindowState = AppWindowState.Normal, bool ReduceMotion = false, bool UseSystemBackdrop = false);

public interface IAppServices
{
    string? DataDirectory => null;
    bool PreferReducedMotion => false;
    IDumpInspector? DumpInspector => null;
    CaptureWorkflow? CreateCaptureWorkflow() => null;
    Task<ScanResult> AnalyzeAsync(DateTimeOffset from, DateTimeOffset endUtc, IProgress<string> progress, CancellationToken token);
    Task<ScanResult> ReadTrialAsync(DateTimeOffset start, DateTimeOffset endUtc, CancellationToken token) =>
        AnalyzeAsync(start, endUtc, new Progress<string>(), token);
    Task<ImportResult> ImportAsync(string path, CancellationToken token);
    Task<ScanResult> AnalyzeImportedAsync(EventBatch batch, CancellationToken token);
    Task<IReadOnlyList<DiagnosticReadinessItem>> ReadinessAsync(CancellationToken token);
    Task<IReadOnlyDictionary<string, string>> InventoryAsync(CancellationToken token);
    async Task<SystemInventorySnapshot> SystemInventoryAsync(CancellationToken token)
    {
        var values = await InventoryAsync(token).ConfigureAwait(false);
        var fields = values.Select(pair => new InventoryField(pair.Key, pair.Value)).ToArray();
        return new SystemInventorySnapshot([new InventoryGroup(InventoryGroups.InventoryGroupOperatingSystem,
            [new InventoryDevice("legacy", fields)])]);
    }
    Task SaveAsync(ScanResult result, int retentionDays, ScanHistoryMetadata metadata, CancellationToken token);
    Task<IReadOnlyList<StoredScan>> LoadHistoryAsync(CancellationToken token);
    Task ClearAsync(CancellationToken token);
    UserSettings LoadSettings();
    void SaveSettings(UserSettings settings);
}

public sealed class DesktopServices : IAppServices
{
    public const string DataDirectoryOverrideVariable = "FAULTWITNESS_DATA_DIRECTORY";
    public string DataDirectory => root;
#if WINDOWS
    public bool PreferReducedMotion => WindowsAppearance.ReduceMotion;
    public IDumpInspector DumpInspector { get; } = new WindowsDumpInspector();
    private readonly WindowsDiagnosticsProvider provider = new();
    private static IChangeHistoryProvider Changes => new WindowsChangeHistoryProvider();
    public Task<IReadOnlyList<DiagnosticReadinessItem>> ReadinessAsync(CancellationToken token)
        => new WindowsDiagnosticReadiness().GetAsync(token);
    public Task<SystemInventorySnapshot> SystemInventoryAsync(CancellationToken token) => new WindowsSystemInventory().GetAsync(token);
#else
    public bool PreferReducedMotion => PortableAppearance.ReduceMotion();
    private readonly PortableDiagnosticsProvider provider = new();
    private IChangeHistoryProvider Changes => provider;
    public Task<IReadOnlyList<DiagnosticReadinessItem>> ReadinessAsync(CancellationToken token)
        => provider.GetReadinessAsync(token);
    public Task<SystemInventorySnapshot> SystemInventoryAsync(CancellationToken token)
        => Task.FromResult(PortableInventory.Read(token));
#endif
    private readonly string root;
    public DesktopServices(string? dataDirectory = null)
    {
        var overrideDirectory = Environment.GetEnvironmentVariable(DataDirectoryOverrideVariable);
        root = dataDirectory ?? (string.IsNullOrWhiteSpace(overrideDirectory)
            ? DefaultProfile(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify))
            : Path.GetFullPath(overrideDirectory));
    }

    internal static string DefaultProfile(string localData)
    {
        if (!Path.IsPathFullyQualified(localData))
            throw new InvalidOperationException("The operating system did not supply an absolute data directory.");
        return Path.Combine(localData, "FaultWitness");
    }

    public static string TrialSourceKey =>
#if WINDOWS
        "CheckWindows";
#else
        "CheckPortable";
#endif

    public async Task<ScanResult> ReadTrialAsync(DateTimeOffset start, DateTimeOffset endUtc, CancellationToken token)
    {
#if WINDOWS
        var batch = await WindowsDiagnosticsProvider.ReadTrialLogsAsync(start, endUtc, token).ConfigureAwait(false);
#else
        var batch = await provider.ReadAsync(start, endUtc, token).ConfigureAwait(false);
#endif
        return await Task.Run(() => new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(batch, start, endUtc, token), token)
            .ConfigureAwait(false);
    }

    public async Task<ScanResult> AnalyzeAsync(DateTimeOffset from, DateTimeOffset endUtc, IProgress<string> progress, CancellationToken token)
    {
        progress.Report("ReadingSources");
        var batch = await provider.ReadAsync(from, endUtc, token).ConfigureAwait(false);
        progress.Report("EvaluatingEvidence");
        var scan = await Task.Run(() => new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(batch, from, endUtc, token), token).ConfigureAwait(false);
        progress.Report("ReadingChangeHistory");
        IReadOnlyList<RetainedOccurrence> retained = [];
        var historyAvailable = true;
        var settings = LoadSettings();
        if (settings.RetentionDays > 0 && File.Exists(Path.Combine(root, "faultwitness.db")))
        {
            try
            {
                var store = new FaultWitnessStore(Path.Combine(root, "faultwitness.db"));
                await store.InitializeAsync(token).ConfigureAwait(false);
                retained = await store.LoadRetainedOccurrencesAsync(DateTimeOffset.UtcNow.AddDays(-settings.RetentionDays),
                    RuleCatalog.DatabaseVersion, token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException) { historyAvailable = false; }
        }
        return await ChangeHistoryEnricher.EnrichAsync(scan, retained, Changes, token, historyAvailable).ConfigureAwait(false);
    }
    public Task<ImportResult> ImportAsync(string path, CancellationToken token) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" or ".zip" => ReportReader.ImportAsync(path, token),
#if WINDOWS
        ".wer" or ".evtx" => WindowsImportService.ImportAsync([path], token),
#endif
        _ => PortableCrashReader.ImportAsync(path, token)
    };
    public Task<ScanResult> AnalyzeImportedAsync(EventBatch batch, CancellationToken token) => Task.Run(() =>
    {
        var from = batch.Events.Count > 0 ? batch.Events.Min(item => item.TimestampUtc) : DateTimeOffset.UtcNow;
        var to = batch.Events.Count > 0 ? batch.Events.Max(item => item.TimestampUtc) : from;
        return new IncidentAnalyzer(RuleCatalog.CreateDefault()).Analyze(batch, from, to, token);
    }, token);
    public async Task<IReadOnlyDictionary<string, string>> InventoryAsync(CancellationToken token)
    {
        return (await SystemInventoryAsync(token).ConfigureAwait(false)).ToSummary();
    }
    public async Task SaveAsync(ScanResult result, int retentionDays, ScanHistoryMetadata metadata, CancellationToken token)
    {
        Directory.CreateDirectory(root);
        var store = new FaultWitnessStore(Path.Combine(root, "faultwitness.db"));
        await store.InitializeAsync(token).ConfigureAwait(false);
        if (retentionDays > 0)
        {
            // Compact history displays the latest twenty summaries. Store language-neutral rule
            // outcomes only, without trial answers or an additional copy of the event payload.
            var decisions = await Task.Run(() =>
            {
                var text = new LocalizationService();
                var recent = new Dictionary<Guid, StoredAssessment>();
                foreach (var incident in result.Incidents.OrderByDescending(i => i.StartTimeUtc).Take(20))
                {
                    token.ThrowIfCancellationRequested();
                    var summary = IncidentDifferential.Evaluate(incident, result, text);
                    recent[incident.Id] = new(IncidentDifferential.RuleVersion, summary.ConclusionKey);
                }
                return recent;
            }, token).ConfigureAwait(false);
            await store.SaveScanAsync(result, RuleCatalog.DatabaseVersion, metadata with { Assessments = decisions }, token).ConfigureAwait(false);
        }
        if (retentionDays > 0) await store.PruneAsync(DateTimeOffset.UtcNow.AddDays(-retentionDays), token).ConfigureAwait(false);
    }
    public async Task<IReadOnlyList<StoredScan>> LoadHistoryAsync(CancellationToken token)
    {
        Directory.CreateDirectory(root); var store = new FaultWitnessStore(Path.Combine(root, "faultwitness.db"));
        await store.InitializeAsync(token).ConfigureAwait(false);
        var retention = LoadSettings().RetentionDays;
        if (retention > 0) await store.PruneAsync(DateTimeOffset.UtcNow.AddDays(-retention), token).ConfigureAwait(false);
        return await store.LoadScansAsync(100, token).ConfigureAwait(false);
    }
    public async Task ClearAsync(CancellationToken token)
    {
        Directory.CreateDirectory(root);
        var store = new FaultWitnessStore(Path.Combine(root, "faultwitness.db"));
        await store.InitializeAsync(token).ConfigureAwait(false);
        await store.ClearAsync(token).ConfigureAwait(false);
    }
    public UserSettings LoadSettings()
    {
        try
        {
            var path = Path.Combine(root, "settings.json");
            if (!File.Exists(path) || !ReportReader.IsLocalFile(new FileInfo(path), 64 * 1024)) return new();
            var settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path)) ?? new();
            return settings with { RetentionDays = Math.Clamp(settings.RetentionDays, 0, 365),
                Theme = Enum.IsDefined(settings.Theme) ? settings.Theme : AppTheme.System,
                Period = Enum.IsDefined(settings.Period) ? settings.Period : AnalysisPeriod.Week,
                WindowWidth = double.IsFinite(settings.WindowWidth) ? Math.Max(WindowLifecyclePolicy.MinimumWidth, settings.WindowWidth) : WindowLifecyclePolicy.FirstLaunchWidth,
                WindowHeight = double.IsFinite(settings.WindowHeight) ? Math.Max(WindowLifecyclePolicy.MinimumHeight, settings.WindowHeight) : WindowLifecyclePolicy.FirstLaunchHeight,
                WindowState = Enum.IsDefined(settings.WindowState) && WindowLifecyclePolicy.IsRestorableState(settings.WindowState) ? settings.WindowState : AppWindowState.Normal };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    public void SaveSettings(UserSettings settings)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "settings.json");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // Complete any interrupted zero-day deletion before enabling persistent storage again.
            if (settings.RetentionDays > 0 && LoadSettings().RetentionDays == 0)
                new FollowUpStore(root).DeleteAsync(CancellationToken.None).GetAwaiter().GetResult();
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}
