using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using FaultWitness.App.Presentation;
using FaultWitness.Core;
using FaultWitness.App;

namespace FaultWitness.App.Views.Pages;

public sealed partial class HomeView : UserControl
{
    private bool refreshing;
    private (string Layout, bool Welcome, bool Guided)? appliedLayout;
    private string layoutClass = "large";
    public event Action? RecentAnalysisRequested;
    public event Action? DashboardAnalysisRequested;
    public event Action<AnalysisMode>? AnalysisModeRequested;
    public event Action<AttentionLevel>? PriorityRequested;
    public event Action<DashboardMode>? DashboardModeRequested;
    public event Action<int>? DashboardRangeRequested;
    public event Action<IncidentCategory?>? CategoryFilterRequested;
    public event Action<AttentionLevel?>? PriorityFilterRequested;
    public event Action<int>? TrendBucketSelectionRequested;
    public event Action<IReadOnlyList<Guid>>? DashboardBucketIncidentsRequested;
    public event Action? HealthRequested;
    public event Action? ViewAllRequested;
    public event Action? ClearFiltersRequested;
    public event Action? HistoryRequested;
    public event Action? ExportRequested;
    public event Action<IncidentRow>? IncidentRequested;

    public HomeView() => AvaloniaXamlLoader.Load(this);

    public void Refresh(HomePresentation presentation, string layoutClass)
    {
        refreshing = true;
        if (!ReferenceEquals(DataContext, presentation)) DataContext = presentation;
        presentation.Refresh();
        SetLayout(layoutClass);
        this.FindControl<Button>("DashboardEssential")!.Classes.Set("selected", presentation.IsEssential);
        this.FindControl<Button>("DashboardAdvanced")!.Classes.Set("selected", presentation.IsAdvanced);
        this.FindControl<Button>("Range24Hours")!.Classes.Set("selected", presentation.RangeDays == 1);
        this.FindControl<Button>("Range7Days")!.Classes.Set("selected", presentation.RangeDays == 7);
        this.FindControl<Button>("Range30Days")!.Classes.Set("selected", presentation.RangeDays == 30);
        this.FindControl<Button>("Range90Days")!.Classes.Set("selected", presentation.RangeDays == 90);
        Avalonia.Automation.AutomationProperties.SetHelpText(this.FindControl<Button>("DashboardEssential")!, presentation.IsEssential ? presentation.Text["DashboardSelectionCurrent"] : string.Empty);
        Avalonia.Automation.AutomationProperties.SetHelpText(this.FindControl<Button>("DashboardAdvanced")!, presentation.IsAdvanced ? presentation.Text["DashboardSelectionCurrent"] : string.Empty);
        foreach (var (name, days) in new[] { ("Range24Hours", 1), ("Range7Days", 7), ("Range30Days", 30), ("Range90Days", 90) })
            Avalonia.Automation.AutomationProperties.SetHelpText(this.FindControl<Button>(name)!, presentation.RangeDays == days ? presentation.Text["DashboardSelectionCurrent"] : string.Empty);
        refreshing = false;
    }

    public void SetLayout(string layoutClass)
    {
        this.layoutClass = layoutClass;
        ApplySummaryLayout();
        var welcome = DataContext is HomePresentation { IsNoAnalysis: true };
        var guided = DataContext is HomePresentation { IsEssential: true };
        if (appliedLayout == (layoutClass, welcome, guided)) return;
        appliedLayout = (layoutClass, welcome, guided);
        var wide = layoutClass == "large";
        var narrow = layoutClass == "small";
        var panel = this.FindControl<Grid>("WelcomePanel")!;
        var hero = this.FindControl<Border>("HomeNoAnalysis")!;
        var columnsBelow = this.FindControl<Grid>("PathColumns")!;
        var files = this.FindControl<Border>("ImportStartCard")!;
        var actions = this.FindControl<Grid>("HomeSecondaryActions")!;
        actions.RowSpacing = welcome ? 18 : 0;
        Grid.SetColumnSpan(hero, welcome || narrow ? 2 : 1);
        Grid.SetColumn(columnsBelow, welcome || narrow ? 0 : 1);
        Grid.SetRow(columnsBelow, welcome ? 2 : narrow ? 1 : 0);
        Grid.SetColumnSpan(columnsBelow, welcome || narrow ? 2 : 1);
        panel.MinHeight = !welcome ? 0 : wide ? 330 : 270;
        panel.ColumnDefinitions = new ColumnDefinitions(wide && welcome ? "6*,5*" : "*,0");
        this.FindControl<Viewbox>("WelcomeSymbol")!.IsVisible = wide && welcome;
        this.FindControl<StackPanel>("WelcomeCopy")!.Margin = !welcome ? new Thickness(0) : wide ? new Thickness(40, 36, 8, 36) : new Thickness(24);
        this.FindControl<TextBlock>("WelcomeHeading")!.FontSize = wide ? 38 : 30;
        var around = this.FindControl<Button>("StartAroundFlow")!;
        around.Margin = welcome ? new Thickness(0, 10, 0, 0) : new Thickness(0);
        around.Classes.Set("welcome-action", welcome);
        around.Classes.Set("primary-action", welcome);
        around.Classes.Set("secondary-action", !welcome);
        around.Padding = welcome ? new Thickness(20, 12) : new Thickness(12, 8);
        columnsBelow.ColumnDefinitions = new ColumnDefinitions(narrow ? "*,0" : welcome ? "*,*" : "*,Auto");
        columnsBelow.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto,0");
        Grid.SetColumn(files, narrow ? 0 : 1);
        Grid.SetRow(files, narrow ? 1 : 0);
        foreach (var target in new[] { files, this.FindControl<Border>("RecentStartCard")! })
        {
            target.Padding = new Thickness(welcome ? 24 : 0);
            target.BorderThickness = new Thickness(welcome ? 1 : 0);
            ((Grid)target.Child!).RowSpacing = welcome ? 12 : 0;
        }
        hero.Classes.Set("inline-action", !welcome);
        var header = this.FindControl<Grid>("HomeHeader")!;
        var headerControls = this.FindControl<WrapPanel>("HeaderControls")!;
        var ranges = this.FindControl<Grid>("DashboardRanges")!;
        var choices = this.FindControl<WrapPanel>("DashboardRangeChoices")!;
        var isNarrow = layoutClass == "small";
        header.ColumnDefinitions = new ColumnDefinitions(isNarrow ? "*" : "*,Auto");
        header.RowDefinitions = new RowDefinitions(isNarrow ? "Auto,Auto,Auto" : "Auto,Auto");
        Grid.SetColumn(headerControls, isNarrow ? 0 : 1);
        Grid.SetRow(headerControls, isNarrow ? 1 : 0);
        Grid.SetColumnSpan(ranges, isNarrow ? 1 : 2);
        Grid.SetRow(ranges, isNarrow ? 2 : 1);
        ranges.ColumnDefinitions = new ColumnDefinitions(isNarrow ? "*" : "Auto,*");
        ranges.RowDefinitions = new RowDefinitions(isNarrow ? "Auto,Auto" : "Auto");
        Grid.SetColumn(choices, isNarrow ? 0 : 1);
        Grid.SetRow(choices, isNarrow ? 1 : 0);
        foreach (var name in new[] { "IncidentCountSymbol", "FamilyCountSymbol", "RecordCountSymbol" })
            this.FindControl<Border>(name)!.IsVisible = !isNarrow;
        headerControls.HorizontalAlignment = isNarrow ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;
        var columns = this.FindControl<Grid>("DashboardColumns")!;
        var side = this.FindControl<StackPanel>("DashboardSideColumn")!;
        this.FindControl<Viewbox>("LeadCurve")!.IsVisible = wide;
        this.FindControl<Border>("EssentialPriority")!.Padding = narrow ? new Thickness(16) : new Thickness(28, 22);
        this.FindControl<TextBlock>("LeadTitle")!.FontSize = narrow ? 21 : 26;
        var check = this.FindControl<Button>("CheckChange")!;
        Grid.SetRow(check, wide ? 0 : 1);
        Grid.SetColumn(check, wide ? 1 : 0);
        check.Margin = wide ? default : new Thickness(0, 10, 0, 0);
        var compact = guided || layoutClass == "small";
        columns.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "3*,2*");
        columns.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "Auto");
        Grid.SetColumn(side, compact ? 0 : 1);
        Grid.SetRow(side, compact ? 1 : 0);
    }

    private void SummarySizeChanged(object? sender, SizeChangedEventArgs args) => ApplySummaryLayout();

    private void ApplySummaryLayout()
    {
        var summary = this.FindControl<Grid>("HomeSummary")!;
        var buttons = summary.Children.OfType<Button>().ToArray();
        if (buttons.Length == 0) return;

        var width = summary.Bounds.Width;
        var columns = 1;
        if (width > 0)
        {
            foreach (var button in buttons) button.Measure(Size.Infinity);
            var requiredWidth = buttons.Sum(static button => button.DesiredSize.Width)
                + Math.Max(0, buttons.Length - 1) * summary.ColumnSpacing;
            if (requiredWidth <= width + 0.5) columns = buttons.Length;
        }
        else if (layoutClass != "small")
        {
            columns = buttons.Length;
        }

        if (summary.ColumnDefinitions.Count == columns && summary.Classes.Contains(columns == 1 ? "summary-stacked" : "summary-strip")) return;
        summary.ColumnDefinitions = new ColumnDefinitions(columns == buttons.Length ? "*,*,*" : "*");
        summary.RowDefinitions = new RowDefinitions(columns == buttons.Length ? "Auto" : "Auto,Auto,Auto");
        for (var index = 0; index < buttons.Length; index++)
        {
            Grid.SetColumn(buttons[index], columns == buttons.Length ? index : 0);
            Grid.SetRow(buttons[index], columns == buttons.Length ? 0 : index);
            buttons[index].HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        }

        var compact = columns == 1;
        summary.Classes.Set("summary-stacked", compact);
        summary.Classes.Set("summary-strip", !compact);
    }

    private void ReviewPriorityClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is HomePresentation { FirstToReview: { } row }) IncidentRequested?.Invoke(row);
    }

    private void AnalyzeRecent(object? sender, RoutedEventArgs args) => RecentAnalysisRequested?.Invoke();
    private void AnalyzeAround(object? sender, RoutedEventArgs args) => AnalysisModeRequested?.Invoke(AnalysisMode.Around);
    private void AnalyzeFiles(object? sender, RoutedEventArgs args) => AnalysisModeRequested?.Invoke(AnalysisMode.Files);
    private void ShowAttention(object? sender, RoutedEventArgs args) => PriorityRequested?.Invoke(AttentionLevel.Attention);
    private void ShowKnowing(object? sender, RoutedEventArgs args) => PriorityRequested?.Invoke(AttentionLevel.Knowing);
    private void ShowBackground(object? sender, RoutedEventArgs args) => PriorityRequested?.Invoke(AttentionLevel.Background);
    private void ClearFilters(object? sender, RoutedEventArgs args) => ClearFiltersRequested?.Invoke();
    private void ExpandSources(object? sender, RoutedEventArgs args)
    {
        var panel = this.FindControl<Expander>("HomeCoverage")!;
        panel.IsExpanded = true;
        panel.Focus();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => panel.BringIntoView(), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void ViewAll(object? sender, RoutedEventArgs args) => ViewAllRequested?.Invoke();
    private void OpenHistoryClick(object? sender, RoutedEventArgs args) => HistoryRequested?.Invoke();
    private void OpenExport(object? sender, RoutedEventArgs args) => ExportRequested?.Invoke();
    private void ShowEssential(object? sender, RoutedEventArgs args) => DashboardModeRequested?.Invoke(DashboardMode.Essential);
    private void ShowAdvanced(object? sender, RoutedEventArgs args) => DashboardModeRequested?.Invoke(DashboardMode.Advanced);
    private void Select24Hours(object? sender, RoutedEventArgs args) => DashboardRangeRequested?.Invoke(1);
    private void Select7Days(object? sender, RoutedEventArgs args) => DashboardRangeRequested?.Invoke(7);
    private void Select30Days(object? sender, RoutedEventArgs args) => DashboardRangeRequested?.Invoke(30);
    private void Select90Days(object? sender, RoutedEventArgs args) => DashboardRangeRequested?.Invoke(90);
    private void AnalyzeDashboard(object? sender, RoutedEventArgs args) => DashboardAnalysisRequested?.Invoke();
    private void OpenHealth(object? sender, RoutedEventArgs args) => HealthRequested?.Invoke();

    private void CategoryChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (refreshing || DataContext is not HomePresentation presentation || sender is not ComboBox { SelectedIndex: >= 0 } combo) return;
        var selected = combo.SelectedIndex == 0 ? null : (IncidentCategory?)(combo.SelectedIndex - 1);
        if (selected is null || Enum.IsDefined(selected.Value)) CategoryFilterRequested?.Invoke(selected);
    }

    private void PriorityChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (refreshing || sender is not ComboBox { SelectedIndex: >= 0 } combo) return;
        var selected = combo.SelectedIndex == 0 ? null : (AttentionLevel?)(combo.SelectedIndex - 1);
        if (selected is null || Enum.IsDefined(selected.Value)) PriorityFilterRequested?.Invoke(selected);
    }

    private void TrendBucketSelected(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TrendBucketPresentation bucket }) TrendBucketSelectionRequested?.Invoke(bucket.Index);
    }

    private void OpenTrendIncidents(object? sender, RoutedEventArgs args)
    {
        if (DataContext is HomePresentation presentation) DashboardBucketIncidentsRequested?.Invoke(presentation.SelectedTrendIncidentIds);
    }

    private void GroupSelected(object? sender, SelectionChangedEventArgs args)
    {
        if (!refreshing && sender is ListBox { SelectedItem: HealthGroupPresentation group })
            DashboardBucketIncidentsRequested?.Invoke(group.Occurrences.Select(row => row.Incident.Id).ToArray());
    }

    private void IncidentSelected(object? sender, SelectionChangedEventArgs args)
    {
        if (!refreshing && sender is ListBox { SelectedItem: IncidentRow row }) IncidentRequested?.Invoke(row);
    }
}
