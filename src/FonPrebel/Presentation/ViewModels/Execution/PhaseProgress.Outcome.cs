using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// §2.24 (spec 0.25) «El avance no se borra al terminar»: además del conteo de subprocesos, la fase guarda lo
/// que la corrida de esta sesión dice de ella —que corrió, con qué estado la dejó y si está trabajando ahora—, para
/// que el anillo, su tooltip y la tarjeta del detalle se pinten con lo que de verdad pasó y una foto vieja del lote
/// no los devuelva a cero.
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
    private bool _isWorking;
    private PhaseStatus? _outcome;

    /// <summary>La fase corrió en esta sesión: su avance y su estado son los de la corrida, no los de la foto.</summary>
    public bool HasRun => _ranInSession;

    /// <summary>
    /// Spec 0.27, reglas 1 y 2: la fase está trabajando en este instante. Es la única fuente que decide si uno de
    /// sus subprocesos está en curso: <see cref="StateOf"/> dice cuál es el que va, y esta marca dice si de verdad
    /// lo está haciendo. Las dos viven acá, así que el anillo y la tarjeta del detalle no pueden decir cosas
    /// distintas: los dos leen de este objeto y nadie más guarda una copia.
    /// </summary>
    public bool IsWorking => _isWorking;

    /// <summary>
    /// Lo escribe la pantalla cuando resuelve el estado de la fase, con el mismo valor que enciende el anillo de
    /// actividad: una fase en ejecución o esperando confirmación está trabajando, y una pendiente, cerrada o
    /// fallida no. Volver a poner el mismo valor no avisa ni repinta la tarjeta.
    /// </summary>
    internal void SetWorking(bool value) => SetProperty(ref _isWorking, value);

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
    /// S155: la corrida terminó y su foto persistida vuelve a mandar. No borra el conteo —lo reconstruye
    /// <see cref="Reset"/> desde el estado guardado—; sólo suelta las marcas de esta sesión.
    /// </summary>
    internal void ForgetSessionRun()
    {
        bool hadRun = _ranInSession;
        bool hadOutcome = _outcome is not null;
        bool wasWorking = _isWorking;

        _ranInSession = false;
        _outcome = null;
        _isWorking = false;

        if (hadRun)
        {
            OnPropertyChanged(nameof(HasRun));
        }

        if (hadRun || hadOutcome)
        {
            OnPropertyChanged(nameof(RunOutcome));
        }

        if (wasWorking)
        {
            OnPropertyChanged(nameof(IsWorking));
        }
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
