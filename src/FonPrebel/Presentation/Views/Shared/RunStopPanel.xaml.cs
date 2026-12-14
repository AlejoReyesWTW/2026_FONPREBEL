using System.Windows.Controls;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.27 «Las dos paradas» (S67): los dos botones que cortan una corrida en curso —«Cancelar y deshacer» y
/// «Detener aquí»— viven juntos en su propio control para no hacer crecer <c>ExecutionView</c>, que está en el
/// límite de S2.
/// </summary>
public partial class RunStopPanel : UserControl
{
    public RunStopPanel()
    {
        InitializeComponent();
    }
}
