using System.ComponentModel;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S91, S97, §2.24 y S161 (spec 0.58): la única decisión de qué muestra cada fase de la pantalla —el anillo, la
/// barra general, el estado del anillo y la tarjeta del detalle—. Con una corrida viva gana el avance vivo; al
/// terminar la corrida el tablero se queda con su resultado —lleno si completó, hasta donde llegó si falló o se
/// detuvo— y con un lote cargado y nada corriendo en esta sesión, las fases COMPLETADA muestran su anillo y
/// contador completos y la fase en curso conserva el aviso de detalle no guardado.
/// </summary>
/// <remarks>
/// S161 (spec 0.58): el tablero no se reinicia solo al terminar la corrida. Los anillos, porcentajes y contadores
/// vuelven a 0 únicamente cuando el analista empieza una corrida nueva o cancela y deshace —la parada que descarta
/// lo hecho—; ese único reinicio vive en <see cref="ResetRunProgressAfterRun"/>. La foto del lote muestra lo que la
/// base dice que se terminó, sin repintar avance inventado (S97).
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// S161: el resultado visible de «Cancelar y deshacer» empieza con esta palabra —igual que las tres frases de la
    /// pantalla para esa parada—, y es lo que distingue la parada que descarta lo hecho de «Detener aquí» cuando el
    /// cierre del lote no se pudo guardar y la cabecera no quedó en un estado terminal.
    /// </summary>
    private const string CancelOutcomePrefix = "Cancelaste";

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
    /// S161 (spec 0.58): el final de una corrida. Sólo «Cancelar y deshacer» —que descarta lo hecho— deja los
    /// anillos, porcentajes y contadores de las fases en 0 para la corrida siguiente; el informe que cierra la
    /// corrida, un fallo y «Detener aquí» conservan a la vista el resultado alcanzado y el play ofrece la ejecución
    /// nueva. La base conserva el resultado real del lote.
    /// </summary>
    private void ResetRunProgressAfterRun()
    {
        if (TheRunDiscardedItsWork())
        {
            _lastExecution = null;
            RunProgress = new RunProgress();

            return;
        }

        // El tablero se queda con el resultado de la corrida y el play ofrece la ejecución nueva, igual que antes
        // lo dejaba el reinicio de los anillos.
        OfferNewRunAfterRun();
    }

    /// <summary>
    /// S161: la corrida terminó descartando lo hecho. Es «Cancelar y deshacer» y ninguna otra salida: ni el informe
    /// que cierra la corrida, ni un fallo, ni «Detener aquí».
    /// </summary>
    private bool TheRunDiscardedItsWork()
    {
        if (BatchStatusText == ExecutionLabels.BatchStatusLabel(BatchStatus.CANCELADO_POR_ANALISTA))
        {
            return true;
        }

        if (BatchStatusText == ExecutionLabels.BatchStatusLabel(BatchStatus.TERMINADO_POR_ANALISTA))
        {
            return false;
        }

        if (_batch is not null)
        {
            // Lote cargado cuyo cierre no se pudo guardar: la pantalla cuelga el resultado de la parada que fue.
            return RunResultText.StartsWith(CancelOutcomePrefix, StringComparison.Ordinal);
        }

        return _cancelHonoured && _stopDiscardsChanges;
    }

    /// <summary>
    /// S161: terminada la corrida el play queda con «Nueva ejecución» —el estado azul de S134—; antes lo encendía
    /// el reemplazo de <see cref="RunProgress"/>, que ya no ocurre cuando el tablero se queda lleno.
    /// </summary>
    private void OfferNewRunAfterRun()
    {
        if (!_runWasActive)
        {
            return;
        }

        _runWasActive = false;
        _isNewRunOffered = true;
        NotifyPrimaryActionChanged();
    }

    /// <summary>
    /// S145: el paso que la corrida está haciendo en este instante, para leerlo junto al indicador de la fase sin
    /// abrir la tarjeta del detalle: «Escribe el Excel del informe», por ejemplo. Vacío cuando ninguna fase trabaja.
    /// </summary>
    public string CurrentStepText => CurrentStep();

    /// <summary>Hay un paso en curso que mostrar junto al indicador.</summary>
    public bool HasCurrentStep => CurrentStepText.Length > 0;

    private string CurrentStep()
    {
        if (IsRunning && _secondAttemptNote.Length > 0)
        {
            return _secondAttemptNote;
        }

        return Phases
            .Where(phase => phase.Progress.IsWorking)
            .Select(phase => phase.CurrentStepName)
            .FirstOrDefault(name => name.Length > 0) ?? string.Empty;
    }

    /// <summary>S145: el avance de una fase cambia —cierra un paso o empieza a trabajar— y el paso en curso se reanuncia.</summary>
    private void OnPhaseItemChanged(object? sender, PropertyChangedEventArgs args) => NotifyCurrentStepChanged();

    /// <summary>S145: publica el paso en curso allí donde la vista lo lee, junto al indicador de la fase.</summary>
    private void NotifyCurrentStepChanged()
    {
        OnPropertyChanged(nameof(CurrentStepText));
        OnPropertyChanged(nameof(HasCurrentStep));
    }
}
