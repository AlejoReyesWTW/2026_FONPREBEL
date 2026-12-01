using System.Windows.Controls;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// T3 y Anexo F.10: la tarjeta de la corrida que quedó en <c>EJECUTANDO</c> sin ningún proceso vivo. Muestra qué
/// pasó, dónde se detuvo y ofrece las dos salidas —reanudar validando las huellas del lote o cancelarlo— sin que el
/// analista tenga que abrir la base de datos.
/// </summary>
/// <remarks>
/// Es de sólo presentación: las dos acciones y su habilitado los decide el ViewModel, y la tarjeta se muestra sólo
/// con <c>HasInterruptedExecution</c>. No tiene botón de cierre porque el estado no se descarta: se resuelve.
/// </remarks>
public partial class InterruptedRunPanel : UserControl
{
    public InterruptedRunPanel()
    {
        InitializeComponent();
    }
}
