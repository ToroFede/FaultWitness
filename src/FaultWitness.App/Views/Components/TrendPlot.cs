using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FaultWitness.App.Presentation;

namespace FaultWitness.App.Views.Components;

/// <summary>Draws aggregated incident buckets; accessible selection remains in the overlay and table.</summary>
public sealed class TrendPlot : Control
{
    public static readonly StyledProperty<IReadOnlyList<TrendBucketPresentation>?> BucketsProperty =
        AvaloniaProperty.Register<TrendPlot, IReadOnlyList<TrendBucketPresentation>?>(nameof(Buckets));
    public static readonly StyledProperty<TrendBucketPresentation?> SelectionProperty =
        AvaloniaProperty.Register<TrendPlot, TrendBucketPresentation?>(nameof(Selection));
    public TrendBucketPresentation? Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }
    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<TrendPlot, IBrush?>(nameof(GridBrush));
    public static readonly StyledProperty<IBrush?> BarBrushProperty = AvaloniaProperty.Register<TrendPlot, IBrush?>(nameof(BarBrush));
    public static readonly StyledProperty<IBrush?> ProblemBrushProperty = AvaloniaProperty.Register<TrendPlot, IBrush?>(nameof(ProblemBrush));
    public static readonly StyledProperty<IBrush?> AttentionBrushProperty = AvaloniaProperty.Register<TrendPlot, IBrush?>(nameof(AttentionBrush));
    public static readonly StyledProperty<IBrush?> LabelBrushProperty = AvaloniaProperty.Register<TrendPlot, IBrush?>(nameof(LabelBrush));
    static TrendPlot() => AffectsRender<TrendPlot>(BucketsProperty, SelectionProperty, GridBrushProperty, BarBrushProperty, LabelBrushProperty, ProblemBrushProperty, AttentionBrushProperty);
    public IReadOnlyList<TrendBucketPresentation>? Buckets { get => GetValue(BucketsProperty); set => SetValue(BucketsProperty, value); }
    public IBrush? GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public IBrush? BarBrush { get => GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public IBrush? ProblemBrush { get => GetValue(ProblemBrushProperty); set => SetValue(ProblemBrushProperty, value); }
    public IBrush? AttentionBrush { get => GetValue(AttentionBrushProperty); set => SetValue(AttentionBrushProperty, value); }

    private double AxisHeight => AxisTicks().Any(tick => tick.Row > 0) ? 38 : 24;
    private const int AxisLeft = 30;
    private (IReadOnlyList<TrendBucketPresentation>?, int, double, IBrush?) axisKey;
    private IReadOnlyList<Tick> ticks = [];

    internal sealed record Tick(int Index, FormattedText Label, double Left, int Row);

    internal IReadOnlyList<Tick> AxisTicks()
    {
        if (Buckets is not { Count: > 0 } buckets || Bounds.Width <= AxisLeft) return [];
        var selected = buckets.FirstOrDefault(b => b.IsSelected)?.Index ?? -1;
        var key = (buckets, selected, Bounds.Width, LabelBrush);
        if (axisKey == key) return ticks;
        axisKey = key;

        var width = Bounds.Width - AxisLeft;
        var slot = width / buckets.Count;
        var result = new List<Tick>();
        // Reserve room for the selected interval and actual incidents before adding calendar ticks.
        foreach (var bucket in buckets.OrderByDescending(b => b.IsSelected)
                     .ThenBy(b => b.AxisPriority is { } priority ? (int)priority : int.MaxValue)
                     .ThenByDescending(b => b.Index == 0 || b.Index == buckets.Count - 1)
                     .ThenBy(b => b.Index % 2).ThenBy(b => b.Index))
        {
            var important = bucket.IsSelected || bucket.Count > 0;
            if (!important && bucket.Index != buckets.Count - 1 && bucket.Index % 2 != 0) continue;
            FormattedText Measure(string value) => new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, weight: important ? FontWeight.SemiBold : FontWeight.Normal),
                12, LabelBrush ?? Brushes.Gray);
            bool TryPlace(FormattedText label)
            {
                if (label.Width > width) return false;
                var center = AxisLeft + (bucket.Index + 0.5) * slot;
                var x = Math.Clamp(center - label.Width / 2, AxisLeft, Bounds.Width - label.Width);
                for (var row = 0; row <= (important ? 1 : 0); row++)
                {
                    if (result.Any(t => t.Row == row && t.Left < x + label.Width + 6 && x < t.Left + t.Label.Width + 6))
                        continue;
                    result.Add(new Tick(bucket.Index, label, x, row));
                    return true;
                }
                return false;
            }

            if (bucket.RangeAxisLabel is { } range && TryPlace(Measure(range))) continue;
            TryPlace(Measure(bucket.AxisLabel));
        }
        return ticks = result;
    }

    private static double Scale(IReadOnlyList<TrendBucketPresentation> buckets) =>
        Math.Max(2, Math.Ceiling(buckets.Max(bucket => bucket.Count) / 2d) * 2);

    internal Point? Anchor(int index)
    {
        if (Buckets is not { Count: > 0 } buckets || index < 0 || index >= buckets.Count || Bounds.Width <= 32 || Bounds.Height <= AxisHeight + 8) return null;
        return new Point(30 + (index + 0.5) * (Bounds.Width - 30) / buckets.Count,
            Bounds.Height - AxisHeight - (Bounds.Height - AxisHeight - 8) * buckets[index].Count / Scale(buckets));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Buckets is not { Count: > 0 } buckets || Bounds.Width <= 32 || Bounds.Height <= AxisHeight + 8) return;
        var maximum = Scale(buckets);
        var left = 30d;
        var top = 8d;
        var bottom = Bounds.Height - AxisHeight;
        var plotHeight = bottom - top;
        var width = Bounds.Width - left;
        var gridPen = new Pen(GridBrush ?? Brushes.Gray, 1);
        var labelBrush = LabelBrush ?? Brushes.Gray;
        for (var i = 0; i <= 2; i++)
        {
            var y = top + plotHeight * i / 2;
            context.DrawLine(gridPen, new Point(left, y), new Point(Bounds.Width, y));
            var value = maximum * (2 - i) / 2;
            var label = new FormattedText(value.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, Typeface.Default, 12, labelBrush);
            context.DrawText(label, new Point(0, Math.Max(0, y - 8)));
        }
        foreach (var tick in AxisTicks())
        {
            var y = bottom + 3 + tick.Row * 16;
            context.DrawText(tick.Label, new Point(tick.Left, y));
        }
        var slot = width / buckets.Count;
        for (var i = 0; i < buckets.Count; i++)
        {
            var x = left + (i + 0.5) * slot;
            var selected = buckets[i].IsSelected && slot >= 16;
            if (selected)
            {
                using (context.PushOpacity(0.10))
                    context.DrawRectangle(BarBrush, null, new Rect(x - slot / 2 + 3, 4, slot - 6, bottom - 4), 6, 6);
                context.DrawRectangle(null, new Pen(BarBrush ?? Brushes.Gray, 1),
                    new Rect(x - slot / 2 + 3, 4, slot - 6, bottom - 4), 6, 6);
            }
            if (!selected && buckets[i].Count <= 0) continue;
            var barWidth = Math.Min(38, slot * 0.48);
            var height = plotHeight * buckets[i].Count / maximum;
            var brush = buckets[i].HighestPriority switch
            {
                AttentionLevel.Attention => ProblemBrush,
                AttentionLevel.Knowing => AttentionBrush,
                _ => BarBrush
            };
            var radius = Math.Min(5, Math.Min(barWidth, height) / 2);
            var bounds = new Rect(x - barWidth / 2, bottom - height, barWidth, height);
            if (height > 0) context.DrawRectangle(brush ?? Brushes.Gray, null, bounds, radius, radius);
            if (selected)
            {
                var point = new Point(x, bounds.Top);
                context.DrawEllipse(null, new Pen(BarBrush ?? Brushes.Gray, 1), point, 7, 7);
                context.DrawEllipse(BarBrush ?? Brushes.Gray, null, point, 4, 4);
            }
        }
    }
}
