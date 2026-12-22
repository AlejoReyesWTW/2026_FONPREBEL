using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// S64: el avance observable de toda la corrida. Son las cinco fases y, encima de ellas, la barra general:
/// subprocesos cerrados sobre los 25 de la corrida, con la misma regla de tres. No vuelve a empezar y sólo
/// llega al 100 cuando el último subproceso de la última fase se cierra.
/// </summary>
/// <remarks>
/// <para>
/// La barra general no es un promedio de las fases: es el conteo real de subprocesos cerrados, así que cerrar
/// una fase de 4 partes mueve más que cerrar una de 3 y una fase omitida cuenta como cerrada.
/// </para>
/// <para>
/// Es estado de pantalla: no se guarda en SQLite ni afirma nada que la corrida no haya hecho. Los subprocesos
/// que la aplicación todavía no ejecuta quedan pendientes a propósito.
/// </para>
/// </remarks>
public sealed class RunProgress : ObservableObject
{
    private readonly PhaseProgress[] _phases;
    private readonly HashSet<int> _omitted = [];

    public RunProgress()
    {
        _phases = [.. PhaseCatalog.Numbers.Select(phase => new PhaseProgress(phase))];

        foreach (PhaseProgress phase in _phases)
        {
            phase.PropertyChanged += OnPhaseClosed;
        }
    }

    /// <summary>Las cinco fases, en el orden del §3 del spec.</summary>
    public IReadOnlyList<PhaseProgress> Phases => _phases;

    /// <summary>Subprocesos cerrados de toda la corrida.</summary>
    public int ClosedCount => _phases.Sum(phase => phase.ClosedCount);

    /// <summary>Subprocesos de la corrida: los 25 del catálogo.</summary>
    public int Total => SubprocessCatalog.Total;

    /// <summary>Avance general entre 0 y 1.</summary>
    public double Fraction => ClosedCount / (double)Total;

    /// <summary>Porcentaje de la barra general, redondeado al entero más cercano.</summary>
    public int Percent => PhaseProgress.PercentOf(ClosedCount, Total);

    /// <summary>El porcentaje general en texto español, sin el símbolo de porcentaje.</summary>
    public string PercentText => PhaseProgress.PercentTextOf(ClosedCount, Total);

    /// <summary>Las fases que el analista omitió: cuentan como cerradas y no vuelven a moverse.</summary>
    public IReadOnlySet<int> OmittedPhases => _omitted;

    /// <summary>El avance de una fase.</summary>
    /// <exception cref="ArgumentOutOfRangeException">La fase no es una de las cinco del proceso.</exception>
    public PhaseProgress For(int phase) =>
        phase >= 1 && phase <= _phases.Length
            ? _phases[phase - 1]
            : throw new ArgumentOutOfRangeException(nameof(phase), phase, "La fase va de 1 a 5.");

    /// <summary>Cierra de una vez todos los subprocesos de una fase que no se va a correr y la recuerda.</summary>
    /// <exception cref="ArgumentOutOfRangeException">La fase no es una de las cinco del proceso.</exception>
    public void MarkPhaseOmitted(int phase)
    {
        PhaseProgress omitted = For(phase);

        omitted.MarkRan();
        omitted.MarkOmitted();

        if (_omitted.Add(phase))
        {
            OnPropertyChanged(nameof(OmittedPhases));
        }
    }

    /// <summary>
    /// S155: el lote de la sesión ya no está activo o se canceló. Los cinco anillos, contadores y marcas de la
    /// corrida vuelven a cero, para que no quede congelado el avance de una corrida anterior.
    /// </summary>
    public void ResetSessionRun()
    {
        _omitted.Clear();
        OnPropertyChanged(nameof(OmittedPhases));

        foreach (PhaseProgress phase in _phases)
        {
            phase.Reset();
        }

        OnPropertyChanged(nameof(ClosedCount));
        OnPropertyChanged(nameof(Fraction));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(PercentText));
    }

    /// <summary>
    /// S155: deja que la foto persistida decida el avance de las fases que corrieron en esta sesión. La siguiente
    /// llamada a <see cref="ApplyPersistedRun"/> las reconstruye desde el estado guardado.
    /// </summary>
    public void ForgetSessionRun()
    {
        foreach (PhaseProgress phase in _phases)
        {
            phase.ForgetSessionRun();
        }
    }

    /// <summary>
    /// S97: con un lote cargado y nada corriendo, las fases que quedaron COMPLETADA muestran su anillo y contador
    /// completos —sin inventar nada: la base dice que se terminaron— y el estado persistido del lote sigue a la
    /// vista. La fase en ejecución o esperando confirmación no dice cuántos pasos cerró: conserva el aviso de que su
    /// detalle no se guardó. Una fase pendiente queda en cero.
    /// </summary>
    /// <remarks>
    /// <para>
    /// La fase que corrió en esta sesión se salta mientras el avance vivo la alimenta; S97: completar las fases
    /// conserva el avance y sólo las paradas del analista reemplazan el <see cref="RunProgress"/> completo.
    /// </para>
    /// <para>
    /// S117: una fase que la base dejó FALLIDA o CANCELADA pero cuya fase posterior ya se ejecutó se muestra llena
    /// (100 %), porque las fases corren en orden y la siguiente demuestra que la anterior hizo su trabajo.
    /// </para>
    /// </remarks>
    public void ApplyPersistedRun(ExecutionSnapshot? execution)
    {
        foreach (PhaseProgress phase in _phases)
        {
            if (phase.HasRun)
            {
                continue;
            }

            PhaseStatus status = execution?.Phases.FirstOrDefault(row => row.Phase == phase.Phase)?.Status
                ?? PhaseStatus.PENDIENTE;

            phase.Reset();

            if (status == PhaseStatus.COMPLETADA || ShowsFullFromLaterPhase(execution, phase.Phase, status))
            {
                phase.MarkAllClosed();
                phase.MarkFinished();
            }
            else if (status is PhaseStatus.EN_EJECUCION or PhaseStatus.ESPERANDO_CONFIRMACION)
            {
                phase.MarkDetailUnavailable();
            }
        }
    }

    /// <summary>
    /// S117: la fase persistida llegó a ejecutarse. Es un criterio explícito y no una heurística: todo estado menos
    /// <see cref="PhaseStatus.PENDIENTE"/> prueba que la fase salió de pendiente y corrió.
    /// </summary>
    internal static bool PhaseRan(PhaseStatus status) => status != PhaseStatus.PENDIENTE;

    /// <summary>
    /// S117: alguna fase posterior a <paramref name="phase"/> ya se ejecutó según el estado persistido. Las fases
    /// corren en orden, así que una fase siguiente ejecutada demuestra que la anterior hizo su trabajo.
    /// </summary>
    internal static bool AnyLaterPhaseRan(ExecutionSnapshot? execution, int phase) =>
        execution is not null
        && execution.Phases.Any(row => row.Phase > phase && PhaseRan(row.Status));

    /// <summary>
    /// S117: la fase se muestra llena aunque la base la dejó <see cref="PhaseStatus.FALLIDA"/> o
    /// <see cref="PhaseStatus.CANCELADA"/>, porque una fase posterior ya se ejecutó. Sin ninguna fase posterior
    /// ejecutada la fase conserva su estado real y su anillo queda en cero.
    /// </summary>
    internal static bool ShowsFullFromLaterPhase(ExecutionSnapshot? execution, int phase, PhaseStatus status) =>
        status is PhaseStatus.FALLIDA or PhaseStatus.CANCELADA && AnyLaterPhaseRan(execution, phase);

    /// <summary>Cada parte que se cierra mueve la barra general; el resto de la fase no la toca.</summary>
    private void OnPhaseClosed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(PhaseProgress.ClosedCount))
        {
            return;
        }

        OnPropertyChanged(nameof(ClosedCount));
        OnPropertyChanged(nameof(Fraction));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(PercentText));
    }
}
