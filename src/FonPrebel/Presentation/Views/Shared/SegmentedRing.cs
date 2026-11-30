using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.25.2 a §2.25.6: el anillo segmentado de una fase. Una parte por subproceso, todas iguales y con una
/// separación visible; las cumplidas se llenan en sentido horario desde las doce en punto con el color de la
/// rampa, las que faltan quedan en gris neutro y las cerradas por omisión en ámbar. El centro queda libre.
/// </summary>
/// <remarks>
/// <para>
/// Se dibuja a mano en <see cref="OnRender"/>: un arco por parte con <see cref="DrawingContext"/>, que es más
/// corto y más legible que acomodar un control de gráficas a una tarea de 44 px.
/// </para>
/// <para>
/// El relleno se anima sobre el conteo de partes cumplidas con el tiempo compartido del §2.25.5, así que la
/// parte nueva crece en vez de aparecer de un salto. Las dos salidas para la vista son
/// <see cref="AnimatedPercentText"/> y <see cref="ProgressBrush"/>: suben con el relleno y pintan el
/// porcentaje del centro con el mismo color de las partes cumplidas. La ruleta de pasos (A76) reúsa el mismo
/// tiempo desde <see cref="SharedAnimationTiming"/>.
/// </para>
/// </remarks>
public sealed class SegmentedRing : FrameworkElement
{
    /// <summary>§2.25.2: el diámetro exterior de referencia, el del indicador de 44 px.</summary>
    private const double ReferenceDiameter = 44d;

    /// <summary>Grosor del trazo por omisión.</summary>
    private const double DefaultThickness = 5d;

    /// <summary>Las partes que faltan cumplir: gris neutro, el mismo tope inicial de la rampa.</summary>
    private static readonly Brush PendingBrush = FrozenBrush(ExecutionLabels.ProgressColor(0d));

    /// <summary>Las partes cerradas por omisión: ámbar, para que una fase cerrada por omisión se lea como tal.</summary>
    private static readonly Brush OmittedBrush = FrozenBrush(ExecutionLabels.OmittedRingColor);

    /// <summary>Las partes de una fase en problemas: el mismo color de error de la aplicación.</summary>
    private static readonly Brush FailedBrush = FrozenBrush(ExecutionLabels.FailedRingColor);

    /// <summary>Partes del anillo: una por subproceso de la fase, según el catálogo del §2.25.1.</summary>
    public static readonly DependencyProperty SegmentCountProperty = DependencyProperty.Register(
        nameof(SegmentCount),
        typeof(int),
        typeof(SegmentedRing),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender, OnSegmentCountChanged),
        value => (int)value >= 0);

    /// <summary>Partes cumplidas de la fase: se llenan primero, en el orden de ejecución.</summary>
    public static readonly DependencyProperty ClosedCountProperty = DependencyProperty.Register(
        nameof(ClosedCount),
        typeof(int),
        typeof(SegmentedRing),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender, OnClosedCountChanged),
        value => (int)value >= 0);

    /// <summary>Partes cerradas por omisión: cuentan como cumplidas y se marcan en ámbar (§2.25.3).</summary>
    public static readonly DependencyProperty OmittedCountProperty = DependencyProperty.Register(
        nameof(OmittedCount),
        typeof(int),
        typeof(SegmentedRing),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender),
        value => (int)value >= 0);

    /// <summary>La fase está en problemas: las partes cumplidas se pintan con el color de error (§2.25.6).</summary>
    public static readonly DependencyProperty FailedProperty = DependencyProperty.Register(
        nameof(Failed),
        typeof(bool),
        typeof(SegmentedRing),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Grosor del trazo del anillo, en píxeles.</summary>
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness),
        typeof(double),
        typeof(SegmentedRing),
        new FrameworkPropertyMetadata(DefaultThickness, FrameworkPropertyMetadataOptions.AffectsRender),
        value => (double)value > 0d);

    /// <summary>El conteo animado: es lo que crece y lo que se dibuja, no el conteo que llega por enlace.</summary>
    private static readonly DependencyProperty AnimatedClosedProperty = DependencyProperty.Register(
        nameof(AnimatedClosed),
        typeof(double),
        typeof(SegmentedRing),
        new FrameworkPropertyMetadata(
            0d,
            FrameworkPropertyMetadataOptions.AffectsRender,
            OnAnimatedClosedChanged));

    private static readonly DependencyPropertyKey AnimatedPercentTextPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(AnimatedPercentText),
        typeof(string),
        typeof(SegmentedRing),
        new PropertyMetadata("0"));

    private static readonly DependencyPropertyKey ProgressBrushPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ProgressBrush),
        typeof(Brush),
        typeof(SegmentedRing),
        new PropertyMetadata(PendingBrush));

    /// <summary>Las dos salidas de sólo lectura, declaradas para que la vista se enlace a ellas.</summary>
    public static readonly DependencyProperty AnimatedPercentTextProperty = AnimatedPercentTextPropertyKey.DependencyProperty;

    /// <inheritdoc cref="AnimatedPercentTextProperty" />
    public static readonly DependencyProperty ProgressBrushProperty = ProgressBrushPropertyKey.DependencyProperty;

    /// <summary>Partes del anillo.</summary>
    public int SegmentCount
    {
        get => (int)GetValue(SegmentCountProperty);
        set => SetValue(SegmentCountProperty, value);
    }

    /// <summary>Partes cumplidas.</summary>
    public int ClosedCount
    {
        get => (int)GetValue(ClosedCountProperty);
        set => SetValue(ClosedCountProperty, value);
    }

    /// <summary>Partes cerradas por omisión.</summary>
    public int OmittedCount
    {
        get => (int)GetValue(OmittedCountProperty);
        set => SetValue(OmittedCountProperty, value);
    }

    /// <summary>La fase está en problemas.</summary>
    public bool Failed
    {
        get => (bool)GetValue(FailedProperty);
        set => SetValue(FailedProperty, value);
    }

    /// <summary>Grosor del trazo.</summary>
    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    /// <summary>El porcentaje del centro en texto español, sin el símbolo y con coma decimal: sube con el llenado.</summary>
    public string AnimatedPercentText => (string)GetValue(AnimatedPercentTextProperty);

    /// <summary>El color de la rampa para el avance de la fase: el mismo del anillo y del porcentaje.</summary>
    public Brush ProgressBrush => (Brush)GetValue(ProgressBrushProperty);

    private double AnimatedClosed => (double)GetValue(AnimatedClosedProperty);

    /// <summary>Sin tamaño impuesto el anillo se queda con el diámetro de referencia (§2.25.2).</summary>
    protected override Size MeasureOverride(Size availableSize) =>
        new(
            double.IsInfinity(availableSize.Width) ? ReferenceDiameter : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? ReferenceDiameter : availableSize.Height);

    /// <summary>Dibuja el gris de todas las partes y, encima, lo cumplido: primero en el orden de ejecución.</summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        int segments = SegmentCount;
        double size = Math.Min(ActualWidth, ActualHeight);

        if (segments <= 0 || size <= 0d)
        {
            return;
        }

        double center = size / 2d;
        double radius = SegmentedRingGeometry.RadiusFor(segments, (size - Thickness) / 2d);
        double sweep = SegmentedRingGeometry.SweepDegrees(segments);
        double gap = SegmentedRingGeometry.GapDegrees(segments);
        double filled = Math.Clamp(AnimatedClosed, 0d, segments);

        for (int index = 0; index < segments; index++)
        {
            double start = index * sweep;
            double end = ((index + 1) * sweep) - gap;

            DrawPart(drawingContext, PendingBrush, center, radius, start, end);
        }

        Brush progressBrush = FrozenBrush(ExecutionLabels.ProgressColor(filled / segments));

        for (int index = 0; index < segments && filled > index; index++)
        {
            double portion = Math.Min(1d, filled - index);
            double start = index * sweep;
            double end = (index * sweep) + (sweep * portion) - (portion >= 1d ? gap : 0d);

            if (end > start)
            {
                DrawPart(drawingContext, BrushFor(index, progressBrush), center, radius, start, end);
            }
        }
    }

    /// <summary>Una parte se pinta llena, omitida en ámbar o roja si la fase está en problemas.</summary>
    private Brush BrushFor(int index, Brush progressBrush)
    {
        if (Failed)
        {
            return FailedBrush;
        }

        int omitted = Math.Clamp(OmittedCount, 0, ClosedCount);

        return index >= ClosedCount - omitted ? OmittedBrush : progressBrush;
    }

    /// <summary>Un arco del círculo con puntas redondeadas, que es lo que deja ver la separación entre partes.</summary>
    private void DrawPart(DrawingContext drawingContext, Brush brush, double center, double radius, double from, double to)
    {
        Point start = SegmentedRingGeometry.PointAt(center, center, radius, from);
        Point end = SegmentedRingGeometry.PointAt(center, center, radius, to);

        StreamGeometry arc = new();

        using (StreamGeometryContext context = arc.Open())
        {
            context.BeginFigure(start, isFilled: false, isClosed: false);
            context.ArcTo(
                end,
                new Size(radius, radius),
                0d,
                isLargeArc: to - from > 180d,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
        }

        arc.Freeze();

        drawingContext.DrawGeometry(null, new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }

    /// <summary>Un conteo nuevo se anima desde donde está: la parte nueva crece, no aparece de golpe.</summary>
    private static void OnClosedCountChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        SegmentedRing ring = (SegmentedRing)element;
        double target = ring.ClosedCount;

        if (ring.AnimatedClosed.Equals(target))
        {
            return;
        }

        ring.BeginAnimation(
            AnimatedClosedProperty,
            new DoubleAnimation(target, SharedAnimationTiming.Duration)
            {
                EasingFunction = SharedAnimationTiming.Easing,
                FillBehavior = FillBehavior.HoldEnd,
            });
    }

    private static void OnSegmentCountChanged(DependencyObject element, DependencyPropertyChangedEventArgs args) =>
        ((SegmentedRing)element).Announce();

    private static void OnAnimatedClosedChanged(DependencyObject element, DependencyPropertyChangedEventArgs args) =>
        ((SegmentedRing)element).Announce();

    /// <summary>Publica el número y el color que suben con el llenado; son las salidas que enlaza la vista.</summary>
    private void Announce()
    {
        double fraction = SegmentCount <= 0 ? 0d : Math.Clamp(AnimatedClosed, 0d, SegmentCount) / SegmentCount;

        SetValue(AnimatedPercentTextPropertyKey, ExecutionLabels.PercentText(fraction));
        SetValue(ProgressBrushPropertyKey, FrozenBrush(ExecutionLabels.ProgressColor(fraction)));
    }

    private static Brush FrozenBrush(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();

        return brush;
    }
}
