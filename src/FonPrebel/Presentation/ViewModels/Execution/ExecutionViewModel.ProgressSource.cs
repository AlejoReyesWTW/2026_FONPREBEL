using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S89, S91 y §2.24: la única decisión de qué muestra cada fase de la pantalla —el anillo, la barra general, el
/// estado del anillo y la tarjeta del detalle—. Con una corrida viva gana el avance vivo; al completar las fases
/// 1-4 el avance logrado se conserva; con un lote cargado y nada corriendo en esta sesión, los anillos y
/// contadores vuelven a 0 y el estado persistido del lote sigue a la vista.
/// </summary>
/// <remarks>
/// S91: sólo «Cancelar y deshacer» y «Detener aquí» reemplazan el avance completo por uno en cero. La foto del
/// lote nunca repinta el avance viejo en los anillos al reabrir la aplicación (S89).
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
    /// S91: sólo las paradas del analista —«Cancelar y deshacer» y «Detener aquí», con éxito o fallo al cerrar el
    /// lote— dejan los anillos, porcentajes y contadores de las fases en 0 para la próxima corrida. La base conserva
    /// el resultado real del lote.
    /// </summary>
    private void ResetRunProgressAfterRun()
    {
        _lastExecution = null;
        RunProgress = new RunProgress();
    }
}
