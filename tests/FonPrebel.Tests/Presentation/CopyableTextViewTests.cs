using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A62: el analista quiere seleccionar y copiar una línea concreta del mini-log de Conexiones y del
/// informe de Ejecución, no sólo el registro completo. El control compartido es el único lugar donde vive
/// esa copia: muestra el texto en una caja de sólo lectura seleccionable y copia la selección, o todo el
/// texto cuando no hay ninguna.
/// </summary>
public sealed class CopyableTextViewTests
{
    /// <summary>Texto literal pedido para el tooltip del botón de copiar.</summary>
    private const string ExpectedToolTip = "Copia la selección. Si no hay ninguna, copia todo.";

    private static readonly string TwoLines = "primera línea" + Environment.NewLine + "segunda línea";

    [Fact]
    public void The_text_is_shown_in_a_read_only_box_that_can_be_selected_and_copied_from()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = TwoLines };

            Realize(view);

            TextBox box = Assert.Single(FindVisualChildren<TextBox>(view));

            Assert.True(box.IsReadOnly, "el texto se muestra, no se edita.");
            Assert.Equal(TwoLines, box.Text);
            Assert.True(box.Focusable, "el analista tiene que poder entrar al texto con el teclado.");

            // Sin selección no se copia la caja entera: el texto completo es el respaldo del botón.
            box.Select(0, 7);

            Assert.Equal("primera", box.SelectedText);
            Assert.Equal("primera", view.TextToCopy);

            Assert.False(
                string.IsNullOrWhiteSpace(AutomationProperties.GetName(box)),
                "la caja de texto necesita nombre accesible.");
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(view)));
        });
    }

    [Fact]
    public void Copying_without_a_selection_takes_the_whole_text()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = TwoLines };
            string? copied = null;

            view.ClipboardWriter = text =>
            {
                copied = text;

                return true;
            };

            Realize(view);

            Assert.True(view.CopyToClipboard());
            Assert.Equal(TwoLines, copied);
        });
    }

    [Fact]
    public void Copying_with_a_selection_takes_only_the_selection()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = TwoLines };
            string? copied = null;

            view.ClipboardWriter = text =>
            {
                copied = text;

                return true;
            };

            Realize(view);

            TextBox box = Assert.Single(FindVisualChildren<TextBox>(view));
            box.Select(0, 7);

            Assert.True(view.CopyToClipboard());
            Assert.Equal("primera", copied);
        });
    }

    [Fact]
    public void A_busy_clipboard_does_not_break_the_screen()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = TwoLines };

            view.ClipboardWriter = _ => throw new COMException("El portapapeles está tomado por otro programa.");

            Realize(view);

            // Otro programa puede tener el portapapeles tomado: se pierde la copia, no la pantalla.
            Assert.False(view.CopyToClipboard());
        });
    }

    [Fact]
    public void Copying_without_text_is_not_an_error()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = string.Empty };
            bool wrote = false;

            view.ClipboardWriter = _ =>
            {
                wrote = true;

                return true;
            };

            Realize(view);

            Assert.False(view.CopyToClipboard());
            Assert.False(wrote);
        });
    }

    [Fact]
    public void The_copy_button_has_the_requested_tooltip_and_the_copy_icon()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = TwoLines };

            Realize(view);

            Wpf.Ui.Controls.Button button = Assert.Single(FindVisualChildren<Wpf.Ui.Controls.Button>(view));

            Assert.Equal(ExpectedToolTip, button.ToolTip);

            Wpf.Ui.Controls.SymbolIcon icon = Assert.IsType<Wpf.Ui.Controls.SymbolIcon>(button.Content);
            Assert.Equal(Wpf.Ui.Controls.SymbolRegular.Copy24, icon.Symbol);
        });
    }

    [Fact]
    public void The_empty_text_is_shown_only_while_there_is_no_text()
    {
        StaTest.Run(() =>
        {
            const string EmptyText = "Sin intentos todavía.";

            CopyableTextView view = new() { Text = string.Empty, EmptyText = EmptyText };

            Realize(view);

            TextBlock placeholder = Assert.Single(
                FindVisualChildren<TextBlock>(view),
                block => block.Text == EmptyText);

            Assert.Equal(Visibility.Visible, placeholder.Visibility);

            view.Text = TwoLines;
            view.UpdateLayout();

            Assert.Equal(Visibility.Collapsed, placeholder.Visibility);
        });
    }

    [Fact]
    public void The_control_takes_the_full_height_it_is_given_and_scrolls_inside()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = TwoLines, MaxHeight = 180 };

            Realize(view);

            TextBox box = Assert.Single(FindVisualChildren<TextBox>(view));

            Assert.Equal(ScrollBarVisibility.Auto, box.VerticalScrollBarVisibility);
            Assert.Equal(TextWrapping.NoWrap, box.TextWrapping);
            Assert.Equal(ScrollBarVisibility.Auto, box.HorizontalScrollBarVisibility);

            // No revienta aunque todavía no haya nada que desplazar.
            view.ScrollToEnd();
        });
    }

    [Fact]
    public void The_wrapping_and_monospaced_options_reach_the_box()
    {
        StaTest.Run(() =>
        {
            CopyableTextView view = new() { Text = TwoLines, Wrapping = TextWrapping.Wrap, IsMonospaced = true };

            Realize(view);

            TextBox box = Assert.Single(FindVisualChildren<TextBox>(view));

            Assert.Equal(TextWrapping.Wrap, box.TextWrapping);
            Assert.Equal(ScrollBarVisibility.Disabled, box.HorizontalScrollBarVisibility);
            Assert.Equal("Consolas", box.FontFamily.Source);
        });
    }

    /// <summary>Mide y arregla el control como hace WPF al mostrarlo, que es cuando se crea su plantilla.</summary>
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
