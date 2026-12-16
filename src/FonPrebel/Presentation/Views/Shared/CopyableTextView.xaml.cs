using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Appearance;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>Cómo se pinta cada línea de una bitácora (§2.29, spec 0.29, regla 2).</summary>
public enum LogColoring
{
    /// <summary>Texto de un solo color, como cualquier texto copiable.</summary>
    None,

    /// <summary>Cada línea según su severidad: información normal, aviso ámbar y error rojo.</summary>
    BySeverity,

    /// <summary>Todas las líneas en ámbar, porque todo lo que hay es una inconsistencia.</summary>
    AllWarnings,
}

/// <summary>
/// Texto de sólo lectura que el analista puede seleccionar y copiar, con su propio botón de copiar.
/// </summary>
/// <remarks>
/// <para>
/// Reemplaza a los <see cref="TextBlock"/> y a las cajas de texto con manejadores de copia propios: la copia
/// —la selección si hay una, si no todo el texto— está implementada una sola vez, aquí.
/// </para>
/// <para>
/// Un portapapeles tomado por otro programa no rompe la pantalla: la copia se pierde y nada más.
/// </para>
/// </remarks>
public partial class CopyableTextView : UserControl
{
    /// <summary>Texto exacto del tooltip del botón de copiar.</summary>
    public const string CopyToolTip = "Copia la selección. Si no hay ninguna, copia todo.";

    /// <summary>Nombre accesible por omisión cuando la pantalla no fija uno.</summary>
    public const string DefaultAccessibleName = "Texto copiable";

    private static readonly FontFamily MonospaceFont = new("Consolas");
    private static readonly FontFamily ProportionalFont = new("Segoe UI");

    public static readonly DependencyProperty ColoringProperty = DependencyProperty.Register(
        nameof(Coloring),
        typeof(LogColoring),
        typeof(CopyableTextView),
        new PropertyMetadata(LogColoring.None, OnColoringChanged));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(CopyableTextView),
        new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText),
        typeof(string),
        typeof(CopyableTextView),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsMonospacedProperty = DependencyProperty.Register(
        nameof(IsMonospaced),
        typeof(bool),
        typeof(CopyableTextView),
        new PropertyMetadata(false, OnIsMonospacedChanged));

    public static readonly DependencyProperty WrappingProperty = DependencyProperty.Register(
        nameof(Wrapping),
        typeof(TextWrapping),
        typeof(CopyableTextView),
        new PropertyMetadata(TextWrapping.NoWrap, OnWrappingChanged));
    public static readonly DependencyProperty VerticalScrollBarProperty = DependencyProperty.Register(
        nameof(VerticalScrollBar),
        typeof(ScrollBarVisibility),
        typeof(CopyableTextView),
        new PropertyMetadata(ScrollBarVisibility.Auto));

    public static readonly DependencyProperty HorizontalScrollBarProperty = DependencyProperty.Register(
        nameof(HorizontalScrollBar),
        typeof(ScrollBarVisibility),
        typeof(CopyableTextView),
        new PropertyMetadata(ScrollBarVisibility.Auto, OnHorizontalScrollBarChanged));

    public static readonly DependencyProperty FollowNewestProperty = DependencyProperty.Register(
        nameof(FollowNewest), typeof(bool), typeof(CopyableTextView), new PropertyMetadata(false, OnFollowNewestChanged));

    /// <summary>
    /// La barra que el cuadro de texto usa de verdad: la pedida, salvo que el texto se ajuste, cuando no hay
    /// líneas largas que recorrer y queda desactivada.
    /// </summary>
    private static readonly DependencyPropertyKey EffectiveHorizontalScrollBarPropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(EffectiveHorizontalScrollBar),
            typeof(ScrollBarVisibility),
            typeof(CopyableTextView),
            new PropertyMetadata(ScrollBarVisibility.Auto));

    public static readonly DependencyProperty EffectiveHorizontalScrollBarProperty =
        EffectiveHorizontalScrollBarPropertyKey.DependencyProperty;

    public CopyableTextView()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        CopyButton.ToolTip = CopyToolTip;

        if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(this)))
        {
            AutomationProperties.SetName(this, DefaultAccessibleName);
        }

        ApplyMonospace(IsMonospaced);
        ApplyWrapping(Wrapping);
        ApplyColoring();
        UpdateEmptyText();
    }

    /// <summary>Cuándo se muestra la barra de desplazamiento vertical. Los logs la quieren siempre visible.</summary>
    public ScrollBarVisibility VerticalScrollBar
    {
        get => (ScrollBarVisibility)GetValue(VerticalScrollBarProperty);
        set => SetValue(VerticalScrollBarProperty, value);
    }

    /// <summary>
    /// Cuándo se muestra la barra de desplazamiento horizontal. Por omisión es automática, como siempre; los
    /// logs la piden siempre visible. Con el texto ajustado no hay líneas largas que recorrer y se desactiva.
    /// </summary>
    public ScrollBarVisibility HorizontalScrollBar
    {
        get => (ScrollBarVisibility)GetValue(HorizontalScrollBarProperty);
        set => SetValue(HorizontalScrollBarProperty, value);
    }

    /// <summary>La barra horizontal efectiva del cuadro de texto; la vista se enlaza a esta.</summary>
    public ScrollBarVisibility EffectiveHorizontalScrollBar =>
        (ScrollBarVisibility)GetValue(EffectiveHorizontalScrollBarProperty);

    /// <summary>Cómo se pinta cada línea: sin color, por severidad o toda en ámbar.</summary>
    public LogColoring Coloring
    {
        get => (LogColoring)GetValue(ColoringProperty);
        set => SetValue(ColoringProperty, value);
    }

    /// <summary>Texto que se muestra.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Mensaje que se ve mientras no hay texto.</summary>
    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    /// <summary>Verdadero para mostrar el texto con una tipografía de ancho fijo.</summary>
    public bool IsMonospaced
    {
        get => (bool)GetValue(IsMonospacedProperty);
        set => SetValue(IsMonospacedProperty, value);
    }

    /// <summary>Modo de ajuste de línea del texto.</summary>
    public TextWrapping Wrapping
    {
        get => (TextWrapping)GetValue(WrappingProperty);
        set => SetValue(WrappingProperty, value);
    }

    /// <summary>Sigue el último registro: cada cambio de texto baja la vista al final (§2.14, S70).</summary>
    public bool FollowNewest
    {
        get => (bool)GetValue(FollowNewestProperty);
        set => SetValue(FollowNewestProperty, value);
    }

    /// <summary>El texto que se llevaría el portapapeles: la selección, o todo si no hay ninguna.</summary>
    public string TextToCopy
    {
        get
        {
            if (Coloring != LogColoring.None)
            {
                if (!ColoredView.Selection.IsEmpty)
                {
                    return new TextRange(ColoredView.Selection.Start, ColoredView.Selection.End).Text;
                }

                return Text ?? string.Empty;
            }

            return TextView.SelectionLength > 0
                ? TextView.SelectedText
                : Text ?? string.Empty;
        }
    }

    /// <summary>Lleva la vista al final del texto, como hace la pantalla de Logs con el último registro.</summary>
    public void ScrollToEnd()
    {
        if (Coloring != LogColoring.None)
        {
            ColoredView.ScrollToEnd();

            return;
        }

        TextView.ScrollToEnd();
    }

    /// <summary>
    /// Copia la selección del analista, o el texto completo cuando no eligió nada. Devuelve si se copió
    /// algo; sin texto no hay nada que copiar y no se llama al portapapeles.
    /// </summary>
    public bool CopyToClipboard()
    {
        string text = TextToCopy;

        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            return ClipboardWriter(text);
        }
        catch (COMException)
        {
            // Otro programa tiene tomado el portapapeles: se pierde la copia, no la pantalla.
            return false;
        }
    }

    /// <summary>
    /// Escritura del portapapeles. Las pruebas la reemplazan para no depender del portapapeles real de la
    /// máquina, que puede estar tomado por otro programa.
    /// </summary>
    internal Func<string, bool> ClipboardWriter { get; set; } = WriteToSystemClipboard;

    private static bool WriteToSystemClipboard(string text)
    {
        Clipboard.SetText(text);

        return true;
    }

    private void OnCopyClick(object sender, RoutedEventArgs eventArgs) => CopyToClipboard();

    private static void OnTextChanged(DependencyObject sender, DependencyPropertyChangedEventArgs eventArgs) =>
        ((CopyableTextView)sender).UpdateText();

    private static void OnColoringChanged(DependencyObject sender, DependencyPropertyChangedEventArgs eventArgs) =>
        ((CopyableTextView)sender).ApplyColoring();

    private static void OnIsMonospacedChanged(DependencyObject sender, DependencyPropertyChangedEventArgs eventArgs) =>
        ((CopyableTextView)sender).ApplyMonospace((bool)eventArgs.NewValue);

    private static void OnWrappingChanged(DependencyObject sender, DependencyPropertyChangedEventArgs eventArgs) =>
        ((CopyableTextView)sender).ApplyWrapping((TextWrapping)eventArgs.NewValue);

    private static void OnHorizontalScrollBarChanged(DependencyObject sender, DependencyPropertyChangedEventArgs eventArgs) =>
        ((CopyableTextView)sender).ApplyScrollBars();

    /// <summary>Al activar el seguimiento se pide el desplazamiento aunque el texto haya llegado antes.</summary>
    private static void OnFollowNewestChanged(DependencyObject sender, DependencyPropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.NewValue is true)
        {
            CopyableTextView view = (CopyableTextView)sender;
            view.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(view.ScrollToEnd));
        }
    }

    private void ApplyMonospace(bool monospaced)
    {
        FontFamily font = monospaced ? MonospaceFont : ProportionalFont;

        TextView.FontFamily = font;
        ColoredView.FontFamily = font;

        RenderLines();
    }

    private void ApplyWrapping(TextWrapping wrapping)
    {
        TextView.TextWrapping = wrapping;
        ApplyScrollBars();
    }

    /// <summary>
    /// Con el texto ajustado no hay líneas largas que recorrer: la barra horizontal queda desactivada. Sin
    /// ajuste manda la propiedad, así cada pantalla decide si pide la barra visible o la deja automática.
    /// </summary>
    private void ApplyScrollBars() =>
        SetValue(
            EffectiveHorizontalScrollBarPropertyKey,
            Wrapping == TextWrapping.NoWrap ? HorizontalScrollBar : ScrollBarVisibility.Disabled);

    private void UpdateEmptyText() =>
        EmptyTextBlock.Visibility = string.IsNullOrEmpty(Text) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Un cambio de texto actualiza el vacío y vuelve a pintar la bitácora si el modo lo pide.</summary>
    private void UpdateText()
    {
        UpdateEmptyText();
        RenderLines();
        if (FollowNewest)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ScrollToEnd));
        }
    }

    /// <summary>
    /// §2.29 (S77): al entrar en la pantalla se repinta con la paleta del tema vigente y se escucha el cambio de
    /// tema para repintar lo que ya está en pantalla; al salir se deja de escuchar.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs eventArgs)
    {
        ApplicationThemeManager.Changed -= OnApplicationThemeChanged;
        ApplicationThemeManager.Changed += OnApplicationThemeChanged;

        if (Coloring != LogColoring.None)
        {
            RenderLines();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs eventArgs) =>
        ApplicationThemeManager.Changed -= OnApplicationThemeChanged;

    private void OnApplicationThemeChanged(ApplicationTheme theme, Color accent) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (Coloring != LogColoring.None)
            {
                RenderLines();
            }
        }));

    /// <summary>
    /// S80/T28: el tema se decide por el color de texto real heredado del control (claro = tema oscuro); así
    /// sigue al tema aplicado aunque el aviso de cambio llegue antes de que los recursos se actualicen. Una
    /// hoja de estilo de las pruebas no trae tema: el texto heredado es oscuro y rige la paleta clara.
    /// </summary>
    private bool IsDarkTheme()
    {
        Color foreground = ColoredView.Foreground is SolidColorBrush brush ? brush.Color : Colors.Black;

        return LogLinePalette.IsDarkForeground(foreground);
    }

    /// <summary>
    /// Elige cuál de las dos cajas se ve: la de un solo color o la pintada por línea, y repinta cuando cambia el
    /// modo. El resto del control —la copia, las barras, el vacío— se comporta igual en los dos casos.
    /// </summary>
    private void ApplyColoring()
    {
        bool colored = Coloring != LogColoring.None;

        TextView.Visibility = colored ? Visibility.Collapsed : Visibility.Visible;
        ColoredView.Visibility = colored ? Visibility.Visible : Visibility.Collapsed;

        RenderLines();
    }

    /// <summary>
    /// Pinta una línea por párrafo con el color que le corresponde (§2.29, regla 2). Se conserva la selección y la
    /// copia del texto pintado; sin texto no se inventa un párrafo vacío que el analista pueda seleccionar.
    /// </summary>
    private void RenderLines()
    {
        if (Coloring == LogColoring.None)
        {
            return;
        }

        bool allWarnings = Coloring == LogColoring.AllWarnings;
        string text = Text ?? string.Empty;

        ColoredView.Document.Blocks.Clear();

        if (text.Length > 0)
        {
            bool dark = IsDarkTheme();

            foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                ColoredView.Document.Blocks.Add(new Paragraph(new Run(line))
                {
                    Margin = new Thickness(0),
                    Foreground = LogLinePalette.ForLine(line, allWarnings, dark),
                });
            }
        }

        ColoredView.Document.PagePadding = new Thickness(0);
        ColoredView.Document.PageWidth = PageWidth(text);
    }

    /// <summary>
    /// Ancho de página para que la línea más larga no se parta: así la barra horizontal sigue sirviendo y la
    /// bitácora se lee igual que en la caja de un solo color.
    /// </summary>
    private double PageWidth(string text)
    {
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Typeface typeface = new(
            ColoredView.FontFamily,
            ColoredView.FontStyle,
            ColoredView.FontWeight,
            ColoredView.FontStretch);
        double widest = 0d;

        foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            FormattedText formatted = new(
                line,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                ColoredView.FontSize,
                Brushes.Black,
                pixelsPerDip);

            widest = Math.Max(widest, formatted.WidthIncludingTrailingWhitespace);
        }

        return Math.Max(widest + 24d, 200d);
    }
}
