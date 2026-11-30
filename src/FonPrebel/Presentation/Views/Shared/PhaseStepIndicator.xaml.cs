using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// Indicador de las cinco fases de la pantalla Ejecución (§2.18): un anillo por fase con su número, su nombre y
/// su estado, más el ojo que abre la tarjeta del detalle de los pasos (§2.25.5). Sólo presenta los ítems que arma
/// el ViewModel; no calcula estados, porcentajes ni textos.
/// </summary>
public partial class PhaseStepIndicator : UserControl
{
    public PhaseStepIndicator()
    {
        InitializeComponent();
    }

    /// <summary>§2.25.5: pasar el puntero por el ojo abre la tarjeta de esa fase.</summary>
    private void OnStepsEyeEnter(object sender, MouseEventArgs e) => OpenStepsCard(sender);

    /// <summary>§2.25.5: pulsar el ojo también la abre; un clic afuera la cierra, porque la tarjeta no se queda.</summary>
    private void OnStepsEyeClick(object sender, RoutedEventArgs e) => OpenStepsCard(sender);

    /// <summary>
    /// Abre la tarjeta del ítem que corresponde al ojo. El ojo está dentro de la plantilla de la fase, así que su
    /// contexto de datos es el ítem de esa fase y no hay que buscar la fase en otra parte.
    /// </summary>
    private static void OpenStepsCard(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is ExecutionPhaseItem item)
        {
            item.IsCardOpen = true;
        }
    }
}
