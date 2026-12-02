using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.29 (spec 0.29, «Leer y vaciar las bitácoras», regla 2): cada línea se pinta según su severidad. La
/// información en el color normal, las advertencias en ámbar y los errores en rojo; en la bitácora de
/// inconsistencias todo va en ámbar porque todo lo que hay ahí es una inconsistencia.
/// </summary>
/// <remarks>
/// La prueba mide el color que el control resuelve y aplica al párrafo que se dibuja, no un texto: un cambio de
/// paleta que deje dos severidades con el mismo color tiene que hacerla fallar.
/// </remarks>
public sealed class LogPanelColorTests
{
    private const string InfoLine =
        "2026-11-07 09:15:00 | INFO | Fase 1 · BASE leída: hoja «AGOSTO», 10 filas.";

    private const string WarningLine =
        "2026-11-07 09:15:01 | AVISO | Fase 2 · cruce: 2 grupos en la PLANILLA; sin tocar: 1.";

    private const string ErrorLine =
        "2026-11-07 09:15:02 | ERROR | No se pudo leer un libro de la fase 1 — la hoja no existe.";

    private static readonly Color Amber = Color.FromRgb(0xB4, 0x53, 0x09);

    private static readonly Color Red = Color.FromRgb(0xC4, 0x2B, 0x1C);

    private static readonly Color Normal = Color.FromRgb(0x1F, 0x1F, 0x1F);

    [Fact]
    public void A_warning_line_and_an_error_line_are_painted_with_different_brushes()
    {
        StaTest.Run(() =>
        {
            string text = string.Join(Environment.NewLine, InfoLine, WarningLine, ErrorLine);
            CopyableTextView view = new()
            {
                Text = text,
                Coloring = LogColoring.BySeverity,
                IsMonospaced = true,
            };

            Realize(view);

            Paragraph[] lines = Paragraphs(view);

            Assert.Equal(3, lines.Length);

            // La información va en el color normal; el aviso en ámbar; el error en rojo.
            Assert.Equal(Normal, ColorOf(lines[0]));
            Assert.Equal(Amber, ColorOf(lines[1]));
            Assert.Equal(Red, ColorOf(lines[2]));

            // Y ninguna severidad comparte el color de otra.
            Assert.NotEqual(ColorOf(lines[0]), ColorOf(lines[1]));
            Assert.NotEqual(ColorOf(lines[1]), ColorOf(lines[2]));
            Assert.NotEqual(ColorOf(lines[0]), ColorOf(lines[2]));

            // El copiar/pegar de siempre sigue disponible sobre las líneas pintadas.
            string? copied = null;

            view.ClipboardWriter = value =>
            {
                copied = value;

                return true;
            };

            Assert.True(view.CopyToClipboard());
            Assert.Equal(text, copied);
        });
    }

    [Fact]
    public void The_inconsistency_log_paints_every_line_amber()
    {
        StaTest.Run(() =>
        {
            string text = string.Join(
                Environment.NewLine,
                InfoLine,
                WarningLine,
                ErrorLine,
                "una línea sin formato de bitácora");

            CopyableTextView view = new()
            {
                Text = text,
                Coloring = LogColoring.AllWarnings,
                IsMonospaced = true,
            };

            Realize(view);

            Paragraph[] lines = Paragraphs(view);

            Assert.Equal(4, lines.Length);
            Assert.All(lines, line => Assert.Equal(Amber, ColorOf(line)));
        });
    }

    private static Color ColorOf(Paragraph paragraph)
    {
        SolidColorBrush brush = Assert.IsType<SolidColorBrush>(paragraph.Foreground);

        return brush.Color;
    }

    private static Paragraph[] Paragraphs(CopyableTextView view)
    {
        RichTextBox box = Assert.Single(FindVisualChildren<RichTextBox>(view));

        return [.. box.Document.Blocks.OfType<Paragraph>()];
    }

    private static void Realize(UserControl view)
    {
        view.Measure(new Size(800, 600));
        view.Arrange(new Rect(0, 0, 800, 600));
        view.UpdateLayout();
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
