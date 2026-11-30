using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.25.5: la ruleta de pasos de una fase, como el tambor de una máquina tragamonedas. Muestra tres pasos del
/// catálogo del §2.25.1: el que se está haciendo en el centro, nítido, y el anterior arriba y el siguiente abajo,
/// más chicos, más apagados y desenfocados. El degradado de arriba y de abajo los desvanece contra el fondo.
/// </summary>
/// <remarks>
/// <para>
/// El control no sabe nada de fases ni de porcentajes: recibe los tres textos ya resueltos por
/// <see cref="ViewModels.Execution.ExecutionPhaseItem"/> y sólo los presenta. Cuando cambia el texto del centro
/// gira: el tambor sube una fila y la opacidad, el tamaño y el desenfoque de cada fila se interpolan con el
/// mismo tiempo y la misma curva que el llenado del anillo (<see cref="SharedAnimationTiming"/>), así el giro y
/// el anillo son un solo movimiento.
/// </para>
/// <para>
/// Con el mismo texto no hay giro: la ruleta sólo se mueve cuando una parte del anillo se cierra. Si la sacan
/// de pantalla a mitad del giro, el tambor vuelve a su lugar de reposo en vez de quedar a medio camino.
/// </para>
/// <para>
/// A91: el paso del centro se lee completo, en dos renglones y sin puntos suspensivos; los vecinos siguen en
/// una sola línea recortada, porque son decorativos. Las tres filas miden lo mismo para que el giro siga
/// siendo un solo desplazamiento.
/// </para>
/// </remarks>
public sealed class StepRoulette : UserControl
{
    /// <summary>
    /// A91: la altura de una fila del tambor. Tres filas dan la altura del control, y cada fila tiene el alto
    /// de dos renglones de <see cref="StepFontSize"/> (33,3 px), para que el paso del centro se lea completo
    /// sin recortarlo.
    /// </summary>
    internal const double RowHeight = 36d;

    /// <summary>
    /// A91: el tamaño del texto de los pasos. Doce y medio es el número más chico de la banda cómoda que
    /// todavía deja los 25 nombres del catálogo en dos renglones dentro de la columna de fase.
    /// </summary>
    internal const double StepFontSize = 12.5d;

    /// <summary>Los pasos que se ven a la vez: el anterior, el actual y el siguiente.</summary>
    private const int RowCount = 3;

    /// <summary>El tambor: sube una fila en cada giro y arrastra las tres filas que se ven.</summary>
    private readonly TranslateTransform _slide = new();

    /// <summary>Las tres filas del tambor, de arriba abajo, con la distancia de cada una al centro.</summary>
    private readonly Row[] _rows;

    /// <summary>El tambor ya mostró un paso: recién ahí un paso nuevo es un giro y no la primera colocación.</summary>
    private bool _hasShownAStep;

    /// <summary>El paso de arriba: el anterior al que se está haciendo.</summary>
    public static readonly DependencyProperty PreviousStepTextProperty = DependencyProperty.Register(
        nameof(PreviousStepText),
        typeof(string),
        typeof(StepRoulette),
        new PropertyMetadata(string.Empty, OnPreviousStepTextChanged));

    /// <summary>El paso del centro: el que se está haciendo. Es el que hace girar la ruleta al cambiar.</summary>
    public static readonly DependencyProperty CurrentStepTextProperty = DependencyProperty.Register(
        nameof(CurrentStepText),
        typeof(string),
        typeof(StepRoulette),
        new PropertyMetadata(string.Empty, OnCurrentStepTextChanged));

    /// <summary>El paso de abajo: el siguiente al que se está haciendo.</summary>
    public static readonly DependencyProperty NextStepTextProperty = DependencyProperty.Register(
        nameof(NextStepText),
        typeof(string),
        typeof(StepRoulette),
        new PropertyMetadata(string.Empty, OnNextStepTextChanged));

    /// <summary>El desplazamiento que se anima. Es privado: la vista lee <see cref="AnimatedOffset"/>.</summary>
    private static readonly DependencyProperty DrumOffsetProperty = DependencyProperty.Register(
        nameof(DrumOffset),
        typeof(double),
        typeof(StepRoulette),
        new FrameworkPropertyMetadata(0d, OnDrumOffsetChanged));

    /// <summary>Lo que le falta al tambor para llegar a su lugar de reposo: la fila que está subiendo.</summary>
    private static readonly DependencyPropertyKey AnimatedOffsetPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(AnimatedOffset),
        typeof(double),
        typeof(StepRoulette),
        new PropertyMetadata(0d));

    /// <summary>La salida de sólo lectura con la que la prueba mide el giro.</summary>
    public static readonly DependencyProperty AnimatedOffsetProperty = AnimatedOffsetPropertyKey.DependencyProperty;

    public StepRoulette()
    {
        _rows = [CreateRow(0, -1), CreateRow(1, 0), CreateRow(2, 1)];

        Grid drum = new() { RenderTransform = _slide };

        for (int row = 0; row < RowCount; row++)
        {
            drum.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
        }

        foreach (Row row in _rows)
        {
            drum.Children.Add(row.Label);
        }

        Height = RowCount * RowHeight;
        Content = new Grid
        {
            ClipToBounds = true,
            OpacityMask = FadeMask(),
            Children = { drum },
        };

        Rest();
        Unloaded += (_, _) => Rest();
    }

    /// <summary>El paso de arriba del tambor.</summary>
    public string PreviousStepText
    {
        get => (string)GetValue(PreviousStepTextProperty);
        set => SetValue(PreviousStepTextProperty, value);
    }

    /// <summary>El paso del centro del tambor.</summary>
    public string CurrentStepText
    {
        get => (string)GetValue(CurrentStepTextProperty);
        set => SetValue(CurrentStepTextProperty, value);
    }

    /// <summary>El paso de abajo del tambor.</summary>
    public string NextStepText
    {
        get => (string)GetValue(NextStepTextProperty);
        set => SetValue(NextStepTextProperty, value);
    }

    /// <summary>El desplazamiento del tambor: vale una fila al empezar el giro y cero cuando ya se centró.</summary>
    public double AnimatedOffset => (double)GetValue(AnimatedOffsetProperty);

    /// <summary>El desplazamiento animado, del que sale <see cref="AnimatedOffset"/>.</summary>
    private double DrumOffset
    {
        get => (double)GetValue(DrumOffsetProperty);
        set => SetValue(DrumOffsetProperty, value);
    }

    /// <summary>El texto de la fila de arriba, para la prueba que comprueba que los tres textos llegan a su fila.</summary>
    internal TextBlock PreviousLabel => _rows[0].Label;

    /// <summary>El texto de la fila del centro.</summary>
    internal TextBlock CurrentLabel => _rows[1].Label;

    /// <summary>El texto de la fila de abajo.</summary>
    internal TextBlock NextLabel => _rows[2].Label;

    /// <summary>Una fila del tambor: su texto, su escala, su desenfoque y lo lejos que está del centro.</summary>
    private sealed record Row(TextBlock Label, ScaleTransform Scale, BlurEffect Blur, int Distance);

    /// <summary>
    /// §2.25.5: arranca el giro. El tambor sube una fila mientras cada paso pasa del aspecto que tenía una
    /// posición más abajo al que le toca, con el tiempo y la curva compartidos con el anillo.
    /// </summary>
    private void Turn()
    {
        double start = AnimatedOffset > 0d ? AnimatedOffset : RowHeight;

        // El tambor arranca una fila abajo y sube: el valor base y el publicado salen del mismo número, así un
        // giro que llega mientras el anterior todavía retiene su valor tampoco salta a medio camino.
        DrumOffset = start;
        ShowOffset(start);
        BeginAnimation(DrumOffsetProperty, Curve(start, 0d));

        foreach (Row row in _rows)
        {
            AnimateRow(row, StepRouletteVisual.For(row.Distance + 1), StepRouletteVisual.For(row.Distance));
        }
    }

    /// <summary>
    /// Deja el tambor quieto y cada fila con el aspecto de su distancia al centro. Es el estado al abrir la
    /// pantalla y el que queda si la sacan a mitad de un giro: nunca se queda a medio camino.
    /// </summary>
    private void Rest()
    {
        BeginAnimation(DrumOffsetProperty, null);
        DrumOffset = 0d;
        ShowOffset(0d);

        foreach (Row row in _rows)
        {
            StepRouletteVisual visual = StepRouletteVisual.For(row.Distance);

            row.Label.BeginAnimation(OpacityProperty, null);
            row.Label.Opacity = visual.Opacity;

            row.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            row.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            row.Scale.ScaleX = visual.Scale;
            row.Scale.ScaleY = visual.Scale;

            row.Blur.BeginAnimation(BlurEffect.RadiusProperty, null);
            row.Blur.Radius = visual.BlurRadius;
        }
    }

    /// <summary>
    /// §2.25.5 / A83: el paso nuevo se coloca en el centro, y sólo un paso que cambia hace girar la ruleta. El
    /// primero no gira porque no hay paso anterior del que venir: así el tambor queda con su fila nítida en el
    /// medio desde el primer dibujo, aunque los tres textos lleguen antes de que el control se muestre —que es
    /// como los recibe la pantalla—, en lugar de arrancar una fila más abajo.
    /// </summary>
    private void Place()
    {
        if (_hasShownAStep)
        {
            Turn();

            return;
        }

        _hasShownAStep = true;
        Rest();
    }

    /// <summary>Un paso va de un aspecto a otro con el tiempo y la curva que el anillo ya usa.</summary>
    private static void AnimateRow(Row row, StepRouletteVisual from, StepRouletteVisual to)
    {
        row.Label.BeginAnimation(OpacityProperty, Curve(from.Opacity, to.Opacity));
        row.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Curve(from.Scale, to.Scale));
        row.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Curve(from.Scale, to.Scale));
        row.Blur.BeginAnimation(BlurEffect.RadiusProperty, Curve(from.BlurRadius, to.BlurRadius));
    }

    /// <summary>La única curva y la única duración de la aplicación: no se inventan valores por control.</summary>
    private static DoubleAnimation Curve(double from, double to) =>
        new(from, to, SharedAnimationTiming.Duration)
        {
            EasingFunction = SharedAnimationTiming.Easing,
            FillBehavior = FillBehavior.HoldEnd,
        };

    /// <summary>Crea una fila con su texto, su escala y su desenfoque ya enganchados al tambor.</summary>
    private static Row CreateRow(int index, int distance)
    {
        ScaleTransform scale = new();
        BlurEffect blur = new();

        // A91: el paso que se está haciendo se lee en voz alta completo, así que envuelve en dos renglones y
        // no lleva puntos suspensivos. Los vecinos son decorativos: una sola línea, recortada con puntos.
        bool focused = distance == 0;

        TextBlock label = new()
        {
            FontSize = StepFontSize,
            TextAlignment = TextAlignment.Center,
            TextWrapping = focused ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = focused ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5d, 0.5d),
            RenderTransform = scale,
            Effect = blur,
        };

        Grid.SetRow(label, index);

        return new Row(label, scale, blur, distance);
    }

    /// <summary>El degradado de arriba y de abajo: el paso de los extremos se desvanece contra el fondo.</summary>
    private static Brush FadeMask()
    {
        Color transparent = Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF);

        LinearGradientBrush mask = new()
        {
            StartPoint = new Point(0d, 0d),
            EndPoint = new Point(0d, 1d),
        };

        mask.GradientStops.Add(new GradientStop(transparent, 0d));
        mask.GradientStops.Add(new GradientStop(Colors.White, 1d / RowCount));
        mask.GradientStops.Add(new GradientStop(Colors.White, (RowCount - 1d) / RowCount));
        mask.GradientStops.Add(new GradientStop(transparent, 1d));
        mask.Freeze();

        return mask;
    }

    private static void OnPreviousStepTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs args) =>
        ((StepRoulette)element).PreviousLabel.Text = TextOf(args.NewValue);

    private static void OnNextStepTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs args) =>
        ((StepRoulette)element).NextLabel.Text = TextOf(args.NewValue);

    /// <summary>Un paso nuevo en el centro es lo único que hace girar la ruleta.</summary>
    private static void OnCurrentStepTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        StepRoulette roulette = (StepRoulette)element;

        roulette.CurrentLabel.Text = TextOf(args.NewValue);
        roulette.Place();
    }

    /// <summary>El desplazamiento del tambor es el que mueve las filas: un solo valor, no dos.</summary>
    private static void OnDrumOffsetChanged(DependencyObject element, DependencyPropertyChangedEventArgs args) =>
        ((StepRoulette)element).ShowOffset((double)args.NewValue);

    /// <summary>Mueve el tambor y publica el mismo número en la salida de sólo lectura.</summary>
    private void ShowOffset(double offset)
    {
        _slide.Y = offset;
        SetValue(AnimatedOffsetPropertyKey, offset);
    }

    private static string TextOf(object? value) => value as string ?? string.Empty;
}
