using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Layout;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;
using Card = Wpf.Ui.Controls.Card;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// A89 y §2.29 (spec 0.30, regla 2): las tres bitácoras se leen una debajo de la otra, a todo el ancho de la
/// tarjeta, y no como tres columnas angostas; cada panel tiene alto suficiente para leer y la pantalla se desplaza
/// cuando los tres no entran. Esta prueba mide la pantalla de verdad en un hilo STA: dónde queda cada panel, cuánto
/// mide, y que cada uno conserve su título, su contador y su botón de copiar.
/// </summary>
public sealed class LogsPanelsStackTests
{
    /// <summary>La pantalla del analista: 1366x768 es el tamaño con el que revisa las bitácoras.</summary>
    private const double ViewWidth = 1366d;

    private const double ViewHeight = 768d;

    /// <summary>Los nombres en español de la regla 1 (§2.29, spec 0.30), en el orden de la pantalla.</summary>
    private static readonly string[] Titles = ["ejecucion.log", "errores.log", "inconsistencias.log"];

    [Fact]
    public void The_three_panels_are_stacked_one_under_the_other_at_full_width_and_keep_their_header()
    {
        (Placement[] Panels, PanelSet Content) measured = StaTest.Run(() =>
        {
            LogsView view = Shown(ViewWidth, ViewHeight);

            return (PanelsOf(view), BranchesOf(view));
        });

        Placement[] panels = measured.Panels;

        Assert.Equal(3, panels.Length);

        // Una sola columna: todos arrancan en la misma coordenada horizontal y miden lo mismo de ancho.
        Assert.All(panels, panel => Assert.Equal(panels[0].Left, panel.Left, 3));
        Assert.All(panels, panel => Assert.Equal(panels[0].Width, panel.Width, 3));

        // Apilados: cada uno empieza después de que termina el anterior.
        Assert.True(
            panels[1].Top >= panels[0].Top + panels[0].Height,
            $"Los dos primeros paneles se pisan: el primero termina en {panels[0].Top + panels[0].Height} "
            + $"y el segundo empieza en {panels[1].Top}.");

        Assert.True(
            panels[2].Top >= panels[1].Top + panels[1].Height,
            $"El segundo y el tercer panel se pisan: el segundo termina en {panels[1].Top + panels[1].Height} "
            + $"y el tercero empieza en {panels[2].Top}.");

        // Y a todo el ancho: cada panel ocupa lo que mide la columna que lo contiene, no una tercera parte.
        Assert.All(
            panels,
            panel => Assert.True(
                Math.Abs(panel.Width - panel.ContainerWidth) < 1d,
                $"El panel mide {panel.Width} dentro de una columna de {panel.ContainerWidth}."));

        Assert.True(
            panels[0].ContainerWidth > 700d,
            $"La columna de los paneles mide {panels[0].ContainerWidth}: no es el ancho de la tarjeta.");

        // Misma cabecera de siempre y en el mismo orden: ejecución, errores, incongruencias.
        Assert.Equal(Titles, measured.Content.Titles);
        Assert.Equal(
            new[] { "ExecutionLineCount", "ErrorLineCount", "InconsistencyLineCount" },
            measured.Content.LineCounts);
        Assert.Equal(3, measured.Content.Logs);
        Assert.Equal(3, measured.Content.CopyButtons);
    }

    /// <summary>
    /// Regla 2: cada panel mide lo suficiente para leer varias líneas —no una ventanita de dos renglones— y, cuando
    /// los tres no entran en la pantalla, la página se desplaza en vertical en lugar de recortarlos.
    /// </summary>
    [Fact]
    public void Each_panel_is_tall_enough_to_read_and_the_page_scrolls_when_the_three_do_not_fit()
    {
        (double[] Heights, double[] Lines, double Bottom, PageBodyMode Mode, ScrollBarVisibility PageScroll) measured =
            StaTest.Run(() =>
            {
                LogsView view = Shown(ViewWidth, ViewHeight);
                Card[] cards = Cards(view).ToArray();
                double pixelsPerDip = VisualTreeHelper.GetDpi(cards[0]).PixelsPerDip;

                double[] lines = cards
                    .Select(card => Children<RichTextBox>(card).Single())
                    .Select(box => box.ActualHeight
                        / TextMeasure.LineHeight(box.FontFamily, box.FontSize, pixelsPerDip))
                    .ToArray();

                double bottom = cards
                    .Select(card => Top(card, view) + card.ActualHeight + card.Margin.Bottom)
                    .Max();

                PageLayout page = VisualTreeSearch.Find<PageLayout>(view).Single();
                ScrollViewer body = Assert.IsType<ScrollViewer>(page.Template.FindName("BodyScroll", page));

                return (
                    cards.Select(card => card.ActualHeight).ToArray(),
                    lines,
                    bottom,
                    page.BodyMode,
                    body.VerticalScrollBarVisibility);
            });

        // Los tres paneles miden lo mismo: una sola medida, no tres caprichos.
        Assert.All(
            measured.Heights,
            height => Assert.Equal(measured.Heights[0], height, 3));

        // Cada panel deja ver más de veinte renglones completos —medido, no estimado—: la bitácora se lee, no se
        // adivina. El umbral queda con holgura sobre lo medido para no depender de la tipografía del tema.
        Assert.All(
            measured.Lines,
            lines => Assert.True(lines >= 18d, $"Sólo se ven {lines} renglones en un panel."));

        Assert.All(
            measured.Heights,
            height => Assert.True(height >= 300d, $"El panel mide {height} de alto: no alcanza para leer."));

        // Con los tres paneles a ese alto no entran en 1366x768, así que el cuerpo de la página tiene que desplazarse.
        Assert.True(
            measured.Bottom > ViewHeight,
            $"La última bitácora termina en {measured.Bottom} y la ventana mide {ViewHeight}: el caso de la regla 2 " +
            "—los tres paneles no entran— no se está midiendo.");

        Assert.Equal(PageBodyMode.Scroll, measured.Mode);
        Assert.Equal(ScrollBarVisibility.Auto, measured.PageScroll);
    }

    /// <summary>Una pantalla de Logs medida y arreglada como la mide la ventana.</summary>
    private static LogsView Shown(double width, double height)
    {
        LogsView view = new();

        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0d, 0d, width, height));
        view.UpdateLayout();

        return view;
    }

    /// <summary>Dónde queda cada panel dentro de la pantalla y cuánto mide lo que lo contiene.</summary>
    private static Placement[] PanelsOf(LogsView view) =>
        Cards(view)
            .Select(card => new Placement(
                Top(card, view),
                Left(card, view),
                card.ActualWidth,
                card.ActualHeight,
                ((FrameworkElement)VisualTreeHelper.GetParent(card)).ActualWidth))
            .ToArray();

    /// <summary>Lo que cada panel conserva: el nombre de su bitácora, su contador, su caja y su botón.</summary>
    private static PanelSet BranchesOf(LogsView view)
    {
        string[] titles = Children<TextBlock>(view)
            .Where(title => title.Text.EndsWith(".log", StringComparison.Ordinal))
            .Select(title => title.Text)
            .ToArray();

        int logs = 0;
        int buttons = 0;
        List<string> counts = [];

        foreach (Card card in Cards(view))
        {
            CopyableTextView log = Assert.Single(Children<CopyableTextView>(card));

            Assert.Equal(Visibility.Visible, log.Visibility);
            Assert.True(log.IsMonospaced, "La bitácora se lee en tipografía monoespaciada.");

            // El botón de copiar vive dentro del control copiable: uno por panel.
            Assert.IsAssignableFrom<Button>(log.FindName("CopyButton"));

            string? counter = Children<TextBlock>(card)
                .Select(block => BindingOperations.GetBinding(block, TextBlock.TextProperty)?.Path.Path)
                .SingleOrDefault(path => path is not null && path.EndsWith("LineCount", StringComparison.Ordinal));

            Assert.NotNull(counter);

            counts.Add(counter);
            logs++;
            buttons++;
        }

        return new PanelSet(titles, counts.ToArray(), logs, buttons);
    }

    private static double Top(FrameworkElement element, FrameworkElement root) =>
        element.TransformToAncestor(root).Transform(new Point(0d, 0d)).Y;

    private static double Left(FrameworkElement element, FrameworkElement root) =>
        element.TransformToAncestor(root).Transform(new Point(0d, 0d)).X;

    private static IEnumerable<Card> Cards(DependencyObject root) => Children<Card>(root);

    private static IEnumerable<T> Children<T>(DependencyObject parent)
        where T : DependencyObject
    {
        foreach (object? child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is not DependencyObject node)
            {
                continue;
            }

            if (node is T match)
            {
                yield return match;
            }

            foreach (T nested in Children<T>(node))
            {
                yield return nested;
            }
        }
    }

    private sealed record Placement(double Top, double Left, double Width, double Height, double ContainerWidth);

    private sealed record PanelSet(string[] Titles, string[] LineCounts, int Logs, int CopyButtons);
}
