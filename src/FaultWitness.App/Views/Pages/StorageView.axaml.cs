using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FaultWitness.App.Presentation;
using FaultWitness.Platform.Disk;

namespace FaultWitness.App.Views.Pages;

public sealed partial class StorageView : UserControl
{
    private DiskPresentation labels = null!;
    private string? folder;
    private CancellationTokenSource? operation;
    private int revision;

    public StorageView()
    {
        InitializeComponent();
        DetachedFromVisualTree += (_, _) => Reset();
    }

    private bool pairedChoices;

    private void LayoutChoices(object? sender, SizeChangedEventArgs args)
    {
        var paired = args.NewSize.Width >= 860;
        if (pairedChoices == paired) return;
        pairedChoices = paired;
        StorageChoices.ColumnDefinitions = new ColumnDefinitions(paired ? "3*,2*" : "*");
        StorageChoices.RowDefinitions = new RowDefinitions(paired ? "Auto" : "Auto,Auto");
        Grid.SetColumn(VolumeCard, paired ? 1 : 0);
        Grid.SetRow(VolumeCard, paired ? 0 : 1);
    }

    public void Refresh(MainViewModel source)
    {
        if (labels?.Culture == source.Text.Culture) return;
        Reset();
        DataContext = labels = new(source.Text.Culture);
    }

    private void Reset()
    {
        revision++;
        operation?.Cancel();
        operation = null;
        folder = Exclusions.Text = PathLabel.Text = null;
        PathLabel.IsVisible = false;
        ToolTip.SetTip(PathLabel, null);
        VolumeList.ItemsSource = null;
        VolumeButton.IsEnabled = true;
        Running(false);
        ClearResults();
    }

    private void ClearResults()
    {
        Results.IsVisible = CountPanel.IsVisible = false;
        Groups.ItemsSource = Origins.ItemsSource = null;
        Status.Text = SizeLabel.Text = CountLabel.Text = null;
    }

    private async void Volumes(object? sender, RoutedEventArgs args)
    {
        var current = revision;
        VolumeButton.IsEnabled = false;
        IReadOnlyList<LocalVolume> drives;
        try { drives = await Task.Run(StorageSurvey.Volumes); }
        catch (Exception error) when (Unavailable(error)) { drives = []; }
        if (current != revision) return;
        VolumeButton.IsEnabled = true;
        VolumeList.ItemsSource = drives.Count == 0 ? new[] { new DiskRow("", labels["Error"]) }
            : drives.Select(v => new DiskRow(DiskPresentation.DisplayPath(v.Root),
                $"{labels["Free"]} {labels.Size(v.Available)} / {labels.Size(v.Total)}")).ToArray();
    }

    private async void Pick(object? sender, RoutedEventArgs args)
    {
        var current = revision;
        try
        {
            var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (provider?.CanPickFolder != true) throw new NotSupportedException();
            var selection = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = labels["Pick"] });
            using var selected = selection.Count > 0 ? selection[0] : null;
            if (current != revision || selected is null) return;
            SelectFolder(selected.TryGetLocalPath() ?? throw new NotSupportedException());
        }
        catch (Exception error) when (Unavailable(error))
        {
            if (current == revision) { CountPanel.IsVisible = true; Status.Text = labels["Error"]; }
        }
    }

    public void SelectFolder(string path)
    {
        if (operation is not null || !Path.IsPathFullyQualified(path)) return;
        ClearResults();
        folder = path;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        PathLabel.Text = DiskPresentation.DisplayPath(name.Length == 0 ? folder : name);
        ToolTip.SetTip(PathLabel, DiskPresentation.DisplayPath(folder));
        PathLabel.IsVisible = true;
        Running(false);
        StartButton.Focus();
    }

    private static bool Unavailable(Exception error) =>
        error is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException;

    private void Running(bool value)
    {
        Scope.IsEnabled = !value;
        StartButton.IsVisible = folder is not null && !value;
        PickButton.Classes.Set("primary-action", folder is null);
        PickButton.Classes.Set("secondary-action", folder is not null);
        StartButton.IsEnabled = folder is not null && !value;
        StopButton.IsVisible = value;
    }

    private void ShowCounts(SurveyProgress count)
    {
        SizeLabel.Text = labels.Sizes(count.Logical, count.Allocated);
        CountLabel.Text = labels.Counts(count);
    }

    private async void Start(object? sender, RoutedEventArgs args)
    {
        if (folder is not { } path || operation is not null) return;
        using var source = new CancellationTokenSource();
        operation = source;
        var scope = (Exclusions.Text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        ClearResults();
        CountPanel.IsVisible = true;
        Status.Text = labels["Busy"];
        Running(true);
        var progress = new Progress<SurveyProgress>(value => { if (operation == source) ShowCounts(value); });
        try
        {
            var result = await Task.Run(() => StorageSurvey.Measure(path, scope, progress, source.Token));
            if (operation != source) return;
            ShowCounts(result.Totals);
            Status.Text = labels[result.Cancelled ? "Cancelled" : result.Limited ? "Limit" :
                result.Totals.Skipped > 0 ? "Partial" : "Done"];
            Results.IsVisible = result.Items.Count > 0;
            Groups.ItemsSource = labels.Groups(result).ToArray();
            Groups.SelectedIndex = result.Items.Count == 0 ? -1 : 0;
        }
        catch (Exception error) when (Unavailable(error))
        {
            if (operation == source) Status.Text = labels["Error"];
        }
        finally
        {
            if (operation == source)
            {
                operation = null;
                Running(false);
            }
        }
    }

    private void Stop(object? sender, RoutedEventArgs args) => operation?.Cancel();

    private void ChooseGroup(object? sender, SelectionChangedEventArgs args) =>
        Origins.ItemsSource = (Groups.SelectedItem as DiskGroup)?.Rows;
}
