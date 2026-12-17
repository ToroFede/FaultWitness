using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FaultWitness.App.Views.Components;

public sealed partial class RecommendedActionCard : UserControl
{
    public event Action? FollowRequested;
    public event Action? TimelineRequested;
    private void JumpToTimeline(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => TimelineRequested?.Invoke();

    private void StartFollowUp(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => FollowRequested?.Invoke();

    public RecommendedActionCard() => AvaloniaXamlLoader.Load(this);
}
