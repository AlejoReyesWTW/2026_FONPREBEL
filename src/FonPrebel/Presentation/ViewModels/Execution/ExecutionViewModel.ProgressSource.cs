using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S91, S97 y §2.24: la única decisión de qué muestra cada fase de la pantalla —el anillo, la barra general, el
/// estado del anillo y la tarjeta del detalle—. Con una corrida viva gana el avance vivo; al completar las fases
/// 1-4 el avance logrado se conserva; con un lote cargado y nada corriendo en esta sesión, las fases COMPLETADA
/// muestran su anillo y contador completos y la fase en curso conserva el aviso de detalle no guardado.
/// </summary>
/// <remarks>
/// S131 (spec 0.46): los anillos, porcentajes y contadores vuelven a 0 cada vez que una corrida termina —el
/// cierre de la Fase 5 con el informe, «Cancelar y deshacer» y «Detener aquí»—, y ese reinicio vive en un solo
/// punto: <see cref="ResetRunProgressAfterRun"/>. La foto del lote muestra lo que la base dice que se terminó, sin
/// repintar avance inventado (S97).
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// Aplica la fuente que corresponde al momento. Con la corrida viva no toca nada, porque el avance vivo ya es
    /// la verdad; con el proceso detenido muestra las fases COMPLETADA llenas y deja el aviso de detalle no guardado
    /// en la fase que quedó en ejecución o esperando confirmación.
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
    /// S131 (spec 0.46): único punto de reinicio de los anillos. Lo llaman los cuatro finales de corrida —el
    /// cierre de la Fase 5 con el informe generado, «Cancelar y deshacer» y «Detener aquí»— y deja los anillos,
    /// porcentajes y contadores de las fases en 0 para la corrida siguiente. La base conserva el resultado real del
    /// lote.
    /// </summary>
    private void ResetRunProgressAfterRun()
    {
        _lastExecution = null;
        RunProgress = new RunProgress();
    }
}
