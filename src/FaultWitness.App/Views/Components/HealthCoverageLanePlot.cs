using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FaultWitness.App.Presentation;

namespace FaultWitness.App.Views.Components;

/// <summary>One source's bounded report on the Health display scale; no adjacent records are joined.</summary>
public sealed class HealthCoverageLanePlot : Control
{
    public static readonly StyledProperty<HealthCoverageLanePresentation?> LaneProperty =
        AvaloniaProperty.Register<HealthCoverageLanePlot, HealthCoverageLanePresentation?>(nameof(Lane));
    public static readonly StyledProperty<IBrush?> UnknownBrushProperty = AvaloniaProperty.Register<HealthCoverageLanePlot, IBrush?>(nameof(UnknownBrush));
    public static readonly StyledProperty<IBrush?> CompleteBrushProperty = AvaloniaProperty.Register<HealthCoverageLanePlot, IBrush?>(nameof(CompleteBrush));
    public static readonly StyledProperty<IBrush?> PartialBrushProperty = AvaloniaProperty.Register<HealthCoverageLanePlot, IBrush?>(nameof(PartialBrush));
    public static readonly StyledProperty<IBrush?> UnavailableBrushProperty = AvaloniaProperty.Register<HealthCoverageLanePlot, IBrush?>(nameof(UnavailableBrush));
    public static readonly StyledProperty<IBrush?> DeniedBrushProperty = AvaloniaProperty.Register<HealthCoverageLanePlot, IBrush?>(nameof(DeniedBrush));
    public static readonly StyledProperty<IBrush?> UnsupportedBrushProperty = AvaloniaProperty.Register<HealthCoverageLanePlot, IBrush?>(nameof(UnsupportedBrush));

    static HealthCoverageLanePlot() => AffectsRender<HealthCoverageLanePlot>(LaneProperty, UnknownBrushProperty,
        CompleteBrushProperty, PartialBrushProperty, UnavailableBrushProperty, DeniedBrushProperty, UnsupportedBrushProperty);
    public HealthCoverageLanePresentation? Lane { get => GetValue(LaneProperty); set => SetValue(LaneProperty, value); }
    public IBrush? UnknownBrush { get => GetValue(UnknownBrushProperty); set => SetValue(UnknownBrushProperty, value); }
    public IBrush? CompleteBrush { get => GetValue(CompleteBrushProperty); set => SetValue(CompleteBrushProperty, value); }
    public IBrush? PartialBrush { get => GetValue(PartialBrushProperty); set => SetValue(PartialBrushProperty, value); }
    public IBrush? UnavailableBrush { get => GetValue(UnavailableBrushProperty); set => SetValue(UnavailableBrushProperty, value); }
    public IBrush? DeniedBrush { get => GetValue(DeniedBrushProperty); set => SetValue(DeniedBrushProperty, value); }
    public IBrush? UnsupportedBrush { get => GetValue(UnsupportedBrushProperty); set => SetValue(UnsupportedBrushProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var left = 3d;
        var right = Math.Max(left, Bounds.Width - 3);
        var center = Bounds.Height / 2;
        var trackPen = new Pen(UnknownBrush ?? Brushes.Gray, 1);
        context.DrawLine(trackPen, new Point(left, center), new Point(right, center));

        if (Lane is not { HasValidInterval: true, StartPosition: { } from, EndPosition: { } to } lane) return;
        var x1 = left + Math.Clamp(from, 0, 1) * (right - left);
        var x2 = left + Math.Clamp(to, 0, 1) * (right - left);
        var width = Math.Max(1, x2 - x1);
        var top = Math.Max(2, center - 4);
        var height = Math.Min(8, Math.Max(2, Bounds.Height - top * 2));
        var rectangle = new Rect(x1, top, width, height);
        if (lane.IsComplete)
        {
            context.DrawRectangle(CompleteBrush ?? Brushes.ForestGreen, null, rectangle);
            return;
        }

        var brush = lane.IsPartial ? PartialBrush : lane.IsAccessDenied ? DeniedBrush :
            lane.IsNotSupported ? UnsupportedBrush : UnavailableBrush;
        brush ??= Brushes.Gray;
        context.DrawRectangle(null, new Pen(brush, 1), rectangle);
        var spacing = lane.IsNotSupported ? 8 : 5;
        if (lane.IsUnavailable)
        {
            for (var x = x1 + 2; x < x2; x += spacing)
            {
                context.DrawLine(new Pen(brush, 1), new Point(x, top + 1), new Point(x + Math.Min(4, Math.Max(1, x2 - x)), top + height - 1));
                context.DrawLine(new Pen(brush, 1), new Point(x, top + height - 1), new Point(x + Math.Min(4, Math.Max(1, x2 - x)), top + 1));
            }
        }
        else if (lane.IsAccessDenied)
        {
            for (var x = x1 + 2; x < x2; x += spacing)
                context.DrawLine(new Pen(brush, 1), new Point(x, top + height - 1), new Point(Math.Min(x2, x + height), top + 1));
        }
        else
        {
            for (var x = x1 + 2; x < x2; x += spacing)
                context.DrawLine(new Pen(brush, 1), new Point(x, top + 1), new Point(x, top + height - 1));
        }
    }
}
