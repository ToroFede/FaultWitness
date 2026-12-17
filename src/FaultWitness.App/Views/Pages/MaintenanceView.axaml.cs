using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using FaultWitness.App.Presentation;
using FaultWitness.Platform.Disk;

namespace FaultWitness.App.Views.Pages;

public sealed partial class MaintenanceView : UserControl
{
    private DiskPresentation labels = null!;
    private string? directory;
    private SettingsMaintenance? candidate;
    private IReadOnlyList<MaintenanceRecord> journal = [];
    private int revision;

    public MaintenanceView()
    {
        InitializeComponent();
        DetachedFromVisualTree += (_, _) => InvalidatePreview();
    }

    public void Refresh(MainViewModel source)
    {
        if (labels?.Culture == source.Text.Culture && directory == source.DataDirectory) return;
        if (directory != source.DataDirectory) journal = [];
        DataContext = labels = new(source.Text.Culture);
        directory = source.DataDirectory;
        ReadOnly.IsVisible = !SettingsMaintenance.CanRename;
        MoveHelp.IsVisible = SettingsMaintenance.CanRename;
        InvalidatePreview();
        RenderJournal();
    }

    private void InvalidatePreview()
    {
        revision++;
        candidate = null;
        Status.Text = null;
        FootprintResults.IsVisible = false;
        ProfileCategories.ItemsSource = null;
        ReviewButton.IsEnabled = false;
        Selected.IsChecked = false;
        Candidate.IsVisible = Confirmation.IsVisible = false;
        PreviewButton.IsEnabled = true;
        PreviewButton.Classes.Set("primary-action", true);
        PreviewButton.Classes.Set("secondary-action", false);
    }

    private static bool ValidSettings(byte[] bytes)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<UserSettings>(bytes);
            return settings is not null && bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(settings));
        }
        catch (JsonException) { return false; }
    }

    private async void Preview(object? sender, RoutedEventArgs args)
    {
        InvalidatePreview();
        var current = revision;
        var path = directory;
        PreviewButton.IsEnabled = false;
        IReadOnlyList<ProfileSize> sizes = [];
        var summary = path is null ? null : await Task.Run(() => ProfileFootprint.Inspect(path, out sizes));
        var found = path is null ? null : await Task.Run(() => SettingsMaintenance.Preview(path, ValidSettings));
        var entries = path is null ? [] : await Task.Run(() => MaintenanceJournal.Read(path));
        if (current != revision) return;
        journal = entries;
        RenderJournal();
        PreviewButton.IsEnabled = true;
        if (summary is not null)
        {
            FootprintResults.IsVisible = true;
            HistorySize.Text = summary.HistoryBytes is { } size ? labels.Size(size) : "—";
            ProfileCategories.ItemsSource = labels.ProfileRows(sizes).ToArray();
            OtherSize.Text = sizes.Any(item => item.Category == ProfileCategory.OlderCopies)
                ? $"{summary.OldTemporaryCopies.ToString("N0", labels.Culture)}  ·  {labels.Size(summary.OldTemporaryBytes)}"
                : "—";
            PartialCounts.IsVisible = summary.Partial;
        }
        candidate = found;
        if (found is null)
        {
            Status.Text = labels["Empty"];
            return;
        }
        Candidate.IsVisible = true;
        Proposal.Text = $"{found.Name}\n→  {found.Destination}";
        Estimate.Text = $"{labels["Logical"]} {labels.Size(found.Size)}   ·   {labels["Freed"]} 0 B";
        Selected.IsVisible = ReviewButton.IsVisible = SettingsMaintenance.CanRename;
        ReviewButton.IsEnabled = false;
        ActionText.Text = labels[found.Restore ? "Undo" : "Park"];
    }

    private void UpdateSelection(object? sender, RoutedEventArgs args)
    {
        if (candidate is null) return;
        ReviewButton.IsVisible = SettingsMaintenance.CanRename;
        ReviewButton.IsEnabled = Selected.IsChecked == true;
        Confirmation.IsVisible = false;
        PreviewButton.Classes.Set("primary-action", !ReviewButton.IsEnabled);
        PreviewButton.Classes.Set("secondary-action", ReviewButton.IsEnabled);
        ReviewButton.Classes.Set("primary-action", ReviewButton.IsEnabled);
        ReviewButton.Classes.Set("secondary-action", !ReviewButton.IsEnabled);
    }

    private void Review(object? sender, RoutedEventArgs args)
    {
        Confirmation.IsVisible = candidate is not null && Selected.IsChecked == true;
        ReviewButton.Classes.Set("primary-action", false);
        ReviewButton.Classes.Set("secondary-action", true);
        if (Confirmation.IsVisible)
        {
            ReviewButton.IsVisible = false;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!Confirmation.IsEffectivelyVisible) return;
                DeclineButton.Focus();
                Confirmation.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
    }

    private void Cancel(object? sender, RoutedEventArgs args) => Selected.IsChecked = false;

    private async void Confirm(object? sender, RoutedEventArgs args)
    {
        if (candidate is not { } item || !Confirmation.IsVisible || Selected.IsChecked != true) return;
        InvalidatePreview();
        var current = revision;
        var path = directory;
        PreviewButton.IsEnabled = false;
        var success = await Task.Run(item.TryApply);
        var entries = path is null ? [] : await Task.Run(() => MaintenanceJournal.Read(path));
        if (directory != path) return;
        journal = entries;
        RenderJournal();
        if (current != revision) return;
        PreviewButton.IsEnabled = true;
        Status.Text = labels[success ? "Done" : "Blocked"];
    }

    private void RenderJournal()
    {
        JournalRegion.IsVisible = journal.Count != 0;
        Journal.ItemsSource = journal.Take(50).Select(entry => new MaintenanceJournalRow(
            entry.Time.ToLocalTime().ToString("G", labels.Culture) + " UTC" + entry.Time.ToLocalTime().ToString("zzz", labels.Culture),
            labels[entry.Restore ? "Undo" : "Park"],
            entry.Outcome == MaintenanceOutcome.Pending ? labels["Pending"] :
            $"{labels[entry.Outcome == MaintenanceOutcome.Completed ? "Done" : "Blocked"]}   ·   {labels["Moved"]} {labels.Size(entry.Outcome == MaintenanceOutcome.Completed ? entry.Bytes : 0)}   ·   {labels["Freed"]} 0 B")).ToArray();
    }
}
