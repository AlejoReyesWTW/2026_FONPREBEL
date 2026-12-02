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
    /// A92 / §2.24 (0.25): con un lote cargado y nada corriendo, las fases se leen desde el estado guardado de la
    /// corrida —una completada cuenta todos sus subprocesos, una pendiente ninguno y una cortada a la mitad ninguno,
    /// con el aviso de que su detalle no se guardó—. Es una sola fuente para los cinco anillos, la barra general y
    /// las tarjetas del detalle.
    /// </summary>
    /// <remarks>
    /// «El avance no se borra al terminar»: la fase que corrió en esta sesión se salta. Su anillo y su tooltip son
    /// los que produjo la corrida, así que ninguna foto —ni la de un lote que ya se cerró, ni la que se leyó antes
    /// de empezar— puede devolverla a cero ni a «Sin lote».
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

            if (status == PhaseStatus.COMPLETADA)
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
