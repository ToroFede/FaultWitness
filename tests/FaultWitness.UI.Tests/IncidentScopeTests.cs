using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "Headless")]
public sealed class IncidentScopeTests
{
    [Fact]
    public async Task CancellingDuringPersistenceRetainsThePreviousIncidentAndSuccessfulRetryPublishesOnce()
    {
        var services = new TestServices { WaitForSaveCancellation = true, Result = SyntheticResults.Create(35) };
        using var vm = new MainViewModel(services);
        var previous = UnifiedEvidenceTests.Create();
        vm.SetResult(previous, imported: true);
        vm.SetFilter(new(Search: "RenderBench"));
        var selected = vm.FilteredRows[0];
        vm.Select(selected);
        var updates = 0;
        vm.Changed += change => { if (change == ViewChange.Results) updates++; };
        var pending = vm.AnalyzeAsync();
        Assert.Equal("SavingHistory", vm.StatusKey);
        Assert.Same(previous, vm.Result);
        vm.Cancel();
        await pending;
        Assert.False(vm.IsBusy);
        Assert.True(vm.IsImported);
        Assert.Same(previous, vm.Result);
        Assert.Same(selected, vm.Selected);
        Assert.Equal("RenderBench", vm.Filter.Search);
        Assert.Equal(0, updates);
        services.WaitForSaveCancellation = false;
        await vm.AnalyzeAsync();
        Assert.Equal(1, updates);
        Assert.Equal(1, services.Saved);
        Assert.Equal(35, vm.FilteredRows.Count);
        Assert.False(vm.IsImported);
        Assert.Equal(AppPage.Home, vm.Page);
        Assert.Null(vm.Selected);
    }

    [AvaloniaFact]
    public void SearchingAnIntervalPreservesItsExactInstantsAndSelectedOccurrencesUntilReset()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true) });
        vm.SetResult(UnifiedEvidenceTests.Create());
        var chosen = vm.AllRows.First(row => row.SearchText.Contains("RenderBench", StringComparison.OrdinalIgnoreCase));
        var from = vm.AllRows[^1].Incident.StartTimeUtc.AddMinutes(-7);
        var to = vm.AllRows[0].Incident.StartTimeUtc.AddMinutes(7);
        vm.SetFilter(new(From: from, To: to, Occurrences: new HashSet<Guid> { chosen.Incident.Id }));
        vm.Navigate(AppPage.Incidents);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 900, 800);
            var host = window.FindControl<ContentControl>("PageHost")!;
            var list = Assert.IsType<IncidentsView>(host.Content);
            list.FindControl<TextBox>("IncidentSearch")!.Text = "RenderBench";
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal("RenderBench", vm.Filter.Search);
            Assert.Equal(from, vm.Filter.From);
            Assert.Equal(to, vm.Filter.To);
            Assert.Equal(chosen.Incident.Id, Assert.Single(vm.FilteredRows).Incident.Id);
            Assert.True(list.FindControl<Button>("ClearActiveFilters")!.IsEffectivelyVisible);
            list.FindControl<TextBox>("IncidentSearch")!.Text = "no matching process";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.FilteredRows);
            vm.Navigate(AppPage.Home);
            var home = Assert.IsType<HomeView>(host.Content);
            var model = Assert.IsType<HomePresentation>(home.DataContext);
            Assert.False(model.ShowQuietResult);
            Assert.Equal(vm.Text.Get("NoFilterMatches"), model.ObservedSituation);
            Assert.True(home.FindControl<Border>("DashboardFilterBar")!.IsEffectivelyVisible);
            home.FindControl<Button>("ClearDashboardFilters")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3, vm.FilteredRows.Count);
            Assert.False(model.HasFilters);
            Assert.Null(vm.Filter.Occurrences);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void PriorityShortcutsUseTheDisplayedAnalysisEvenWhenTheNextScanIsShorter()
    {
        using var vm = new MainViewModel(new TestServices());
        vm.SetResult(UnifiedEvidenceTests.Create());
        vm.SetDashboardRange(1);
        vm.ShowDashboardIncidents();
        Assert.Equal(3, vm.FilteredRows.Count);
        Assert.Equal(vm.DisplayedAnalysisFromUtc, vm.Filter.From);
        Assert.Equal(vm.DisplayedAnalysisToUtc, vm.Filter.To);
        var model = new IncidentListPresentation(vm);
        model.Refresh();
        Assert.Equal(vm.FilteredRows.OrderBy(row => row.Priority).ThenByDescending(row => row.Incident.StartTimeUtc), model.Rows);
    }
}
