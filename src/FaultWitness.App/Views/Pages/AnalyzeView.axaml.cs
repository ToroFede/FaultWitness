using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Components;
using FaultWitness.Core;

namespace FaultWitness.App.Views.Pages;

public sealed partial class AnalyzeView : UserControl
{
    private bool synchronizing;
    public event Action? BrowseRequested;
    public event Action<int>? RemoveRequested;
    public event Action? ImportAnalysisRequested;
    public event Action<IEnumerable<string>>? ImportsDropped;
    public event Action<AnalyzeRunRequest>? RunRequested;
    public event Action? CancelRequested;
    public event Action<IncidentRow>? GuidedIncidentRequested;
    public event Action? CaptureRequested;

    public AnalyzeView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<AnalyzeSubnavigation>("AnalyzeNavigation")!.CaptureRequested += () => CaptureRequested?.Invoke();
        var drop = this.FindControl<Border>("ImportDropSurface")!;
        DragDrop.SetAllowDrop(drop, true);
        drop.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        drop.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void AnalyzeColumnsSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        if (sender is not Grid grid) return;
        var context = this.FindControl<StackPanel>("AnalyzeContext");
        if (context is null) return;
        var compact = args.NewSize.Width < 700;
        grid.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "11*,10*");
        grid.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "Auto");
        Grid.SetColumn(context, compact ? 0 : 1);
        Grid.SetRow(context, compact ? 1 : 0);
    }

    public void Refresh(AnalyzePresentation presentation)
    {
        var symptomIndex = presentation.SymptomIndex;
        synchronizing = true;
        if (!ReferenceEquals(DataContext, presentation)) DataContext = presentation;
        presentation.Refresh();
        foreach (var name in new[] { "AroundDate", "FromDate", "ToDate" })
            this.FindControl<DatePicker>(name)!.MonthFormat = "MM";
        this.FindControl<AnalyzeSubnavigation>("AnalyzeNavigation")!.IsVisible = presentation.CanConfigureCapture;
        this.FindControl<AnalyzeSubnavigation>("AnalyzeNavigation")!.Refresh(presentation.Text, false);
        var mode = this.FindControl<ComboBox>("AnalysisMode")!;
        var period = this.FindControl<ComboBox>("PeriodSelector")!;
        var window = this.FindControl<ComboBox>("AroundWindow")!;
        if (mode.SelectedIndex != presentation.ModeIndex) mode.SelectedIndex = presentation.ModeIndex;
        if (period.SelectedIndex != presentation.PeriodIndex) period.SelectedIndex = presentation.PeriodIndex;
        if (window.SelectedIndex != presentation.WindowIndex) window.SelectedIndex = presentation.WindowIndex;
        this.FindControl<ComboBox>("GuidedSymptom")!.SelectedIndex = symptomIndex;
        synchronizing = false;
    }

    private void ModeChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (!synchronizing && DataContext is AnalyzePresentation presentation && sender is ComboBox { SelectedIndex: >= 0 } combo)
            presentation.SelectMode(combo.SelectedIndex);
    }

    private void PeriodChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (!synchronizing && DataContext is AnalyzePresentation presentation && sender is ComboBox { SelectedIndex: >= 0 } combo)
            presentation.SelectPeriod(combo.SelectedIndex);
    }

    private void RunRecent(object? sender, RoutedEventArgs args) => RaiseRun(false);
    private void Cancel(object? sender, RoutedEventArgs args) => CancelRequested?.Invoke();
    private void ChooseYesterdayEvening(object? sender, RoutedEventArgs args)
    {
        if (DataContext is AnalyzePresentation state) state.UseYesterdayEvening();
    }
    private void Widen(object? sender, RoutedEventArgs args)
    {
        if (DataContext is AnalyzePresentation state) { state.Widen(); RaiseRun(true); }
    }

    private void RunAround(object? sender, RoutedEventArgs args) => RaiseRun(true);
    private void Browse(object? sender, RoutedEventArgs args) => BrowseRequested?.Invoke();
    private void ImportAnalyze(object? sender, RoutedEventArgs args) => ImportAnalysisRequested?.Invoke();

    private void RaiseRun(bool around)
    {
        if (DataContext is not AnalyzePresentation state) return;
        RunRequested?.Invoke(new AnalyzeRunRequest(around, state.CustomFromDate, state.CustomToDate,
            state.AroundDate, state.AroundClock, state.WindowMinutes, (IncidentSymptom)state.SymptomIndex, state.Application, state.SecondOccurrence));
    }

    private void OpenGuidedIncident(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: GuidedResultPresentation match }) GuidedIncidentRequested?.Invoke(match.Row);
    }

    private void RemoveImport(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: ImportItemPresentation item })
        {
            RemoveRequested?.Invoke(item.Index);
            this.FindControl<Button>("BrowseImports")?.Focus();
        }
    }

    private void OnDragOver(object? sender, DragEventArgs args)
    {
        args.DragEffects = DataContext is AnalyzePresentation { IsBusy: true } ? DragDropEffects.None : DragDropEffects.Copy;
        args.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs args)
    {
        var paths = args.DataTransfer.TryGetFiles()?.Select(file => file.TryGetLocalPath()).OfType<string>() ?? [];
        ImportsDropped?.Invoke(paths);
        args.Handled = true;
    }
}
