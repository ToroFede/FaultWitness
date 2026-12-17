using Avalonia.Threading;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Rules;

namespace FaultWitness.App;

/// <summary>Open a user-selected file using the same import and analysis pipeline as the file picker.</summary>
internal static class ReportReview
{
    internal static async Task OpenAsync(MainWindow window, string input)
    {
        var model = window.ViewModel;
        model.OpenAnalyze(AnalysisMode.Files);
        model.AddImports([input]);
        await model.AnalyzeImportsAsync().ConfigureAwait(true);
    }

    // Local verification requires a separate data directory. It cannot replace an existing report.
    internal static async Task<int> VerifyAsync(MainWindow window, string input, string output)
    {
        try
        {
            var profile = Environment.GetEnvironmentVariable(DesktopServices.DataDirectoryOverrideVariable);
            if (string.IsNullOrWhiteSpace(profile) || !Path.IsPathFullyQualified(profile) ||
                !Path.IsPathFullyQualified(output) || !Path.IsPathFullyQualified(input) ||
                !Path.GetExtension(output).Equals(".md", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetDirectoryName(Path.GetFullPath(output)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile)),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
                !Path.GetExtension(input).Equals(".json", StringComparison.OrdinalIgnoreCase)) return 2;
            await OpenAsync(window, input).ConfigureAwait(true);
            var model = window.ViewModel;
            if (!model.HasAnalysis || !model.IsImported || model.AllRows.Count == 0 || model.StatusKey == "HistoryError") return 3;
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
            var row = model.AllRows[0];
            model.OpenAnalyze(AnalysisMode.Around);
            var query = new GuidedIncidentSearch(IncidentSymptom.Unknown, null, row.Incident.StartTimeUtc, 30);
            model.SearchCurrentReport(query);
            var match = query.Find(model.AllRows).FirstOrDefault();
            if (match is null) return 4;
            model.Select(match.Row);
            window.UpdateLayout();
            if (model.Page != AppPage.Detail || model.CanInspectDumps) return 5;
            model.BackFromDetail();
            if (model.Page != AppPage.Analyze) return 6;
            model.Navigate(AppPage.Export);
            await window.ExportReady.ConfigureAwait(true);
            window.UpdateLayout();
            var expected = ReportExporter.ToSupportMarkdown(model.Result, model.Text, true, ReleaseIdentity.Display, RuleCatalog.DatabaseVersion);
            if (window.ExportPreview != expected) return 7;
            await using var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await using var writer = new StreamWriter(target);
            await writer.WriteAsync(expected).ConfigureAwait(true);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return 8;
        }
    }
}
