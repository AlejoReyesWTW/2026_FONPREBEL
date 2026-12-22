using FonPrebel.Application.Execution;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// A84 / §2.25.5: los pasos de la fase, aparte de la ficha persistida. Acá se arma la lista que lee la tarjeta
/// del detalle: una fila por subproceso, en el orden del catálogo del §2.25.1, con el nombre completo, el estado
/// y el porcentaje ya resueltos. El estado persistido, el punto y el contador se quedan en
/// <c>ExecutionPhaseItem.cs</c>, para que ese archivo no siga creciendo contra el tope de S2.
/// </summary>
/// <remarks>
/// El avance sale del <see cref="PhaseProgress"/> de la fase: el estado de cada paso lo dice él y el porcentaje
/// de la fila es la misma regla de tres del §2.25.3 aplicada a un subproceso, que es atómico. La tarjeta no
/// calcula nada por su cuenta y tampoco guarda una copia del avance: cuando la fase avisa de un cambio, las filas
/// se rearman y se comparan con las anteriores, así que la tarjeta y el anillo no pueden quedar desfasados
/// (spec 0.27, reglas 1 y 2).
/// </remarks>
public sealed partial class ExecutionPhaseItem
{
    /// <summary>Los subprocesos de esta fase, en orden de ejecución: de acá salen las filas de la tarjeta.</summary>
    private IReadOnlyList<PhaseSubprocessInfo> _steps = [];

    private IReadOnlyList<PhaseStepRow> _stepRows = [];
    private bool _isCardOpen;

    /// <summary>§2.25.5: las filas de la tarjeta del detalle, en el orden de ejecución del catálogo.</summary>
    public IReadOnlyList<PhaseStepRow> Steps => _stepRows;

    /// <summary>La tarjeta del detalle de esta fase está abierta. La abre el ojo y la cierra un clic afuera.</summary>
    public bool IsCardOpen
    {
        get => _isCardOpen;
        set => SetProperty(ref _isCardOpen, value);
    }

    /// <summary>Regla 2 de la spec 0.27: el nombre del subproceso en curso, para leerlo sin desplazar la tarjeta.</summary>
    public string RunningStepNote =>
        _stepRows.FirstOrDefault(row => row.ShowsProgressMark) is { } running
            ? ExecutionLabels.RunningStep(running.Name)
            : string.Empty;

    /// <summary>
    /// S145: el nombre del subproceso que la fase está haciendo ahora mismo —sin el «En curso:»—, para mostrarlo
    /// junto al indicador de la fase. Vacío cuando la fase no está trabajando o ya cerró todos sus pasos.
    /// </summary>
    public string CurrentStepName =>
        Progress.IsWorking && Progress.Current is { } current ? NameOfStep(current) : string.Empty;

    private string NameOfStep(PhaseSubprocess id) =>
        _steps.FirstOrDefault(step => step.Id == id)?.Name ?? string.Empty;

    /// <summary>Toma una vez el catálogo de la fase y arma sus filas: los 25 nombres viven en un solo lugar.</summary>
    private void LoadSteps(int number)
    {
        _steps = SubprocessCatalog.ForPhase(number);
        RefreshSteps();
    }

    /// <summary>
    /// Rearma las filas y avisa sólo si de verdad cambiaron. Se llama con **cualquier** aviso de la fase, no con una
    /// lista de nombres elegidos a mano: un aviso nuevo no puede quedarse sin refrescar la tarjeta, que era el
    /// defecto reportado (la tarjeta esperaba al final de la fase). El costo es una lista de ocho filas que se
    /// compara con la anterior, así que una fase que corre en milisegundos se llena de golpe y sin esperas.
    /// </summary>
    private void RefreshSteps()
    {
        PhaseStepRow[] rows = [.. _steps.Select(RowFor)];

        if (_stepRows.SequenceEqual(rows))
        {
            return;
        }

        _stepRows = rows;
        OnPropertyChanged(nameof(Steps));
        OnPropertyChanged(nameof(RunningStepNote));
        OnPropertyChanged(nameof(CurrentStepName));
    }

    /// <summary>Una fila de la tarjeta: el nombre del catálogo, su estado y el color con el que se pinta.</summary>
    private PhaseStepRow RowFor(PhaseSubprocessInfo step)
    {
        PhaseStepState state = StateFor(step.Id);

        return new PhaseStepRow(step.Name, state, BarColorFor(state));
    }

    /// <summary>
    /// §2.25.5: los cinco estados de una fila, traducidos del estado que resuelve el avance de la fase. Omitido
    /// gana sobre cerrado porque la fase no se ejecutó: la parte está cerrada para el anillo, pero la tarjeta no la
    /// puede leer como trabajo hecho. «En curso» lo deciden el avance y su marca de «trabajando», que viven en el
    /// mismo objeto: acá no se consulta ninguna bandera propia (spec 0.27, reglas 1 y 2).
    /// </summary>
    private PhaseStepState StateFor(PhaseSubprocess id) => Progress.StateOf(id) switch
    {
        SubprocessState.Closed when OmittedCount > 0 => PhaseStepState.Omitted,
        SubprocessState.Closed => PhaseStepState.Closed,
        SubprocessState.Current when Progress.IsWorking => PhaseStepState.InProgress,
        SubprocessState.Failed => PhaseStepState.Failed,
        _ => PhaseStepState.Pending,
    };

    /// <summary>
    /// §2.25.5 / §2.25.6: el color de la barra. El paso cerrado toma el extremo alto de la rampa —está completo—,
    /// el omitido el ámbar de la muestra, el fallido el rojo de error de la aplicación y el resto el gris neutro
    /// del arranque de la rampa. Los cuatro salen de los colores que ya existen: acá no se inventa ninguno.
    /// </summary>
    private static string BarColorFor(PhaseStepState state) => state switch
    {
        PhaseStepState.Closed => ExecutionLabels.ProgressColor(1).ToString(),
        PhaseStepState.Omitted => ExecutionLabels.OmittedRingColor.ToString(),
        PhaseStepState.Failed => ExecutionLabels.FailedRingColor.ToString(),
        _ => ExecutionLabels.ProgressColor(0).ToString(),
    };
}
