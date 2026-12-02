using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;
using Card = Wpf.Ui.Controls.Card;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// A89: las tres bitácoras se leen una debajo de la otra, a todo el ancho de la tarjeta, y no como tres columnas
/// angostas. Esta prueba mide la pantalla de verdad en un hilo STA: dónde queda cada panel, cuánto mide, y que
/// cada uno conserve su título, su contador y su botón de copiar.
/// </summary>
public sealed class LogsPanelsStackTests
{
    /// <summary>La pantalla del analista: 1366x768 es el tamaño con el que revisa las bitácoras.</summary>
    private const double ViewWidth = 1366d;

    private const double ViewHeight = 768d;

    private static readonly string[] Titles = ["execution.log", "errors.log", "inconsistencias.log"];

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

    [Fact]
    public void Each_panel_leaves_room_for_several_lines_and_the_three_fit_at_1366x768()
    {
        (double[] Heights, double[] Lines, double Bottom) measured = StaTest.Run(() =>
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

            return (cards.Select(card => card.ActualHeight).ToArray(), lines, bottom);
        });

        // Los tres paneles miden lo mismo: una sola medida repartida en tres, no tres caprichos.
        Assert.All(
            measured.Heights,
            height => Assert.Equal(measured.Heights[0], height, 3));

        // Cada panel deja ver al menos seis renglones completos: la bitácora se lee, no se adivina.
        Assert.All(
            measured.Lines,
            lines => Assert.True(lines >= 6d, $"Sólo se ven {lines} renglones en un panel."));

        // Y los tres juntos no empujan la página: el último termina dentro de la ventana.
        Assert.True(
            measured.Bottom <= ViewHeight,
            $"La última bitácora termina en {measured.Bottom} y la ventana mide {ViewHeight}.");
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
