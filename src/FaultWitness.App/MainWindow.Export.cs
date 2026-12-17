using Avalonia.Input.Platform;
using System.Text;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using FaultWitness.Core;
using FaultWitness.Export;
using FaultWitness.Localization;
using FaultWitness.Rules;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;

namespace FaultWitness.App;

public sealed partial class MainWindow
{
    private bool exportSelectedOnly;
    private ExportFormat exportFormat;
    private ScanResult? detailedExportFor;
    private ReportExporter.SupportBundle? bundle;
    private ExportSupportView? exportSupportView;
    private ExportSupportPresentation? exportSupportPresentation;
    public string ExportPreview { get; private set; } = string.Empty;
    public const int PreviewCharacterLimit = 24_000;
    private ScanResult ExportResult => exportSelectedOnly && ViewModel.Selected is { } selected
        ? new ScanResult([selected.Incident], ViewModel.Result.Coverage, ViewModel.Result.StartedUtc, ViewModel.Result.FinishedUtc)
        : ViewModel.Result;
    private EpisodeAssessment? SelectedAssessment
    {
        get
        {
            if (!exportSelectedOnly || ViewModel.Selected is not { } selected) return null;
            var previous = ReferenceEquals(detailResult, ViewModel.Result) && detailPresentation?.Incident.Id == selected.Incident.Id
                ? detailPresentation.Analysis : null;
            return previous is not null && detailCulture == ViewModel.Text.Culture.Name ? previous :
                IncidentDifferential.Evaluate(selected.Incident, ViewModel.Result, ViewModel.Text, previous?.ComparisonPeer);
        }
    }

    private ExportSupportView ExportSupportPage(bool refresh = true)
    {
        if (exportSupportView is null)
        {
            exportSupportPresentation = new ExportSupportPresentation();
            exportSupportView = new ExportSupportView();
            exportSupportView.OptionsChanged += ExportOptionsChanged;
            exportSupportView.CopyRequested += async () => await RunGuardedAsync(CopySupportAsync).ConfigureAwait(true);
            exportSupportView.SaveRequested += async () => await RunGuardedAsync(SaveExportAsync).ConfigureAwait(true);
        }
        // An opt-in applies only to this visit and this scan.
        if (pageHost.Content != exportSupportView || !ReferenceEquals(detailedExportFor, ViewModel.Result))
            detailedExportFor = null;
        if (refresh) RefreshExportPresentation();
        return exportSupportView;
    }

    private void ExportOptionsChanged(int formatIndex, int scopeIndex, int detailIndex)
    {
        exportFormat = (ExportFormat)Math.Clamp(formatIndex, 0, Enum.GetValues<ExportFormat>().Length - 1);
        exportSelectedOnly = scopeIndex == 1;
        detailedExportFor = detailIndex == 1 ? ViewModel.Result : null;
        RefreshExportPresentation();
    }

    private bool exportReadyToShare;
    private CancellationTokenSource? generating;
    internal Task ExportReady { get; private set; } = Task.CompletedTask;
    private void RefreshExportPresentation()
    {
        generating?.Cancel();
        generating = null;
        bundle = null;
        ExportPreview = string.Empty;
        ExportReady = BuildPreviewAsync();
    }

    private void DisplayPreview(string content, bool available)
    {
        exportReadyToShare = available;
        exportSupportPresentation?.Refresh(ViewModel, exportFormat, exportSelectedOnly, content, bundle?.Events, detailedExportFor is not null);
        exportSupportView?.Refresh(exportSupportPresentation!);
        if (exportSupportView is { } view)
            view.FindControl<WrapPanel>("ExportCommands")!.IsEnabled = available;
    }

    private async Task BuildPreviewAsync()
    {
        if (!ViewModel.HasAnalysis) { DisplayPreview("", false); return; }
        using var request = new CancellationTokenSource();
        generating = request;
        var token = request.Token;
        var result = ExportResult;
        var format = exportFormat;
        var assessment = SelectedAssessment;
        var privacy = new ExportPrivacyOptions(Detailed: detailedExportFor is not null);
        var imported = ViewModel.IsImported;
        var text = new LocalizationService();
        text.SetCulture(ViewModel.Text.Culture.Name);

        (string Text, ReportExporter.SupportBundle? Bundle) Prepare()
        {
            token.ThrowIfCancellationRequested();
            if (format == ExportFormat.Bundle)
            {
                var package = ReportExporter.PrepareBundleForPreview(result, privacy, text, imported, assessment, token);
                return (package.Summary, package);
            }
            return (format == ExportFormat.Json ? ReportExporter.ToJsonForPreview(result, privacy, text, imported, assessment, token) :
                ReportExporter.ToSupportMarkdownForPreview(result, text, imported, ReleaseIdentity.Display, RuleCatalog.DatabaseVersion, assessment, token, privacy), null);
        }

        try
        {
            var large = result.Incidents.Count > 64 || result.Incidents.Sum(i => i.SourceEvents.Count) > 256;
            if (large) DisplayPreview(T("TrackPreparing"), false);
            var ready = large ? await Task.Run(Prepare, token).ConfigureAwait(true) : Prepare();
            token.ThrowIfCancellationRequested();
            (ExportPreview, bundle) = ready;
            DisplayPreview(ExportPreview, true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or InvalidDataException)
        {
            if (token.IsCancellationRequested) return;
            ExportPreview = T(ex is InvalidDataException ? "BundleTooLarge" : "OperationError");
            DisplayPreview(ExportPreview, false);
        }
        finally { if (generating == request) generating = null; }
    }

    public async Task CopySupportAsync()
    {
        var origin = ViewModel.Page;
        ViewModel.ClearFeedback();
        var revision = ViewModel.FeedbackRevision;
        if (Clipboard is null) { ViewModel.Notify("ClipboardUnavailable", origin, revision); return; }
        if (generating is not null || origin == AppPage.Export && !exportReadyToShare) return;
        var result = ExportResult;
        var imported = ViewModel.IsImported;
        var assessment = SelectedAssessment;
        var language = new LocalizationService();
        language.SetCulture(ViewModel.Text.Culture.Name);
        var summary = ExportPreview.Length > 0 && origin == AppPage.Export
            ? ExportPreview : await Task.Run(() => ReportExporter.ToSupportMarkdown(result, language, imported,
                ReleaseIdentity.Display, RuleCatalog.DatabaseVersion, assessment)).ConfigureAwait(true);
        if (origin != ViewModel.Page || revision != ViewModel.FeedbackRevision || Clipboard is null) return;
        await Clipboard.SetTextAsync(summary).ConfigureAwait(true);
        ViewModel.Notify("SummaryCopied", origin, revision);
    }
    private async Task SaveExportAsync()
    {
        var origin = ViewModel.Page;
        ViewModel.ClearFeedback();
        var revision = ViewModel.FeedbackRevision;
        if (generating is not null || !exportReadyToShare || ExportPreview.Length == 0) return;
        var package = bundle;
        var format = exportFormat;
        var preview = ExportPreview;
        if (format == ExportFormat.Bundle && package is null) { ViewModel.Notify("BundleTooLarge", origin, revision); return; }
        var extension = format switch { ExportFormat.Html => "html", ExportFormat.Json => "json", ExportFormat.Bundle => "zip", _ => "md" };
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("SaveExport"), SuggestedFileName = (detailedExportFor is null ? "FaultWitness-summary." : "FaultWitness-detailed.") + extension,
            DefaultExtension = extension, FileTypeChoices = [new FilePickerFileType(T("Export")) { Patterns = ["*." + extension] }]
        }).ConfigureAwait(true);
        if (file is null || origin != ViewModel.Page || !ReferenceEquals(preview, ExportPreview)) return;
        if (format == ExportFormat.Bundle)
        {
            var path = file.TryGetLocalPath();
            if (path is null) { ViewModel.Notify("LocalDestinationRequired", origin, revision); return; }
            try
            {
                await Task.Run(() => ReportExporter.WriteBundleAsync(path, package!, CancellationToken.None)).ConfigureAwait(true);
            }
            catch (InvalidDataException) { ViewModel.Notify("BundleTooLarge", origin, revision); return; }
        }
        else
        {
            await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
            stream.SetLength(0);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            var output = format == ExportFormat.Html ? ReportExporter.HtmlFromPreview(preview) : preview;
            await writer.WriteAsync(output).ConfigureAwait(true);
        }
        ViewModel.Notify("ExportSaved", origin, revision);
    }
}
