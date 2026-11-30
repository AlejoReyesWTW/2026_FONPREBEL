using System.Windows.Controls;
using System.Windows.Input;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.25.5 / A93: la tarjeta con el detalle de los pasos de una fase, de sólo lectura. Presenta las filas que ya
/// resolvió el ítem de la fase —nombre del catálogo, estado, barra y porcentaje— y no calcula nada por su cuenta.
/// </summary>
/// <remarks>
/// Se cierra al salir de ella; el clic afuera lo atiende la ventana emergente que la contiene, que no se queda
/// abierta cuando el analista hace clic en otra parte. Mientras está abierta no toca el anillo de la fase, así
/// que el avance sigue su curso.
/// </remarks>
public partial class PhaseStepsCard : UserControl
{
    public PhaseStepsCard()
    {
        InitializeComponent();

        MouseLeave += OnMouseLeave;
    }

    /// <summary>§2.25.5: al salir de la tarjeta se cierra, que es lo que espera el analista al soltar el ojo.</summary>
    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (DataContext is ExecutionPhaseItem item)
        {
            item.IsCardOpen = false;
        }
    }
}
