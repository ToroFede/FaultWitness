using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Components;

namespace FaultWitness.App.Views.Pages;

public sealed partial class SystemView : UserControl
{
    private Vector inventoryOffset;
    private Vector programsOffset;
    public event Action? RefreshRequested;
    public event Action? InformationRequested;
    public event Action? ReadinessRequested;

    public SystemView()
    {
        AvaloniaXamlLoader.Load(this);
        var navigation = this.FindControl<SystemSubnavigation>("SystemNavigation")!;
        navigation.InformationRequested += () =>
        {
            SelectPrograms(false);
            InformationRequested?.Invoke();
        };
        navigation.ProgramsRequested += OpenPrograms;
        navigation.ReadinessRequested += () => ReadinessRequested?.Invoke();
    }

    public void Refresh(SystemPresentation presentation, MainViewModel source, string layoutClass)
    {
        var scroll = this.FindControl<ScrollViewer>("SystemScroll")!;
        var offset = scroll.Offset;
        DataContext = presentation;
        presentation.Refresh(source, layoutClass);
        RestoreCategory("InventoryCategory", presentation.CategoryIndex);
        RestoreCategory("ProgramCategory", presentation.ProgramCategoryIndex);
        UpdateSubnavigation(presentation);
        scroll.Offset = offset;
    }

    private void RestoreCategory(string name, int index)
    {
        var combo = this.FindControl<ComboBox>(name)!;
        if (combo.SelectedIndex != index) combo.SelectedIndex = index;
    }

    public void OpenPrograms() => SelectPrograms(true);
    public void OpenInformation() => SelectPrograms(false);

    private void SelectPrograms(bool show)
    {
        if (DataContext is not SystemPresentation presentation || presentation.ShowPrograms == show) return;
        var scroll = this.FindControl<ScrollViewer>("SystemScroll")!;
        if (show) inventoryOffset = scroll.Offset;
        else programsOffset = scroll.Offset;
        presentation.SelectPrograms(show);
        UpdateSubnavigation(presentation);
        scroll.UpdateLayout();
        scroll.Offset = show ? programsOffset : inventoryOffset;
    }

    private void UpdateSubnavigation(SystemPresentation presentation)
    {
        var navigation = this.FindControl<SystemSubnavigation>("SystemNavigation")!;
        navigation.DataContext = presentation.Text;
        navigation.Refresh(presentation.Text, false, presentation.Labels["InventoryPrograms"], presentation.ShowPrograms);
    }

    private void RefreshInventory(object? sender, RoutedEventArgs args) => RefreshRequested?.Invoke();
    private void ShowPreviousProgramPage(object? sender, RoutedEventArgs args) => (DataContext as SystemPresentation)?.AdvancePrograms(-1);
    private void ShowNextProgramPage(object? sender, RoutedEventArgs args) => (DataContext as SystemPresentation)?.AdvancePrograms(1);
}
