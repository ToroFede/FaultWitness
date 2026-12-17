using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FaultWitness.App.Presentation;

namespace FaultWitness.App.Views.Components;

/// <summary>Draws actual, shared-scale UTC recurrence positions. The virtualized occurrence list carries every identity.</summary>
public sealed class HealthRecurrencePlot : Control
{
    public static readonly StyledProperty<IReadOnlyList<HealthTimelineMarkerPresentation>?> MarkersProperty =
        AvaloniaProperty.Register<HealthRecurrencePlot, IReadOnlyList<HealthTimelineMarkerPresentation>?>(nameof(Markers));
    public static readonly StyledProperty<IBrush?> TrackBrushProperty = AvaloniaProperty.Register<HealthRecurrencePlot, IBrush?>(nameof(TrackBrush));
    public static readonly StyledProperty<IBrush?> MarkerBrushProperty = AvaloniaProperty.Register<HealthRecurrencePlot, IBrush?>(nameof(MarkerBrush));
    public static readonly StyledProperty<IBrush?> TextBrushProperty = AvaloniaProperty.Register<HealthRecurrencePlot, IBrush?>(nameof(TextBrush));

    static HealthRecurrencePlot() => AffectsRender<HealthRecurrencePlot>(MarkersProperty, TrackBrushProperty, MarkerBrushProperty, TextBrushProperty);
    public IReadOnlyList<HealthTimelineMarkerPresentation>? Markers { get => GetValue(MarkersProperty); set => SetValue(MarkersProperty, value); }
    public IBrush? TrackBrush { get => GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public IBrush? MarkerBrush { get => GetValue(MarkerBrushProperty); set => SetValue(MarkerBrushProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        if (width < 1 || Bounds.Height < 12) return;
        var inset = Math.Min(6, width / 8);
        var center = Bounds.Height / 2;
        var usable = Math.Max(0, width - inset * 2);
        context.DrawLine(new Pen(TrackBrush ?? Brushes.Gray, 1), new Point(inset, center), new Point(width - inset, center));
        if (Markers is not { Count: > 0 } markers) return;

        foreach (var cluster in HealthTimelinePresentation.ClusterMarkers(markers, usable, 12))
        {
            var x = inset + cluster.Position * usable;
            if (cluster.Count == 1)
            {
                context.DrawEllipse(MarkerBrush ?? Brushes.DodgerBlue, null, new Point(x, center), 4, 4);
                continue;
            }

            var count = cluster.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
            var label = new FormattedText(count, System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, TextBrush ?? Brushes.White);
            var badge = new Rect(x - Math.Max(15, label.Width + 6) / 2, center - 7,
                Math.Max(15, label.Width + 6), 14);
            context.DrawRectangle(MarkerBrush ?? Brushes.DodgerBlue, null, badge);
            context.DrawText(label, new Point(x - label.Width / 2, center - label.Height / 2));
        }
    }
}
