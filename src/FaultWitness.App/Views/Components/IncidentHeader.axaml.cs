using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace FaultWitness.App.Views.Components;

public sealed partial class IncidentHeader : UserControl
{
    public IncidentHeader() => AvaloniaXamlLoader.Load(this);

    private void PeerChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (DataContext is Presentation.IncidentDetailPresentation current &&
            sender is ComboBox { SelectedItem: Presentation.PeerChoice choice })
            current.ChoosePeer(choice);
    }

    private void PrepareComparison(object? sender, CancelRoutedEventArgs args)
    {
        if (sender is Expander { Content: null, Tag: Avalonia.Controls.Templates.IDataTemplate template } section)
            section.Content = template.Build(DataContext);
    }

    private void RevealComparison(object? sender, RoutedEventArgs args)
    {
        if (sender is not Expander section) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (section.IsExpanded && section.IsEffectivelyVisible) section.BringIntoView();
        }, DispatcherPriority.Loaded);
    }
}
