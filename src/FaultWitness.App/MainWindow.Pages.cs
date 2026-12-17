using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;

namespace FaultWitness.App;

public sealed partial class MainWindow
{
    private async Task CopyHistoryAsync()
    {
        var origin = ViewModel.Page;
        ViewModel.ClearFeedback();
        var revision = ViewModel.FeedbackRevision;
        if (Clipboard is null || ViewModel.SelectedHistory is not { } row) { ViewModel.Notify("ClipboardUnavailable", origin, revision); return; }
        await Clipboard.SetTextAsync(HistorySummaryText(row)).ConfigureAwait(true);
        ViewModel.Notify("SummaryCopied", origin, revision);
    }

    private async Task SaveHistoryAsync()
    {
        var origin = ViewModel.Page;
        ViewModel.ClearFeedback();
        var revision = ViewModel.FeedbackRevision;
        if (ViewModel.SelectedHistory is not { } row) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("SaveExport"), SuggestedFileName = "FaultWitness-history.md", DefaultExtension = "md",
            FileTypeChoices = [new FilePickerFileType(T("ExportSummary")) { Patterns = ["*.md"] }]
        }).ConfigureAwait(true);
        if (file is null) return;
        await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
        stream.SetLength(0);
        await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
        await writer.WriteAsync(HistorySummaryText(row)).ConfigureAwait(true);
        ViewModel.Notify("ExportSaved", origin, revision);
    }

    private string HistorySummaryText(HistoryRow row)
    {
        // Stored summaries include timestamps, local change details and user-supplied values.
        // Share only the built-in analysis title and counts grouped by known category.
        var categories = row.Scan.Incidents
            .Select(incident => Enum.TryParse<IncidentCategory>(incident.Category, true, out var category) &&
                Enum.IsDefined(category) ? T("Category" + category) : T("NotAvailable"))
            .GroupBy(category => category).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"- {group.Key} · {group.Count()}");
        return $"# FaultWitness — {row.Title}\n{row.Counts}\n\n" + string.Join("\n", categories);
    }

    private async Task BrowseImportsAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = T("Browse"), AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(T("DiagnosticFiles")) { Patterns = OperatingSystem.IsWindows() ? ["*.evtx", "*.wer", "*.zip", "*.json", "*.ips", "*.jsonl"] : ["*.zip", "*.json", "*.ips", "*.jsonl"] }]
        }).ConfigureAwait(true);
        try { ViewModel.AddImports(files.Select(file => file.TryGetLocalPath()).OfType<string>()); }
        finally { foreach (var file in files) file.Dispose(); }
    }

    private async Task ConfirmClearAsync()
    {
        var dialog = new ClearDataConfirmationWindow();
        dialog.Prepare(ViewModel.Text, this);
        if (await dialog.ShowDialog<bool>(this).ConfigureAwait(true)) await ViewModel.ClearDataAsync().ConfigureAwait(true);
    }
}
