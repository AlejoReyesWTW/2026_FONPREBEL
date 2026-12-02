using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// Indicador de las cinco fases de la pantalla Ejecución (§2.18): un anillo por fase con su número, su nombre y
/// su estado, más el ojo que abre la tarjeta del detalle de los pasos (§2.25.5). Sólo presenta los ítems que arma
/// el ViewModel; no calcula estados, porcentajes ni textos.
/// </summary>
public partial class PhaseStepIndicator : UserControl
{
    /// <summary>§2.25: la apertura al pasar el puntero espera medio segundo, para no abrir tarjetas al cruzar.</summary>
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(500);

    private readonly DispatcherTimer _hoverTimer;

    public PhaseStepIndicator()
    {
        InitializeComponent();

        _hoverTimer = new DispatcherTimer { Interval = HoverDelay };
        _hoverTimer.Tick += OnHoverElapsed;
    }

    /// <summary>§2.25.5: pasar el puntero por el ojo abre la tarjeta de esa fase, sin espera.</summary>
    private void OnStepsEyeEnter(object sender, MouseEventArgs e) => OpenStepsCard(sender);

    /// <summary>§2.25: el puntero sobre la fase completa arma la apertura con retardo.</summary>
    private void OnPhaseEnter(object sender, MouseEventArgs e)
    {
        _hoverTimer.Stop();
        _hoverTimer.Tag = sender;
        _hoverTimer.Start();
    }

    /// <summary>Si el puntero se va antes del retardo, no se abre nada.</summary>
    private void OnPhaseLeave(object sender, MouseEventArgs e)
    {
        _hoverTimer.Stop();
        _hoverTimer.Tag = null;
    }

    private void OnHoverElapsed(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();

        if (_hoverTimer.Tag is { } source)
        {
            _hoverTimer.Tag = null;
            OpenStepsCard(source);
        }
    }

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
