using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Automation;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Components;
using FaultWitness.Core;

namespace FaultWitness.App.Views.Pages;

public sealed partial class IncidentDetailView : UserControl
{
    public event Action? GuidedFollowRequested;
    private IncidentDetailPresentation? current;
    private bool fromGuide;

    internal Button? FollowButton => GuideScroll.IsVisible
        ? GuideHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "GuideCommand")
        : NextStepRegion.FindControl<Button>("FollowIssue");

    internal void SetGuided(bool guided)
    {
        if (DataContext is not IncidentDetailPresentation model) return;
        var changed = !ReferenceEquals(current, model);
        if (changed) GuideScroll.Offset = default;
        var showGuide = guided && (changed || !fromGuide || GuideScroll.IsVisible);
        current = model;
        fromGuide = guided;
        DetailMode.IsVisible = guided;
        ShowGuide(showGuide);
    }

    private void ShowGuide(bool guided)
    {
        if (current is null) return;
        if (guided) GuideHost.Content = current.Guide;
        else if (!fromGuide) GuideHost.Content = null;
        GuideScroll.IsVisible = guided;
        DetailScroll.IsVisible = DetailCopy.IsVisible = !guided;
        ContextLabel.IsVisible = !guided && DetailScroll.Offset.Y > 56 && DetailScroll.Bounds.Width > 580;
        DetailModeLabel.Text = current.Text[guided ? "TechnicalDetails" : "GuideDetailBack"];
        AutomationProperties.SetName(DetailMode, DetailModeLabel.Text);
    }

    private void GuideSizeChanged(object? sender, SizeChangedEventArgs args) =>
        GuideScroll.Classes.Set("compact", args.NewSize.Width < 620);

    private void ToggleDetailMode(object? sender, RoutedEventArgs args)
    {
        ShowGuide(!GuideScroll.IsVisible);
        DetailMode.Focus();
    }

    private void StartGuide(object? sender, RoutedEventArgs args)
    {
        if (current?.Guide?.CanFollow == true) GuidedFollowRequested?.Invoke();
        else Copy(sender, args);
    }

    public event EventHandler? BackRequested;
    public event EventHandler? SupportRequested;
    public event EventHandler? OccurrencesRequested;
    public event Action<DumpArtifact>? DumpRequested;
    public event Action? DumpCancelRequested;
    private void AnalyzeDump(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: DumpArtifactPresentation row }) DumpRequested?.Invoke(row.Artifact);
    }
    private void CancelDump(object? sender, RoutedEventArgs args) => DumpCancelRequested?.Invoke();

    public IncidentDetailView()
    {
        InitializeComponent();
        this.FindControl<RecommendedActionCard>("NextStepRegion")!.TimelineRequested += () =>
        {
            var story = this.FindControl<Expander>("EpisodeStory")!;
            if (!story.IsEffectivelyVisible) return;
            story.IsExpanded = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!story.IsEffectivelyVisible || !story.IsExpanded) return;
                story.Focus();
                story.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        };
    }

    private void DetailColumnsSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        if (sender is not IndependentColumnsPanel panel) return;
        panel.Columns = args.NewSize.Width < 800 ? 1 : 2;
    }
    private void DetailScrolled(object? sender, ScrollChangedEventArgs args)
    {
        if (sender is ScrollViewer scroll && ReferenceEquals(args.Source, scroll))
            this.FindControl<TextBlock>("ContextLabel")!.IsVisible = !GuideScroll.IsVisible && scroll.Offset.Y > 56 && scroll.Bounds.Width > 580;
    }

    // Build technical sections once, on demand. Retain the controls for subsequent
    // opens so keyboard focus, nested disclosures and the current language are preserved.
    private void PrepareDisclosure(object? sender, CancelRoutedEventArgs args)
    {
        if (sender is Expander { Content: null, Tag: Avalonia.Controls.Templates.IDataTemplate template } section)
            section.Content = template.Build(DataContext);
    }

    private void Back(object? sender, RoutedEventArgs args) => BackRequested?.Invoke(this, EventArgs.Empty);
    private void Copy(object? sender, RoutedEventArgs args) => SupportRequested?.Invoke(this, EventArgs.Empty);
    private void Occurrences(object? sender, RoutedEventArgs args) => OccurrencesRequested?.Invoke(this, EventArgs.Empty);
}
