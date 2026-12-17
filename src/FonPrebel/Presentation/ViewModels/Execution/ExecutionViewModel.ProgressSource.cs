using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S89 y §2.24 (spec 0.38): la única decisión de qué muestra cada fase de la pantalla —el anillo, la barra general,
/// el estado del anillo y la tarjeta del detalle—. Con una corrida viva gana el avance vivo; con un lote cargado y
/// nada corriendo, los anillos y contadores vuelven a 0 y el estado persistido del lote sigue a la vista.
/// </summary>
/// <remarks>
/// «El avance vuelve a 0 al terminar o cancelar»: al cerrarse una corrida se reemplaza el avance completo, y la
/// foto del lote ya no repinta el avance viejo en los anillos al reabrir la aplicación.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// Aplica la fuente que corresponde al momento. Con la corrida viva no toca nada, porque el avance vivo ya es
    /// la verdad; con el proceso detenido deja los cinco anillos en cero y conserva el estado persistido del lote.
    /// </summary>
    private void ApplyProgressSource()
    {
        if (IsRunning)
        {
            return;
        }

        RunProgress.ApplyPersistedRun(_lastExecution);
    }

    /// <summary>
    /// S89: terminada la corrida —bien, con advertencia, con error, detenida o cancelada— los anillos, porcentajes
    /// y contadores de las fases vuelven a 0 para la próxima corrida. La base conserva el resultado real del lote.
    /// </summary>
    private void ResetRunProgressAfterRun()
    {
        _lastExecution = null;
        RunProgress = new RunProgress();
    }
}
