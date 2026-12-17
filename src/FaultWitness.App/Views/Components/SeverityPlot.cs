using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FaultWitness.App.Presentation;

namespace FaultWitness.App.Views.Components;

/// <summary>Noninteractive distribution; the adjacent legend provides the exact accessible counts.</summary>
public sealed class SeverityPlot : Control
{
    public static readonly StyledProperty<IReadOnlyList<SeverityCountPresentation>?> CountsProperty =
        AvaloniaProperty.Register<SeverityPlot, IReadOnlyList<SeverityCountPresentation>?>(nameof(Counts));
    public static readonly StyledProperty<IBrush?> HighBrushProperty = AvaloniaProperty.Register<SeverityPlot, IBrush?>(nameof(HighBrush));
    public static readonly StyledProperty<IBrush?> MediumBrushProperty = AvaloniaProperty.Register<SeverityPlot, IBrush?>(nameof(MediumBrush));
    public static readonly StyledProperty<IBrush?> LowBrushProperty = AvaloniaProperty.Register<SeverityPlot, IBrush?>(nameof(LowBrush));
    public static readonly StyledProperty<IBrush?> InfoBrushProperty = AvaloniaProperty.Register<SeverityPlot, IBrush?>(nameof(InfoBrush));
    static SeverityPlot() => AffectsRender<SeverityPlot>(CountsProperty, HighBrushProperty, MediumBrushProperty, LowBrushProperty, InfoBrushProperty);
    public IReadOnlyList<SeverityCountPresentation>? Counts { get => GetValue(CountsProperty); set => SetValue(CountsProperty, value); }
    public IBrush? HighBrush { get => GetValue(HighBrushProperty); set => SetValue(HighBrushProperty, value); }
    public IBrush? MediumBrush { get => GetValue(MediumBrushProperty); set => SetValue(MediumBrushProperty, value); }
    public IBrush? LowBrush { get => GetValue(LowBrushProperty); set => SetValue(LowBrushProperty, value); }
    public IBrush? InfoBrush { get => GetValue(InfoBrushProperty); set => SetValue(InfoBrushProperty, value); }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Counts is not { Count: > 0 } counts || Bounds.Width <= 0) return;
        var total = counts.Sum(item => item.Count);
        if (total <= 0) return;
        var position = 0d;
        foreach (var item in counts)
        {
            var width = Bounds.Width * item.Count / total;
            var brush = item.IsHigh ? HighBrush : item.IsMedium ? MediumBrush : item.IsLow ? LowBrush : InfoBrush;
            context.DrawRectangle(brush ?? Brushes.Gray, null, new Rect(position, 0, width, Bounds.Height));
            position += width;
        }
    }
}
