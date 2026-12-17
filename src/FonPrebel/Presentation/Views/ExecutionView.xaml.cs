using System.Windows;
using System.Windows.Controls;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Presentation.Views;

/// <summary>
/// Sección Ejecución (ficha V1, §2.18). Sólo presenta lo que arma el ViewModel: el lote activo, el
/// indicador de fases, las barras por fase y las acciones con su gate. No calcula progreso ni estados.
/// </summary>
/// <remarks>
/// Al mostrarse la sección se lee el estado persistido del lote y, desde S88, se vigilan los dos insumos; cuando
/// la ventana vuelve a primer plano se avisa al ViewModel para que reevalúe los chequeos previos (el analista pudo
/// limpiar la PLANILLA en Excel o cerrar el archivo). Al cerrarse se suelta todo y se cancela la lectura pendiente.
/// </remarks>
public partial class ExecutionView : UserControl
{
    private Window? _window;

    public ExecutionView()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ExecutionViewModel viewModel)
        {
            return;
        }

        viewModel.WatchStartChecks();
        viewModel.Activate();

        DetachWindow();
        _window = Window.GetWindow(this);

        if (_window is not null)
        {
            _window.Activated += OnWindowActivated;
            _window.Closed += OnWindowClosed;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachWindow();

        if (DataContext is ExecutionViewModel viewModel)
        {
            viewModel.StopWatchingStartChecks();
            viewModel.Deactivate();
        }
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        if (DataContext is ExecutionViewModel viewModel)
        {
            viewModel.NotifyInputsMayHaveChanged();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (DataContext is ExecutionViewModel viewModel)
        {
            viewModel.StopWatchingStartChecks();
        }
    }

    private void DetachWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Activated -= OnWindowActivated;
        _window.Closed -= OnWindowClosed;
        _window = null;
    }
}
