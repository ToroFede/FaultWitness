using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;

namespace FaultWitness.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Avalonia Window has a Closed lifetime, not IDisposable; every animation token is canceled and disposed on replacement and Closed.")]
public sealed partial class MainWindow
{
    private CancellationTokenSource? pageAnimation;

    private void ApplyVisualPreferences()
    {
        Classes.Set("motion-enabled", !ViewModel.MotionReduced);
        Classes.Set("reduced-motion", ViewModel.MotionReduced);
        if (ViewModel.MotionReduced) { StopPageAnimation(); StopTrace(); }
        TransparencyLevelHint = ViewModel.Settings.UseSystemBackdrop
            ? [WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None] : [WindowTransparencyLevel.None];
        RefreshBackdrop();
    }

    private void RefreshBackdrop()
    {
        if (ViewModel is null || this.FindResource(ActualThemeVariant, "AppBackground") is not IBrush solid) return;
        TransparencyBackgroundFallback = solid;
        // Only native compositor materials admit translucency. No transparent-only window,
        // platform calls, whole-control opacity, or simulated backdrop when unsupported.
        var material = !highContrast && ViewModel.Settings.UseSystemBackdrop &&
            (ActualTransparencyLevel == WindowTransparencyLevel.Mica || ActualTransparencyLevel == WindowTransparencyLevel.AcrylicBlur);
        Classes.Set("native-material", material);
        IBrush Surface(string key, string opacityKey)
        {
            var brush = (ISolidColorBrush)this.FindResource(ActualThemeVariant, key)!;
            return material ? new SolidColorBrush(brush.Color, D(opacityKey)) : brush;
        }
        Background = Surface("AppBackground", ActualThemeVariant == ThemeVariant.Light
            ? "component.redesign.lightCanvasOpacity" : "component.redesign.canvasOpacity");
        Resources["AppNavigation"] = Surface("AppSurface", "component.redesign.navigationOpacity");
        Resources["AppCard"] = Surface("AppSurface", "component.redesign.cardOpacity");
        Resources["AppHero"] = Surface("AppSurfaceMuted", "component.redesign.cardOpacity");
    }

    private static readonly string[] ContrastForegroundKeys =
        ["AppText", "AppMuted", "AppAccent", "AppAccentHover", "AppAccentPressed", "AppError", "AppAttention", "AppReady", "AppContext", "AppUnknown", "AppBorder"];
    private static readonly string[] ContrastBackgroundKeys =
        ["AppBackground", "AppSurface", "AppSurfaceMuted", "AppSelection", "AppAccentForeground"];
    private bool highContrast;
    private bool contrastDark;

    private void ReadContrastPreference() =>
        UseHighContrast(Avalonia.Application.Current?.PlatformSettings?.GetColorValues().ContrastPreference == Avalonia.Platform.ColorContrastPreference.High);

    internal void UseHighContrast(bool enabled)
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        if (highContrast == enabled && contrastDark == dark) return;
        highContrast = enabled;
        if (enabled) StopTrace();
        contrastDark = dark;
        Classes.Set("high-contrast", enabled);
        foreach (var key in ContrastForegroundKeys.Concat(ContrastBackgroundKeys))
        {
            if (enabled)
                Resources[key] = ContrastForegroundKeys.Contains(key) == dark ? new SolidColorBrush(Colors.White) : new SolidColorBrush(Colors.Black);
            else Resources.Remove(key);
        }
        if (enabled) Resources["UiCardShadow"] = default(BoxShadows);
        else Resources.Remove("UiCardShadow");
        RefreshBackdrop();
    }

    private sealed record ReturnPoint(Control Page, ScrollViewer? Outer, Vector Offset,
        ListBox? List, Vector ListOffset, Guid Id, Control? Button,
        IReadOnlyList<IncidentRow> Filtered, DashboardMode Mode, int Range, int? Interval);
    private ReturnPoint? returnPoint;

    private void OpenRow(IncidentRow row)
    {
        if (pageHost.Content is Control page)
        {
            var outer = page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            var list = page.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(
                current => current.SelectedItem is IncidentRow item && item.Incident.Id == row.Incident.Id);
            var focus = page.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsFocused);
            if (list is null && page is HomeView home) focus ??= home.FindControl<Button>("ReviewPriority");
            departure = SourceMark(list?.ContainerFromItem(row) ?? (page is HomeView && focus?.Name == "ReviewPriority" ?
                page.FindControl<Border>("EssentialPriority") : (Control?)focus));
            returnPoint = new(page, outer, outer?.Offset ?? default, list, list?.Scroll?.Offset ?? default, row.Incident.Id, focus,
                ViewModel.FilteredRows, ViewModel.DashboardMode, ViewModel.DashboardRangeDays, ViewModel.SelectedDashboardBucketIndex);
            if (list is not null) list.SelectedIndex = -1;
        }
        ViewModel.Select(row);
    }

    private Guid? searchReturnId;
    private Vector searchScroll;

    private void RestorePageContext(object? previous, Point? reverse)
    {
        var revision = traceRevision;
        if (pageHost.Content is IncidentDetailView detail)
        {
            Arrive(detail);
        }
        else if (previous is IncidentDetailView && returnPoint is { } point && ReferenceEquals(pageHost.Content, point.Page))
        {
            returnPoint = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (revision != traceRevision || !ReferenceEquals(pageHost.Content, point.Page)) return;
                point.Page.UpdateLayout();
                if (point.Outer is not null) point.Outer.Offset = point.Offset;
                if (point.List is { } list)
                {
                    if (list.Scroll is { } scroll) scroll.Offset = point.ListOffset;
                    list.UpdateLayout();
                    var item = list.Items.OfType<IncidentRow>().FirstOrDefault(row => row.Incident.Id == point.Id);
                    var container = item is null ? null : list.ContainerFromItem(item);
                    if (container?.Focus() != true) list.Focus();
                    if (container is not null)
                    {
                        PlayTrace(reverse, SourceMark(container), 225);
                        RevealRegion(container);
                    }
                }
                else
                {
                    point.Button?.Focus();
                    PlayTrace(reverse, SourceMark(point.Page is HomeView && point.Button?.Name == "ReviewPriority"
                        ? point.Page.FindControl<Border>("EssentialPriority") : (Control?)point.Button), 225);
                }
            }, DispatcherPriority.Loaded);
        }
        else if (previous is IncidentDetailView && pageHost.Content is AnalyzeView view && searchReturnId is { } id)
        {
            searchReturnId = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (revision != traceRevision || !ReferenceEquals(pageHost.Content, view)) return;
                view.UpdateLayout();
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                if (scroll is not null) scroll.Offset = searchScroll;
                var target = view.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                    button.DataContext is GuidedResultPresentation match && match.Row.Incident.Id == id);
                if (target?.Focus() != true) view.FindControl<Button>("RunAroundAnalysis")?.Focus();
                else
                {
                    view.UpdateLayout();
                    PlayTrace(reverse, SearchMark(view, id), 225);
                    RevealRegion(target);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void RevealRegion(Control? region)
    {
        StopPageAnimation();
        if (ViewModel.MotionReduced || region is null || !region.IsVisible) return;
        pageAnimation = new CancellationTokenSource();
        _ = AnimateEntranceAsync(region, pageAnimation.Token);
    }

    private void AnimateCurrentPage()
    {
        StopPageAnimation();
        if (ViewModel.MotionReduced || pageHost.Content is not UserControl page ||
            !page.Classes.Contains("redesigned")) return;
        pageAnimation = new CancellationTokenSource();
        _ = AnimateEntranceAsync(page, pageAnimation.Token);
    }

    private static async Task AnimateEntranceAsync(Control page, CancellationToken cancellation)
    {
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(page is IncidentDetailView ? 235 : page is UserControl ? D("component.redesign.entranceMilliseconds") : 170),
            Easing = new QuadraticEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.74), new Setter(TranslateTransform.XProperty, page is IncidentDetailView ? 18d : 0d), new Setter(TranslateTransform.YProperty, page is IncidentDetailView ? 0d : 7d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d), new Setter(TranslateTransform.XProperty, 0d), new Setter(TranslateTransform.YProperty, 0d) } }
            }
        };
        try { await animation.RunAsync(page, cancellation).ConfigureAwait(true); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private void StopPageAnimation()
    {
        pageAnimation?.Cancel();
        pageAnimation?.Dispose();
        pageAnimation = null;
    }
}
