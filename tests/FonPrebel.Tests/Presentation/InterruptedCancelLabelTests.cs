using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Presentation.Dialogs;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.27 (spec 0.29, última regla): en el modal que confirma cancelar una corrida interrumpida los dos botones
/// dicen «Sí, descartar el lote» y «No, dejarlo». Nunca dos botones que digan «cancelar» con significados
/// opuestos.
/// </summary>
public sealed class InterruptedCancelLabelTests
{
    [Fact]
    public void The_confirmation_modal_buttons_say_what_each_one_does()
    {
        StaTest.Run(() =>
        {
            ConfirmationWindow window = new(
                "Cancelar la corrida interrumpida",
                "El lote quedó a medias. ¿Descartarlo?",
                "Sí, descartar el lote",
                "No, dejarlo");

            Button[] buttons = Buttons(window).ToArray();

            Assert.Equal(2, buttons.Length);
            Assert.Contains(buttons, button => Equals(button.Content, "Sí, descartar el lote"));
            Assert.Contains(buttons, button => Equals(button.Content, "No, dejarlo"));

            // Ninguno de los dos se llama «Cancelar», «Sí» ni «No» a secas: no son dos etiquetas ambiguas.
            Assert.DoesNotContain(buttons, button => Equals(button.Content, "Cancelar"));
            Assert.DoesNotContain(buttons, button => Equals(button.Content, "Sí"));
            Assert.DoesNotContain(buttons, button => Equals(button.Content, "No"));
        });
    }

    [Fact]
    public async Task Cancelling_an_interrupted_run_asks_with_the_two_new_labels()
    {
        using StaleExecutionFixture fixture = new();

        await fixture.SeedStuckRunAsync();
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        fixture.Dialog.InterruptedResponse = false;

        await fixture.Execution.CancelInterruptedCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.Dialog.InterruptedRequests);
        Assert.Equal("Sí, descartar el lote", fixture.Dialog.LastInterruptedConfirmLabel);
        Assert.Equal("No, dejarlo", fixture.Dialog.LastInterruptedDeclineLabel);
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is Button button)
            {
                yield return button;
            }

            foreach (Button descendant in Buttons(child))
            {
                yield return descendant;
            }
        }

        if (root is Window window && window.Content is DependencyObject content && content != root)
        {
            foreach (Button button in Buttons(content))
            {
                yield return button;
            }
        }
    }
}
