using System.Windows.Controls;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.24 (spec 0.25): las dos alertas previas al arranque de la pantalla Ejecución. Arriba, el insumo que otro
/// programa tiene abierto y que deja el play inactivo; abajo, la PLANILLA que trae importes en las celdas de las
/// pólizas y tiene que llegar vacía.
/// </summary>
/// <remarks>
/// Es de sólo presentación: los dos textos y su visibilidad los decide el ViewModel a partir de una sola
/// comprobación —<c>IStartReadinessProbe</c>— y acá no se consulta ningún archivo. Se muestra sólo con
/// <c>HasLockedInput</c> y <c>HasFilledPolicyCells</c>, y no tiene botón de cierre porque el estado no se descarta:
/// se corrige cerrando el archivo o vaciando las celdas.
/// </remarks>
public partial class StartAlertsPanel : UserControl
{
    public StartAlertsPanel()
    {
        InitializeComponent();
    }
}
