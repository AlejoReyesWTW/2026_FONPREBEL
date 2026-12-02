using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// §2.24 (spec 0.25) «El avance no se borra al terminar»: además del conteo de subprocesos, la fase guarda dos
/// cosas de la corrida de esta sesión —que corrió y con qué estado la dejó—, para que el anillo y su tooltip se
/// pinten con lo que de verdad pasó y una foto vieja del lote no los devuelva a cero.
/// </summary>
/// <remarks>
/// <para>
/// Sólo la corrida escribe estas dos marcas. La reconstrucción desde el estado guardado —<see cref="Reset"/> y
/// <see cref="MarkAllClosed"/>— no las toca, y por eso una fase leída de la base no se confunde con una que corrió:
/// una fase que corrió manda sobre la foto, y una que no corrió se sigue leyendo del lote como siempre.
/// </para>
/// <para>
/// Vive aparte de <c>PhaseProgress.cs</c> para que ese archivo siga siendo el conteo del anillo y éste el
/// desenlace de la corrida, como pide S2.
/// </para>
/// </remarks>
public sealed partial class PhaseProgress
{
    private bool _ranInSession;
    private PhaseStatus? _outcome;

    /// <summary>La fase corrió en esta sesión: su avance y su estado son los de la corrida, no los de la foto.</summary>
    public bool HasRun => _ranInSession;

    /// <summary>
    /// El estado con el que la corrida dejó la fase: completada, fallida o cancelada. Mientras la fase corre —o si
    /// quedó detenida sin un desenlace— vale «en ejecución», que es lo que está haciendo donde el analista mira.
    /// Nulo en una fase que no corrió.
    /// </summary>
    public PhaseStatus? RunOutcome => !_ranInSession
        ? null
        : _outcome ?? (IsFailed ? PhaseStatus.FALLIDA : PhaseStatus.EN_EJECUCION);

    /// <summary>Marca que la corrida empezó esta fase: desde acá su avance ya no se reconstruye desde la base.</summary>
    internal void MarkRan()
    {
        if (_ranInSession)
        {
            return;
        }

        _ranInSession = true;
        OnPropertyChanged(nameof(HasRun));
        OnPropertyChanged(nameof(RunOutcome));
    }

    /// <summary>
    /// Deja el desenlace que la corrida registró para la fase. Es el mismo valor que se guarda en el lote, así que
    /// el tooltip del anillo y el estado persistido no pueden decir cosas distintas.
    /// </summary>
    internal void MarkRunOutcome(PhaseStatus outcome)
    {
        bool wasRunning = _ranInSession;
        bool changed = _outcome != outcome;

        _ranInSession = true;
        _outcome = outcome;

        if (!wasRunning)
        {
            OnPropertyChanged(nameof(HasRun));
        }

        if (changed || !wasRunning)
        {
            OnPropertyChanged(nameof(RunOutcome));
        }
    }
}
