using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;

namespace FaultWitness.App.Views.Pages;

public sealed partial class HealthView : UserControl
{
    private bool refreshing;
    private bool suppressExpansionSelection;
    private string layoutClass = "large";
    private Guid? restoreFocusIncidentId;
    private HealthPresentation? presentation;
    public event Action<HealthGroupPresentation>? GroupRequested;
    public event Action<Control?>? RegionChanged;
    public event Action<int?, int>? IntervalChanged;
    public event Action<IncidentRow>? IncidentRequested;
    public event Action<IReadOnlyList<Guid>>? ViewIncidentsRequested;

    public HealthView()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<ListBox>("HealthGroupList") is { } groupList)
            groupList.LayoutUpdated += (_, _) => SynchronizeHeaderScrollbarGutter();
    }

    public void Refresh(HealthPresentation nextPresentation, string layout)
    {
        refreshing = true;
        try
        {
            presentation = nextPresentation;
            layoutClass = layout;
            presentation.SetCompactLayout(layoutClass != "large");
            if (!ReferenceEquals(DataContext, presentation)) DataContext = presentation;
            presentation.Refresh();
            var list = this.FindControl<ListBox>("HealthGroupList");
            if (list is not null) list.SelectedItem = presentation.SelectedGroup;
            ApplyLayout();
        }
        finally { refreshing = false; }

        if (restoreFocusIncidentId is { } incidentId)
        {
            restoreFocusIncidentId = null;
            Dispatcher.UIThread.Post(() => RestoreOccurrenceFocus(incidentId));
        }
    }

    public void SetLayout(string layout)
    {
        layoutClass = layout;
        presentation?.SetCompactLayout(layoutClass != "large");
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        var columns = this.FindControl<Grid>("HealthColumns");
        if (columns is null) return;
        var compact = layoutClass != "large";
        columns.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "3*,2*");
        columns.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "*");
        var inspectorColumn = this.FindControl<StackPanel>("HealthInspectorColumn");
        if (inspectorColumn is not null)
        {
            Grid.SetColumn(inspectorColumn, compact ? 0 : 1);
            Grid.SetRow(inspectorColumn, compact ? 1 : 0);
            inspectorColumn.Margin = compact ? new Avalonia.Thickness(0, 8, 0, 0) : new Avalonia.Thickness(0);
        }
        var headers = this.FindControl<Border>("HealthColumnHeaders");
        if (headers is not null) headers.IsVisible = !compact;
        SynchronizeHeaderScrollbarGutter();
    }

    private void SynchronizeHeaderScrollbarGutter()
    {
        var list = this.FindControl<ListBox>("HealthGroupList");
        var headers = this.FindControl<Border>("HealthColumnHeaders");
        if (list is null || headers is null) return;
        var scrollbar = list.GetVisualDescendants().OfType<ScrollBar>()
            .FirstOrDefault(item => item.Orientation == Orientation.Vertical && item.IsVisible);
        var gutter = scrollbar?.Bounds.Width ?? 0;
        var listPadding = new Avalonia.Thickness(0, 0, gutter, 0);
        if (list.Padding != listPadding) list.Padding = listPadding;
        var right = 1 + gutter;
        var padding = new Avalonia.Thickness(1, 7, right, 7);
        if (headers.Padding != padding) headers.Padding = padding;
    }

    private void GroupSelected(object? sender, SelectionChangedEventArgs args)
    {
        if (refreshing || sender is not ListBox list) return;
        if (suppressExpansionSelection)
        {
            refreshing = true;
            list.SelectedItem = presentation?.SelectedGroup;
            refreshing = false;
            return;
        }
        if (list.SelectedItem is HealthGroupPresentation group) GroupRequested?.Invoke(group);
    }

    private void SelectGroupFromRow(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: HealthGroupPresentation group }) return;
        var list = this.FindControl<ListBox>("HealthGroupList");
        refreshing = true;
        if (list is not null) list.SelectedItem = group;
        refreshing = false;
        GroupRequested?.Invoke(group);
    }

    private void ExpansionPointerPressed(object? sender, PointerPressedEventArgs args) => suppressExpansionSelection = true;

    private void ExpansionPointerReleased(object? sender, PointerReleasedEventArgs args) =>
        Dispatcher.UIThread.Post(() => suppressExpansionSelection = false);

    private void ExpansionCaptureLost(object? sender, PointerCaptureLostEventArgs args) => suppressExpansionSelection = false;

    private void ExpansionLostFocus(object? sender, RoutedEventArgs args) => suppressExpansionSelection = false;

    private void ExpansionKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key is Key.Space or Key.Enter) suppressExpansionSelection = true;
    }

    private void ExpansionKeyUp(object? sender, KeyEventArgs args)
    {
        if (args.Key is Key.Space or Key.Enter) suppressExpansionSelection = false;
    }

    private void ExpansionClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is ToggleButton { DataContext: HealthGroupPresentation group } button)
        {
            presentation?.SetExpanded(button.IsChecked == true ? group.Key : null);
            if (button.IsChecked == true) RegionChanged?.Invoke(button.FindAncestorOfType<ListBoxItem>());
        }
        Dispatcher.UIThread.Post(() => suppressExpansionSelection = false);
    }

    private void IncidentSelected(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: IncidentRow row })
        {
            restoreFocusIncidentId = row.Incident.Id;
            IncidentRequested?.Invoke(row);
        }
    }

    private void RestoreOccurrenceFocus(Guid incidentId)
    {
        UpdateLayout();
        var occurrence = this.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
            button.DataContext is IncidentRow row && row.Incident.Id == incidentId);
        if (occurrence?.Focus() != true) this.FindControl<ListBox>("HealthGroupList")?.Focus();
    }

    private void ViewIncidents(object? sender, RoutedEventArgs args)
    {
        if (DataContext is HealthPresentation { SelectedGroup: { } group })
            ViewIncidentsRequested?.Invoke(group.Occurrences.Select(row => row.Incident.Id).ToArray());
    }

    private void TrendBucketSelected(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: HealthTrendBucketPresentation bucket })
        {
            var previous = presentation?.SelectedTrendBucket?.Index;
            if (previous == bucket.Index) return;
            presentation?.SelectTrendBucket(bucket.Index);
            IntervalChanged?.Invoke(previous, bucket.Index);
            RegionChanged?.Invoke(this.FindControl<Border>("HealthTrendInspector"));
        }
    }

    private void ViewTrendIncidents(object? sender, RoutedEventArgs args)
    {
        if (DataContext is HealthPresentation { SelectedTrendIncidentIds.Count: > 0 } current)
            ViewIncidentsRequested?.Invoke(current.SelectedTrendIncidentIds);
    }
}
