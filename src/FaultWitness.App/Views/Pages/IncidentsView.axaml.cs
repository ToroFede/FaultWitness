using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using FaultWitness.App.Presentation;
using FaultWitness.Core;

namespace FaultWitness.App.Views.Pages;

public sealed partial class IncidentsView : UserControl
{
    private static readonly string[] FilterFieldNames = ["PriorityFilterField", "CategoryFilterField", "StrengthFilterField", "SearchFilterField"];
    private bool synchronizing;
    private int filterColumns;
    public event Action<IncidentFilter>? FilterRequested;
    public event Action? ResetRequested;
    public event Action<IncidentRow>? IncidentRequested;

    public IncidentsView()
    {
        InitializeComponent();
        IncidentList.AddHandler(KeyDownEvent, (_, args) =>
            SetPagingCache(args.KeyModifiers == KeyModifiers.None && args.Key is Key.PageDown or Key.PageUp), RoutingStrategies.Tunnel);
        IncidentList.AddHandler(PointerWheelChangedEvent, (_, _) => SetPagingCache(false), RoutingStrategies.Tunnel);
        IncidentList.AddHandler(PointerPressedEvent, (_, _) => SetPagingCache(false), RoutingStrategies.Tunnel);
        IncidentList.DetachedFromVisualTree += (_, _) => SetPagingCache(false);
    }

    // Keep an adjacent viewport while paging so reversing direction can reuse its rows.
    // Drop it for other input and filter changes to keep distant jumps inexpensive.
    private void SetPagingCache(bool paging)
    {
        if (IncidentList.ItemsPanelRoot is VirtualizingStackPanel panel)
            panel.CacheLength = paging ? 1 : 0;
    }

    private void ViewportChanged(object? sender, SizeChangedEventArgs args)
    {
        // Keep the virtualizer in a bounded viewport. The outer scroll viewer
        // still makes the filters accessible when a compact window runs out of room.
        var room = IncidentScroll.Bounds.Height - IncidentScope.Bounds.Height - IncidentPageContent.Spacing;
        var limit = Math.Max(IncidentList.MinHeight, Math.Floor(room));
        if (IncidentList.MaxHeight != limit) IncidentList.MaxHeight = limit;
    }

    private void FiltersSizeChanged(object? sender, SizeChangedEventArgs args) => ArrangeFilters(args.NewSize.Width);

    private void ArrangeFilters(double availableWidth)
    {
        if (availableWidth <= 0 || !double.IsFinite(availableWidth)) return;

        var columns = availableWidth >= 920 ? 3 : availableWidth >= 680 ? 2 : 1;
        if (columns == filterColumns) return;

        var grid = this.FindControl<Grid>("IncidentFilters")!;
        grid.ColumnDefinitions.Clear();
        for (var index = 0; index < columns; index++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        var fields = FilterFieldNames.Select(name => this.FindControl<StackPanel>(name)!).ToArray();
        var rows = (fields.Length + columns - 1) / columns;
        grid.RowDefinitions.Clear();
        for (var index = 0; index < rows; index++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (var index = 0; index < fields.Length; index++)
        {
            var row = index / columns;
            var column = index % columns;
            Grid.SetRow(fields[index], row);
            Grid.SetColumn(fields[index], column);
            Grid.SetColumnSpan(fields[index], columns == 3 && index == fields.Length - 1 ? columns : 1);
        }

        filterColumns = columns;
    }

    public void Refresh(IncidentListPresentation presentation)
    {
        SetPagingCache(false);
        synchronizing = true;
        if (!ReferenceEquals(DataContext, presentation)) DataContext = presentation;
        presentation.Refresh();
        SetIndex("PriorityFilter", presentation.PriorityIndex);
        SetIndex("CategoryFilter", presentation.CategoryIndex);
        SetIndex("StrengthFilter", presentation.StrengthIndex);
        var search = this.FindControl<TextBox>("IncidentSearch")!;
        if (search.Text != presentation.SearchText) search.Text = presentation.SearchText;
        var from = this.FindControl<DatePicker>("FilterFrom")!;
        if (from.SelectedDate != presentation.FromDate) from.SelectedDate = presentation.FromDate;
        var to = this.FindControl<DatePicker>("FilterTo")!;
        if (to.SelectedDate != presentation.ToDate) to.SelectedDate = presentation.ToDate;
        synchronizing = false;
    }

    private void SetIndex(string name, int index)
    {
        var combo = this.FindControl<ComboBox>(name)!;
        if (combo.SelectedIndex != index) combo.SelectedIndex = index;
    }

    private void PriorityChanged(object? sender, SelectionChangedEventArgs args) => ApplyFilter();
    private void CategoryChanged(object? sender, SelectionChangedEventArgs args) => ApplyFilter();
    private void StrengthChanged(object? sender, SelectionChangedEventArgs args) => ApplyFilter();
    private void SearchChanged(object? sender, TextChangedEventArgs args) => ApplyFilter();
    private void FilterDateChanged(object? sender, DatePickerSelectedValueChangedEventArgs args) => ApplyFilter();

    private void ApplyFilter()
    {
        if (synchronizing || DataContext is not IncidentListPresentation presentation) return;
        var previous = presentation.Filter;
        var priority = this.FindControl<ComboBox>("PriorityFilter")!;
        var category = this.FindControl<ComboBox>("CategoryFilter")!;
        var strength = this.FindControl<ComboBox>("StrengthFilter")!;
        var search = this.FindControl<TextBox>("IncidentSearch")!;
        var from = this.FindControl<DatePicker>("FilterFrom")!;
        var to = this.FindControl<DatePicker>("FilterTo")!;
        // An unrelated edit must preserve the exact UTC range and the selected
        // occurrence set, including the two instances of a repeated local hour.
        var filter = new IncidentFilter(
            Priority: priority.SelectedIndex == 3 ? null : priority.SelectedIndex >= 0 ? (AttentionLevel)priority.SelectedIndex : null,
            Category: category.SelectedIndex <= 0 ? null : (IncidentCategory)(category.SelectedIndex - 1),
            Strength: strength.SelectedIndex <= 0 ? null : (EvidenceStrength)(strength.SelectedIndex - 1),
            Search: search.Text ?? string.Empty,
            From: from.SelectedDate?.Date == presentation.FromDate?.Date ? previous.From :
                from.SelectedDate is { } fromDate ? DateTimeInput.Combine(fromDate, TimeSpan.Zero).ToUniversalTime() : null,
            To: to.SelectedDate?.Date == presentation.ToDate?.Date ? previous.To :
                to.SelectedDate is { } toDate ? DateTimeInput.Combine(toDate, TimeSpan.FromDays(1) - TimeSpan.FromTicks(1)).ToUniversalTime() : null,
            Occurrences: previous.Occurrences);
        if (filter != previous) FilterRequested?.Invoke(filter);
    }

    private void Reset(object? sender, RoutedEventArgs args) => ResetRequested?.Invoke();

    private static void IncidentContainerPrepared(object? sender, ContainerPreparedEventArgs args)
    {
        if (sender is ListBox list && list.Items[args.Index] is IncidentRow row)
            AutomationProperties.SetName(args.Container, row.AccessibleName);
    }

    private void IncidentSelected(object? sender, SelectionChangedEventArgs args)
    {
        if (!synchronizing && sender is ListBox { SelectedItem: IncidentRow row }) IncidentRequested?.Invoke(row);
    }
}
