using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App.Views.Components;
using FaultWitness.App.Views.Pages;

namespace FaultWitness.App;

public sealed partial class MainWindow
{
    private CancellationTokenSource? traceAnimation;
    private long traceRevision;
    private Point? departure;
    private bool CanTrace => !ViewModel.MotionReduced && !highContrast;
    private Canvas TraceCanvas => this.FindControl<Canvas>("TraceLayer")!;
    private Grid EchoMarker => this.FindControl<Grid>("FocusEcho")!;

    // Use the laid-out mark, including the scroll offsets of its ancestors. When it
    // is clipped there is no visible origin to connect to the next view.
    private Point? Mark(Control? control, Point? at = null)
    {
        if (!CanTrace || control is not { IsEffectivelyVisible: true } || control.Bounds.Width <= 0 || control.Bounds.Height <= 0) return null;
        var point = at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        foreach (var clip in control.GetVisualAncestors().Where(v => v.ClipToBounds))
        {
            if (control.TranslatePoint(point, clip) is not { } p || !new Rect(clip.Bounds.Size).Contains(p)) return null;
        }
        if (control.TranslatePoint(point, TraceCanvas) is not { } location) return null;
        return new Rect(TraceCanvas.Bounds.Size).Contains(location) ? location : null;
    }

    private Point? SourceMark(Control? origin)
    {
        if (!CanTrace || origin is null) return null;
        if (origin.GetVisualDescendants().OfType<TracePoint>().FirstOrDefault(t => t.IsEffectivelyVisible) is { } mark)
            return Mark(mark);
        var inset = Math.Min(10, origin.Bounds.Width / 2);
        return Mark(origin, new Point(origin.Bounds.Width - inset, origin.Bounds.Height / 2));
    }

    private Point? SearchMark(AnalyzeView view, Guid id)
    {
        if (!CanTrace) return null;
        return Mark(view.GetVisualDescendants().OfType<TracePoint>().FirstOrDefault(point =>
            point.DataContext is Presentation.GuidedResultPresentation match && match.Row.Incident.Id == id));
    }

    private Point? DetailMark(IncidentDetailView detail) =>
        detail.FindControl<ScrollViewer>("GuideScroll") is { IsVisible: true } guide
            ? SourceMark(guide) : SourceMark(detail.FindControl<IncidentHeader>("IdentityRegion"));

    private void HighlightInterval(TrendPlot? plot, int? previous, int? current)
    {
        StopTrace();
        if (!CanTrace || current is null || plot is null ||
            plot.Anchor(current.Value) is not { } target || Mark(plot, target) is not { } end) return;
        var start = previous is { } index && plot.Anchor(index) is { } prior ? Mark(plot, prior) : null;
        PlayTrace(start ?? new Point(end.X, end.Y - 16), end, 185);
    }

    private void Arrive(IncidentDetailView detail)
    {
        var from = departure;
        departure = null;
        var revision = traceRevision;
        Dispatcher.UIThread.Post(() =>
        {
            if (revision != traceRevision || !ReferenceEquals(pageHost.Content, detail)) return;
            detail.UpdateLayout();
            if (!detail.IsKeyboardFocusWithin) detail.FindControl<Button>("DetailBack")?.Focus();
            if (from is not null && DetailMark(detail) is { } to)
            {
                // Remove the page entrance translation so both motions finish together.
                var offset = detail.RenderTransform?.Value.M31 ?? 0;
                PlayTrace(from.Value, new Point(to.X - offset, to.Y), 245);
            }
        }, DispatcherPriority.Loaded);
    }

    private void PlayTrace(Point? start, Point? end, int milliseconds)
    {
        StopTrace();
        if (!CanTrace || start is not { } a || end is not { } b) return;
        // Layout, focus restoration and recycled rows can consume the whole first
        // tick. Anchor the motion to the next compositor frame on the new page.
        var revision = traceRevision;
        RequestAnimationFrame(_ => Dispatcher.UIThread.Post(() =>
        {
            if (revision == traceRevision && CanTrace) StartTrace(a, b, milliseconds);
        }, DispatcherPriority.Render));
    }

    private void StartTrace(Point a, Point b, int milliseconds)
    {
        var echo = EchoMarker;
        var bend = Math.Min(38, Math.Abs(b.X - a.X) * 0.09);
        KeyFrame Step(double cue, double position, double alpha) => new()
        {
            Cue = new Cue(cue),
            Setters =
            {
                new Setter(OpacityProperty, alpha),
                new Setter(TranslateTransform.XProperty, a.X + (b.X - a.X) * position - echo.Width / 2),
                new Setter(TranslateTransform.YProperty, a.Y + (b.Y - a.Y) * position - echo.Height / 2
                    - 4 * bend * position * (1 - position))
            }
        };
        var movement = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            Easing = new QuadraticEaseOut(),
            Children = { Step(0, 0, 0.25), Step(0.18, 0.12, 0.92), Step(0.55, 0.58, 1), Step(0.94, 1, 0.95), Step(1, 1, 0) }
        };
        echo.IsVisible = true;
        traceAnimation = new CancellationTokenSource();
        _ = MoveTraceAsync(echo, movement, traceAnimation.Token);
    }

    private async Task MoveTraceAsync(Grid echo, Animation movement, CancellationToken token)
    {
        try { await movement.RunAsync(echo, token).ConfigureAwait(true); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                echo.IsVisible = false;
                traceAnimation?.Dispose();
                traceAnimation = null;
            }
        }
    }

    private void StopTrace()
    {
        traceRevision++;
        if (traceAnimation is not { } previous) return;
        traceAnimation = null;
        previous.Cancel();
        previous.Dispose();
        EchoMarker.IsVisible = false;
    }
}
