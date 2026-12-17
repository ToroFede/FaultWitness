using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using FaultWitness.Core;

namespace FaultWitness.App;

public sealed partial class MainWindow
{
    private AppPage toolsOrigin;
    private Control? toolReturn;
    private bool ToolsVisible => this.FindControl<Grid>("ToolPanel")!.IsVisible;

    private void CloseTools(bool restoreFocus)
    {
        this.FindControl<Grid>("ToolPanel")!.IsVisible = false;
        pageHost.IsVisible = true;
        if (restoreFocus && toolReturn?.Focus() != true) this.FindControl<Button>("FindTool")!.Focus();
        toolReturn = null;
    }

    private void ToggleTools(object? sender, RoutedEventArgs args)
    {
        if (ToolsVisible) { CloseTools(true); return; }
        if (ViewModel.IsBusy) return;
        toolsOrigin = ViewModel.Page;
        toolReturn = FocusManager?.GetFocusedElement() as Control;
        StopTrace();
        var panel = this.FindControl<StackPanel>("ToolChoices")!;
        panel.Children.Clear();
        var query = this.FindControl<TextBox>("ToolQuery")!;
        query.PlaceholderText = T("GuideOpenTools");
        AutomationProperties.SetName(query, T("GuideOpenTools"));
        this.FindControl<TextBlock>("ExitToolsLabel")!.Text = T("Back");
        AutomationProperties.SetName(this.FindControl<Button>("ExitTools")!, T("Back"));
        this.FindControl<TextBlock>("NoTools")!.Text = T("GuideNoTool");

        void Add(string name, string help, Action run, string? hint = null)
        {
            var title = T(name);
            var description = hint ?? T(help);
            var row = new Button
            {
                Name = "Tool" + name, Classes = { "secondary-action" },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(16, 9), Content = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Classes = { "metadata" }, Text = description, TextWrapping = TextWrapping.Wrap }
                    }
                }
            };
            AutomationProperties.SetName(row, title + ". " + description);
            row.Click += (_, _) =>
            {
                CloseTools(false);
                run();
            };
            panel.Children.Add(row);
        }
        var imported = ViewModel.IsImported;
        Add(imported ? "SearchReport" : "FindProblem", "AnalyzeCrashFreeze", OpenSearch);
        if (!imported && ViewModel.FollowUp.Current is { } current)
            Add("GuideResume", "TrackTitle", () => { ViewModel.Navigate(AppPage.Home); OpenFollowUp(null); },
                current.AppName + "   ·   " + T("Track" + FollowUpEvaluator.Evaluate(current).Status));
        else if (!imported) Add("GuideVerify", "GuideNewCheck", OpenCheckPicker);
        Add("AnalyzeFiles", "ImportHelp", () => ViewModel.OpenAnalyze(AnalysisMode.Files));
        if (ViewModel.HasAnalysis)
        {
            Add("Export", "ExportHelp", () => ViewModel.Navigate(AppPage.Export));
            Add("Incidents", "SearchHint", () => ViewModel.Navigate(AppPage.Incidents));
            Add("Health", "GuideTimeline", () => ViewModel.Navigate(AppPage.Health));
        }
        Add("History", "GuideHistory", () => _ = RunGuardedAsync(OpenSavedAsync));
        Add("Analyze", "AnalyzeRecent", () => ViewModel.OpenAnalyze(AnalysisMode.Recent));
        Add("System", "GuideHardware", () => { ViewModel.Navigate(AppPage.System); systemView?.OpenInformation(); });
        Add("GuidePrograms", "GuideApps", () => { ViewModel.Navigate(AppPage.System); systemView?.OpenPrograms(); });
        Add("Readiness", "GuideSources", () => ViewModel.Navigate(AppPage.Readiness));
        if (ViewModel.Capture is not null) Add("CaptureTitle", "CaptureHelp", () => ViewModel.Navigate(AppPage.Capture));
        Add("Storage", "GuideDisk", () => ViewModel.Navigate(AppPage.Storage));
        Add("Maintenance", "GuideUndo", () => ViewModel.Navigate(AppPage.Maintenance));
        Add("Settings", "GuidePreferences", () => ViewModel.Navigate(AppPage.Settings));
        query.Text = string.Empty;
        UpdateTools();
        pageHost.IsVisible = false;
        this.FindControl<Grid>("ToolPanel")!.IsVisible = true;
        query.Focus();
    }

    private async Task OpenSavedAsync()
    {
        ViewModel.Navigate(AppPage.History);
        await ViewModel.RefreshHistoryAsync().ConfigureAwait(true);
    }

    private void OpenCheckPicker()
    {
        var now = DateTimeOffset.UtcNow;
        var eligible = ViewModel.AllRows.Where(row =>
            FollowUpCase.Start(row.Incident, ViewModel.IsImported, now) != null)
            .Select(row => row.Incident.Id).ToHashSet();
        if (eligible.Count == 1 && ViewModel.Page == AppPage.Home &&
            homePresentation is { CanBeginTrial: true, TrialCandidate: { } single } &&
            eligible.Contains(single.Incident.Id))
        {
            OpenFollowUp(single.Incident);
            return;
        }
        if (eligible.Count == 0)
        {
            OpenSearch();
            return;
        }
        ViewModel.SetFilter(new(Occurrences: eligible));
        ViewModel.Navigate(AppPage.Incidents);
    }

    private void FilterTools(object? sender, TextChangedEventArgs args)
    {
        if (ToolsVisible) UpdateTools();
    }

    private void UpdateTools()
    {
        var words = (this.FindControl<TextBox>("ToolQuery")!.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = false;
        foreach (var row in this.FindControl<StackPanel>("ToolChoices")!.Children)
        {
            var text = (AutomationProperties.GetName(row) ?? "") + " " + (row.Name switch
            {
                "ToolSystem" => T("FindDevices"),
                "ToolFindProblem" or "ToolSearchReport" => T("FindSymptoms"),
                "ToolGuideVerify" or "ToolGuideResume" => T("FindTrial"),
                _ => ""
            });
            row.IsVisible = words.All(word => text.Contains(word, StringComparison.CurrentCultureIgnoreCase));
            found |= row.IsVisible;
        }
        this.FindControl<TextBlock>("NoTools")!.IsVisible = !found;
        this.FindControl<ScrollViewer>("ToolScroll")!.Offset = default;
    }
}
