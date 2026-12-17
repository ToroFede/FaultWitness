using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FaultWitness.App.Views.Controls;

/// <summary>A recycled incident row with native text layout and no per-field bindings.</summary>
public sealed class IncidentRowSurface : Decorator
{
    private const double SeparatorHeight = 1;
    private readonly TextBlock title = new() { Classes = { "row-title" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock subject = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock assessment = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock metadata = new() { Classes = { "metadata" }, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel content;
    private Pen? guidePen;
    public static readonly StyledProperty<Thickness> InsetProperty = AvaloniaProperty.Register<IncidentRowSurface, Thickness>(nameof(Inset));
    public static readonly StyledProperty<double> LineSpacingProperty = AvaloniaProperty.Register<IncidentRowSurface, double>(nameof(LineSpacing));
    public static readonly StyledProperty<IBrush?> SeparatorBrushProperty = AvaloniaProperty.Register<IncidentRowSurface, IBrush?>(nameof(SeparatorBrush));
    public static readonly StyledProperty<IBrush?> PriorityBrushProperty = AvaloniaProperty.Register<IncidentRowSurface, IBrush?>(nameof(PriorityBrush));
    public static readonly StyledProperty<IBrush?> ContextBrushProperty = AvaloniaProperty.Register<IncidentRowSurface, IBrush?>(nameof(ContextBrush));
    public static readonly StyledProperty<IBrush?> GuideBrushProperty = AvaloniaProperty.Register<IncidentRowSurface, IBrush?>(nameof(GuideBrush));
    public static readonly StyledProperty<double> GuideWidthProperty = AvaloniaProperty.Register<IncidentRowSurface, double>(nameof(GuideWidth));

    static IncidentRowSurface() => AffectsRender<IncidentRowSurface>(InsetProperty, SeparatorBrushProperty,
        PriorityBrushProperty, ContextBrushProperty, GuideBrushProperty, GuideWidthProperty);

    public IncidentRowSurface()
    {
        content = new IncidentRowLayout { Children = { title, subject, assessment, metadata } };
        Child = content;
    }

    public AttentionLevel Priority { get; private set; } = AttentionLevel.Background;
    public Thickness Inset { get => GetValue(InsetProperty); set => SetValue(InsetProperty, value); }
    public double LineSpacing { get => GetValue(LineSpacingProperty); set => SetValue(LineSpacingProperty, value); }
    public IBrush? SeparatorBrush { get => GetValue(SeparatorBrushProperty); set => SetValue(SeparatorBrushProperty, value); }
    public IBrush? PriorityBrush { get => GetValue(PriorityBrushProperty); set => SetValue(PriorityBrushProperty, value); }
    public IBrush? ContextBrush { get => GetValue(ContextBrushProperty); set => SetValue(ContextBrushProperty, value); }
    public IBrush? GuideBrush { get => GetValue(GuideBrushProperty); set => SetValue(GuideBrushProperty, value); }
    public double GuideWidth { get => GetValue(GuideWidthProperty); set => SetValue(GuideWidthProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == InsetProperty)
        {
            var inset = Inset;
            Padding = new Thickness(inset.Left, inset.Top, inset.Right, inset.Bottom + SeparatorHeight);
        }
        else if (change.Property == LineSpacingProperty)
        {
            content.Spacing = LineSpacing;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        var row = DataContext as IncidentRow;
        title.Text = row?.Title;
        subject.Text = row?.Context;
        assessment.Text = row?.Assessment;
        metadata.Text = row is null ? null : MetadataFor(row);
        var priority = row?.Priority ?? AttentionLevel.Background;
        if (Priority != priority)
        {
            Priority = priority;
            InvalidateVisual();
        }
    }

    // Keep one set of text controls when a recycled row moves between widths.
    // The final child carries the date, priority and optional recurrence notes.
    private sealed class IncidentRowLayout : StackPanel
    {
        private const double SplitWidth = 680;
        private const double Gap = 24;
        private double textHeight;

        private static double NotesWidth(double width) => Math.Clamp(width * 0.34, 252, 358);

        protected override Size MeasureOverride(Size availableSize)
        {
            var width = availableSize.Width;
            if (width < SplitWidth || !double.IsFinite(width)) return base.MeasureOverride(availableSize);
            var side = NotesWidth(width);
            var limits = new Size(width - side - Gap, double.PositiveInfinity);
            textHeight = Spacing * 2;
            for (var index = 0; index < 3; index++)
            {
                var block = Children[index];
                block.Measure(limits);
                textHeight += block.DesiredSize.Height;
            }
            var notes = Children[3];
            notes.Measure(new Size(side, double.PositiveInfinity));
            return new Size(width, Math.Max(textHeight, notes.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (finalSize.Width < SplitWidth) return base.ArrangeOverride(finalSize);
            var side = NotesWidth(finalSize.Width);
            var width = finalSize.Width - side - Gap;
            var top = Math.Max(0, (finalSize.Height - textHeight) / 2);
            for (var index = 0; index < 3; index++)
            {
                var block = Children[index];
                var height = block.DesiredSize.Height;
                block.Arrange(new Rect(0, top, width, height));
                top += height + Spacing;
            }
            var notes = Children[3];
            notes.Arrange(new Rect(finalSize.Width - side, Math.Max(0, (finalSize.Height - notes.DesiredSize.Height) / 2),
                side, notes.DesiredSize.Height));
            return finalSize;
        }
    }

    private static string MetadataFor(IncidentRow row)
    {
        var text = row.Timestamp + "\n" + row.SummaryMetadata;
        if (row.HasRecurrence) text += "\n" + row.Recurrence;
        if (row.HasSharedReport) text += "\n" + row.SharedReport;
        if (row.HasDevelopmentContext) text += "\n" + row.DevelopmentContext;
        return text;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (SeparatorBrush is { } separator && Bounds.Height >= SeparatorHeight)
            context.DrawRectangle(separator, null, new Rect(0, Bounds.Height - SeparatorHeight, Bounds.Width, SeparatorHeight));
        var width = Math.Min(GuideWidth, Padding.Left / 2);
        var height = Bounds.Height - Padding.Top - Padding.Bottom;
        if (width <= 0 || height <= 0) return;

        var accent = Priority switch
        {
            AttentionLevel.Attention => PriorityBrush,
            AttentionLevel.Knowing => ContextBrush,
            _ => null
        };
        if (accent is not null)
        {
            var halfWidth = width / 2;
            context.DrawRectangle(accent, null, new Rect((Padding.Left - width) / 2, Padding.Top, width, height), halfWidth, halfWidth);
        }

        if (GuideBrush is { } guide && Padding.Right >= width * 2)
        {
            if (!ReferenceEquals(guidePen?.Brush, guide)) guidePen = new Pen(guide, 1);
            var x = Bounds.Width - Padding.Right / 2;
            var y = Bounds.Height / 2;
            var left = x - width / 2;
            var right = x + width / 2;
            context.DrawLine(guidePen!, new Point(left, y - width), new Point(right, y));
            context.DrawLine(guidePen!, new Point(right, y), new Point(left, y + width));
        }
    }
}
