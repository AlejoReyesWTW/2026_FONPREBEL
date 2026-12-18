using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Presentation.Views;

/// <summary>
/// Vista de la sección Métricas (ficha V5, §2.22). Sólo presenta las tarjetas que arma el ViewModel: no
/// calcula indicadores ni decide porcentajes por su cuenta.
/// </summary>
/// <remarks>
/// Al mostrarse la sección se pide una lectura nueva de la base; al cerrarse se cancela lo pendiente, así
/// cambiar de sección con una lectura en curso no deja trabajo de fondo ni toca una pantalla que ya no está.
/// </remarks>
public partial class MetricsView : UserControl
{
    public MetricsView()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MetricsViewModel viewModel)
        {
            viewModel.Activate();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MetricsViewModel viewModel)
        {
            viewModel.Deactivate();
        }
    }
}

/// <summary>
/// S133: nombre accesible del chevron de una tarjeta de Métricas. Dice si abre o cierra el detalle y de qué
/// tarjeta es, para que el control se entienda con lector de pantalla sin mostrar texto de botón.
/// </summary>
public sealed class DetailChevronNameConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        string title = values.Length > 0 ? values[0] as string ?? string.Empty : string.Empty;
        bool isChecked = values.Length > 1 && values[1] is true;

        if (string.IsNullOrWhiteSpace(title))
        {
            return isChecked ? "Ocultar detalle de la tarjeta" : "Ver detalle de la tarjeta";
        }

        return isChecked ? $"Ocultar detalle de {title}" : $"Ver detalle de {title}";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
