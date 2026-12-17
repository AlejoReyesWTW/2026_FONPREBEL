using System.Windows;
using System.Windows.Controls;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Presentation.Views;

/// <summary>
/// Vista de la sección «Historial y reportes» (§2.31, S85 y S121): tabla de lotes con búsqueda y detalle
/// expandible, con el botón de Excel de cada fila y la acción para cancelar un lote con la corrida abierta.
/// Toda la lógica vive en el ViewModel; la vista sólo pide una lectura nueva cada vez que se muestra, para que
/// los lotes creados desde la última vez aparezcan al abrir la sección.
/// </summary>
public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is HistoryViewModel viewModel)
        {
            viewModel.Activate();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is HistoryViewModel viewModel)
        {
            viewModel.Deactivate();
        }
    }
}
