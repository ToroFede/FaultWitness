using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;
using FaultWitness.Export;
using static FaultWitness.UI.Tests.CommandFeedbackTests;

namespace FaultWitness.UI.Tests;

public sealed class MinimalExportTests
{
    [AvaloniaFact]
    public async Task ClipboardMatchesSelectedPreviewAcrossFormatsAndLanguagesWithoutInventoryOrHistory()
    {
        var window = Open(new TestServices());
        try
        {
            var vm = window.ViewModel;
            var scan = UnifiedEvidenceTests.Create();
            var incident = scan.Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash);
            var changes = Enumerable.Range(1, 43).Select(index => new RelatedSystemChange(
                new($"CANARY-{index}", "Windows", incident.StartTimeUtc.AddDays(-index), ChangeCategory.DriverInstalled,
                    "ChangeSourceSetupApi", $"CANARY printer {index}", ChangeSubsystem.Printer, "97.36.541.88", "97.36.541.89",
                    "CANARY", "CANARY"), ContextualRelevance.Low, ChangeTiming.Before, TimeSpan.FromDays(-index), "CANARY")).ToArray();
            incident = incident with
            {
                RelatedChanges = changes,
                ChangeContext = new(incident.StartTimeUtc, FirstObservationBasis.RetainedHistory, true, []) { TotalChangeCount = 43 }
            };
            scan = scan with { Incidents = scan.Incidents.Select(i => i.Id == incident.Id ? incident : i).ToArray() };
            vm.SetResult(scan, imported: true);
            vm.Select(vm.AllRows.Single(row => row.Incident.Id == incident.Id));
            vm.Navigate(AppPage.Export);
            var page = Current<ExportSupportView>(window);
            var detail = page.FindControl<ComboBox>("ExportDetail")!;
            Assert.Equal(0, detail.SelectedIndex);
            page.FindControl<ComboBox>("ExportScope")!.SelectedIndex = 1;
            var model = Assert.IsType<ExportSupportPresentation>(page.DataContext);
            foreach (var culture in vm.Text.SupportedCultures)
            {
                vm.ChangeSettings(vm.Settings with { Language = culture.Name });
                Assert.Equal(vm.Text.Get("ShareMinDetail"), AutomationProperties.GetName(detail));
                Assert.Equal(vm.Text.Get("ShareMinNotice"), model.PrivacyNotice);
                var decision = IncidentDifferential.Evaluate(incident, scan, vm.Text);
                Assert.NotNull(decision.ComparisonPeer);
                foreach (var format in Enum.GetValues<ExportFormat>())
                {
                    page.FindControl<ComboBox>("ExportFormat")!.SelectedIndex = (int)format;
                    await window.ExportReady;
                    await window.CopySupportAsync();
                    Assert.Equal(model.Preview, window.ExportPreview);
                    Assert.Equal(window.ExportPreview, await window.Clipboard!.TryGetTextAsync());
                    VerifyMinimal(window.ExportPreview);
                    if (format is not ExportFormat.Json)
                    {
                        Assert.Contains(vm.Text.Get("TrackScopeNote"), window.ExportPreview, StringComparison.Ordinal);
                        Assert.Contains(decision.Conclusion, window.ExportPreview, StringComparison.Ordinal);
                    }
                    if (format is ExportFormat.Json or ExportFormat.Bundle)
                    {
                        var json = format == ExportFormat.Bundle ? model.BundleEvents : model.Preview;
                        VerifyMinimal(json);
                        using var data = JsonDocument.Parse(json);
                        var entry = Assert.Single(data.RootElement.GetProperty("Incidents").EnumerateArray());
                        Assert.Equal(vm.Text.Get("TrackScopeNote"), entry.GetProperty("Scope").GetString());
                        Assert.Contains(entry.GetProperty("Assessment").EnumerateArray(), value => value.GetString() == decision.Conclusion);
                    }
                }
            }

            void VerifyMinimal(string summary)
            {
                Assert.Contains("0xC0000005", summary, StringComparison.Ordinal);
                foreach (var secret in new[] { "RenderBench", "CanvasRuntime", "CANARY", "97.36.", "2.3.4.5", "1.0.0.0",
                             "ref-", "synthetic-record", incident.Id.ToString(), incident.AnchorEvent.Id.ToString(), "0x0000007E" })
                    Assert.DoesNotContain(secret, summary, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DetailedExportRequiresOptInForEachVisitAndEachScan()
    {
        var window = Open(new TestServices());
        try
        {
            var vm = window.ViewModel;
            vm.SetResult(UnifiedEvidenceTests.Create());
            vm.Navigate(AppPage.Export);
            var page = Current<ExportSupportView>(window);
            var detail = page.FindControl<ComboBox>("ExportDetail")!;
            var model = Assert.IsType<ExportSupportPresentation>(page.DataContext);
            page.FindControl<ComboBox>("ExportFormat")!.SelectedIndex = (int)ExportFormat.Bundle;
            detail.SelectedIndex = 1;
            await window.ExportReady;
            Assert.Equal(vm.Text.Get("ShareMinWarning"), model.PrivacyNotice);
            Assert.Contains("RenderBench.exe", model.Preview, StringComparison.Ordinal);
            Assert.Contains("RenderBench.exe", model.BundleEvents, StringComparison.Ordinal);
            vm.Navigate(AppPage.History);
            vm.Navigate(AppPage.Export);
            await CheckReset();
            detail.SelectedIndex = 1;
            vm.SetResult(SyntheticResults.Create(1));
            await CheckReset();

            async Task CheckReset()
            {
                await window.ExportReady;
                Assert.Equal(0, detail.SelectedIndex);
                Assert.Equal(vm.Text.Get("ShareMinNotice"), model.PrivacyNotice);
                Assert.Contains("FaultWitness.Summary.v1", model.BundleEvents, StringComparison.Ordinal);
                Assert.DoesNotContain(".exe", model.Preview, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(".exe", model.BundleEvents, StringComparison.OrdinalIgnoreCase);
                await window.CopySupportAsync();
                Assert.Equal(model.Preview, await window.Clipboard!.TryGetTextAsync());
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task HistoryCopyContainsOnlyAggregates()
    {
        var scan = StoredHistory();
        var entry = scan.Incidents[0] with { Signature = "CANARY", SummaryJson = """{"Name":"CANARY"}""" };
        var service = new TestServices { History = [scan with { RulesVersion = "CANARY", Incidents =
            [entry, entry with { Category = "CANARY", Severity = "CANARY" }] }] };
        var window = Open(service);
        try
        {
            var vm = window.ViewModel;
            await vm.RefreshHistoryAsync();
            vm.Navigate(AppPage.History);
            var page = Current<HistoryView>(window);
            Click(page.FindControl<Button>("CopyHistory")!);
            await WaitFor(() => vm.StatusKey == "SummaryCopied");
            var payload = await window.Clipboard!.TryGetTextAsync();
            Assert.Contains(vm.Text.Get("CategoryGraphics"), payload, StringComparison.Ordinal);
            Assert.DoesNotContain("2026", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("CANARY", payload, StringComparison.OrdinalIgnoreCase);
        }
        finally { window.Close(); }
    }
}
