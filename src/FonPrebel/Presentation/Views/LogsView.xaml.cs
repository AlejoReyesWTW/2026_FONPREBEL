using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Presentation.Views;

/// <summary>
/// Sección Logs (V3). Además de mostrar las tres bitácoras, mantiene la vista pegada al último registro:
/// cuando llega contenido nuevo, las tres se desplazan al final, para no tener que arrastrar el scroll a mano
/// cada vez.
/// </summary>
/// <remarks>
/// La copia no vive acá: los tres paneles usan <c>CopyableTextView</c>, que es el único lugar del producto
/// donde se copia texto (A62). Esta clase sólo cuida el desplazamiento y avisa al ViewModel cuándo la sección
/// está visible: al mostrarse la vista se lee el disco en el acto y arranca el refresco automático, y al
/// cerrarse se detiene (S142, mismo patrón que la vista del Historial).
/// </remarks>
public partial class LogsView : UserControl
{
    private INotifyPropertyChanged? _observed;

    public LogsView()
    {
        InitializeComponent();

        Loaded += (_, _) => AttachToViewModel(DataContext);
        DataContextChanged += (_, eventArgs) => AttachToViewModel(eventArgs.NewValue);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs eventArgs)
    {
        if (DataContext is LogsViewModel viewModel)
        {
            viewModel.Activate();
        }
    }

    private void OnUnloaded(object sender, System.Windows.RoutedEventArgs eventArgs)
    {
        if (DataContext is LogsViewModel viewModel)
        {
            viewModel.Deactivate();
        }
    }

    private void AttachToViewModel(object? dataContext)
    {
        if (_observed is not null)
        {
            _observed.PropertyChanged -= OnViewModelPropertyChanged;
            _observed = null;
        }

        if (dataContext is INotifyPropertyChanged observed)
        {
            observed.PropertyChanged += OnViewModelPropertyChanged;
            _observed = observed;
        }

        ScrollToNewest();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName is nameof(LogsViewModel.ExecutionLogText)
            or nameof(LogsViewModel.ErrorLogText)
            or nameof(LogsViewModel.InconsistencyLogText))
        {
            ScrollToNewest();
        }
    }

    /// <summary>
    /// Pide el desplazamiento en segundo plano del despachador para que el texto nuevo ya esté medido
    /// cuando se calcula el final del contenido.
    /// </summary>
    private void ScrollToNewest() =>
        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() =>
            {
                ExecutionLogBox.ScrollToEnd();
                ErrorLogBox.ScrollToEnd();
                InconsistencyLogBox.ScrollToEnd();
            }));
}
