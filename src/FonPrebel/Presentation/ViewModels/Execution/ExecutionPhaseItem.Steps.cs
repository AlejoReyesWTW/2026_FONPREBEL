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
/// calcula nada por su cuenta.
/// </remarks>
public sealed partial class ExecutionPhaseItem
{
    /// <summary>Los avisos de la fase que cambian alguna fila de la tarjeta.</summary>
    private static readonly HashSet<string> MovesTheSteps = new(StringComparer.Ordinal)
    {
        nameof(PhaseProgress.ClosedCount),
        nameof(PhaseProgress.OmittedCount),
        nameof(PhaseProgress.Failed),
        nameof(PhaseProgress.Current),
    };

    /// <summary>Los subprocesos de esta fase, en orden de ejecución: de acá salen las filas de la tarjeta.</summary>
    private IReadOnlyList<PhaseSubprocessInfo> _steps = [];

    private IReadOnlyList<PhaseStepRow> _stepRows = [];
    private bool _isCardOpen;
    private bool _isWorking;

    /// <summary>§2.25.5: las filas de la tarjeta del detalle, en el orden de ejecución del catálogo.</summary>
    public IReadOnlyList<PhaseStepRow> Steps => _stepRows;

    /// <summary>La tarjeta del detalle de esta fase está abierta. La abre el ojo y la cierra un clic afuera.</summary>
    public bool IsCardOpen
    {
        get => _isCardOpen;
        set => SetProperty(ref _isCardOpen, value);
    }

    /// <summary>Toma una vez el catálogo de la fase y arma sus filas: los 25 nombres viven en un solo lugar.</summary>
    private void LoadSteps(int number)
    {
        _steps = SubprocessCatalog.ForPhase(number);
        RefreshSteps();
    }

    /// <summary>
    /// §2.25.5: si la fase está trabajando. La barra vacía con la marca de en curso sólo se pinta sobre el paso
    /// que la fase está haciendo de verdad: una fase que no arrancó, o una de las que todavía no está construida,
    /// no puede decir que va por el primer paso. El avance vivo no lo sabe —sólo dice cuál es el primero sin
    /// cerrar—, así que lo dice el estado que la fase tiene persistido.
    /// </summary>
    private void SetIsWorking(bool value)
    {
        _isWorking = value;
        RefreshSteps();
    }

    /// <summary>Un aviso de la fase rearma las filas sólo cuando alguna de ellas puede haber cambiado.</summary>
    private void OnStepOfProgressChanged(string name)
    {
        if (MovesTheSteps.Contains(name))
        {
            RefreshSteps();
        }
    }

    /// <summary>
    /// Rearma las filas y avisa sólo si de verdad cambiaron: cerrar una parte no repinta la tarjeta cuando la
    /// fila que se movió ya decía lo mismo. Con la tarjeta cerrada el costo es una lista de ocho filas.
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
    }

    /// <summary>Una fila de la tarjeta: el nombre del catálogo, su estado y el color con el que se pinta.</summary>
    private PhaseStepRow RowFor(PhaseSubprocessInfo step)
    {
        PhaseStepState state = StateFor(step.Id);

        return new PhaseStepRow(step.Name, state, BarColorFor(state));
    }

    /// <summary>
    /// §2.25.5: los cinco estados de una fila. Omitido gana sobre cerrado porque la fase no se ejecutó: la parte
    /// está cerrada para el anillo, pero la tarjeta no la puede leer como trabajo hecho. En curso es el paso que
    /// la fase está haciendo y sólo mientras la fase está trabajando; si no, ese mismo paso se lee pendiente.
    /// </summary>
    private PhaseStepState StateFor(PhaseSubprocess id) => Progress.StateOf(id) switch
    {
        SubprocessState.Closed when OmittedCount > 0 => PhaseStepState.Omitted,
        SubprocessState.Closed => PhaseStepState.Closed,
        SubprocessState.Current when _isWorking => PhaseStepState.InProgress,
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
