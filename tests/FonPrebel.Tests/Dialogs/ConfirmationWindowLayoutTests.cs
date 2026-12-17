using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Presentation.Dialogs;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Dialogs;

/// <summary>
/// S92: los modales de parada con textos largos deben mantener los botones de confirmar/negar fuera del área
/// desplazable y dentro de la altura visible de la pantalla.
/// </summary>
public sealed class ConfirmationWindowLayoutTests
{
    [Fact]
    public void Long_stop_modal_keeps_the_buttons_visible_below_a_scrollable_message()
    {
        string message = string.Join(
            "\n\n",
            Enumerable.Repeat("La corrida se detiene al terminar el paso que está en curso; no se borra ni se mueve nada.", 12));

        StaTest.Run(() =>
        {
            ConfirmationWindow window = new("Detener aquí", message, "Detener aquí", "Seguir");

            Grid layout = Assert.IsType<Grid>(window.Content);
            ScrollViewer scroll = Assert.Single(layout.Children.OfType<ScrollViewer>());
            StackPanel actions = Assert.Single(layout.Children.OfType<StackPanel>());

            Assert.Equal(message, Assert.IsType<TextBlock>(scroll.Content).Text);
            Assert.Equal(1, Grid.GetRow(actions));
            Assert.True(scroll.MaxHeight < window.MaxHeight);
            Assert.True(window.MaxHeight > 0);
            Assert.True(window.MaxHeight <= Math.Max(220, SystemParameters.WorkArea.Height * 0.85));
            Assert.NotNull(window.Background);
            Assert.NotNull(window.Foreground);

            List<Button> buttons = actions.Children.OfType<Button>().ToList();
            Assert.Equal(2, buttons.Count);
            Assert.Contains(buttons, button => button.IsDefault && Equals(button.Content, "Detener aquí"));
            Assert.Contains(buttons, button => button.IsCancel && Equals(button.Content, "Seguir"));

            foreach (Button button in buttons)
            {
                SolidColorBrush background = Assert.IsType<SolidColorBrush>(button.Background);
                SolidColorBrush foreground = Assert.IsType<SolidColorBrush>(button.Foreground);
                Assert.NotEqual(background.Color, foreground.Color);
                Assert.NotEqual(background.Color, ((SolidColorBrush)window.Background).Color);
            }
        });
    }
}
