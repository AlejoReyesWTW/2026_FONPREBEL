using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>Estado de un subproceso dentro de su fase: pendiente, el que se está haciendo, cerrado o fallido.</summary>
public enum SubprocessState
{
    Pending,
    Current,
    Closed,
    Failed,
}

/// <summary>
/// S64: el avance observable de UNA fase. El total sale del catálogo —nunca se escribe a mano— y el avance es
/// la cantidad de subprocesos cerrados sobre ese total, así que el porcentaje sólo toma valores alcanzables
/// con partes enteras del anillo.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Current"/> es el primero de la fase que todavía no está cerrado; <see cref="Previous"/> y
/// <see cref="Next"/> son sus vecinos en el orden de ejecución y quedan nulos en los extremos, que es lo que
/// necesita la ruleta de pasos (S65).
/// </para>
/// <para>
/// Cerrar es idempotente: cerrar dos veces el mismo subproceso no mueve el conteo ni vuelve a avisar. Toda
/// notificación sale sólo de un valor que de verdad cambió. Un subproceso de otra fase es un error de
/// programación y se rechaza.
/// </para>
/// </remarks>
public sealed partial class PhaseProgress : ObservableObject
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    private readonly PhaseSubprocessInfo[] _steps;
    private readonly HashSet<PhaseSubprocess> _closed = [];
    private readonly HashSet<PhaseSubprocess> _failed = [];
    private int _omittedCount;
    private bool _finished;

    /// <param name="phase">Número de fase del §3 del spec: 1 a 5.</param>
    public PhaseProgress(int phase)
    {
        Phase = phase;
        _steps = [.. SubprocessCatalog.ForPhase(phase)];
    }

    /// <summary>Número de fase: 1 a 5.</summary>
    public int Phase { get; }

    /// <summary>Partes del anillo de esta fase, según el catálogo.</summary>
    public int Total => _steps.Length;

    /// <summary>Subprocesos cerrados de esta fase.</summary>
    public int ClosedCount => _closed.Count;

    /// <summary>Avance de la fase entre 0 y 1.</summary>
    public double Fraction => ClosedCount / (double)Total;

    /// <summary>El porcentaje de la fase redondeado al entero más cercano.</summary>
    public int Percent => PercentOf(ClosedCount, Total);

    /// <summary>El porcentaje exacto en texto español, sin el símbolo: "12,5" o "20".</summary>
    public string PercentText => PercentTextOf(ClosedCount, Total);

    /// <summary>El subproceso que se está haciendo: el primero que no está cerrado. Nulo si ya se cerró todo.</summary>
    public PhaseSubprocess? Current => IndexOfCurrent() is int index ? _steps[index].Id : null;

    /// <summary>El subproceso anterior a <see cref="Current"/>, para la ruleta. Nulo en el primero.</summary>
    public PhaseSubprocess? Previous => Neighbour(-1);

    /// <summary>El subproceso siguiente a <see cref="Current"/>, para la ruleta. Nulo en el último.</summary>
    public PhaseSubprocess? Next => Neighbour(1);

    /// <summary>
    /// A81 / §2.25.5: el último subproceso cerrado de la fase, en el orden del catálogo. Es el paso que la
    /// ruleta deja en el centro cuando la fase termina. Nulo si no se cerró ninguno.
    /// </summary>
    public PhaseSubprocess? LastClosed => IndexOfLastClosed() is int index ? _steps[index].Id : null;

    /// <summary>
    /// A81: la fase terminó. Mientras no termine, la ruleta busca el primer paso sin cerrar; al terminar deja
    /// en el centro el último que se cerró, porque el que sigue no lo está haciendo nadie.
    /// </summary>
    public bool IsFinished => _finished;

    /// <summary>Los subprocesos que fallaron y no se volvieron a cerrar.</summary>
    public IReadOnlySet<PhaseSubprocess> Failed => _failed;

    /// <summary>
    /// §2.25.6: la fase tiene un subproceso fallido, así que su anillo va con el color de error. Es un estado
    /// en problemas, no un avance: se apaga solo cuando esa parte se cierra.
    /// </summary>
    public bool IsFailed => _failed.Count > 0;

    /// <summary>
    /// §2.25.3: cuántas partes se cerraron por omisión (alerta y continuar). Cuentan para llegar al 100 %,
    /// pero el anillo las marca en ámbar para que una fase cerrada por omisión no se lea como trabajo hecho.
    /// </summary>
    public int OmittedCount
    {
        get => _omittedCount;
        set => SetProperty(ref _omittedCount, value);
    }

    /// <summary>Regla de tres de los dos modelos: cerrados sobre el total, redondeada al entero más cercano.</summary>
    internal static int PercentOf(int closed, int total) =>
        (int)Math.Round(closed * 100.0 / total, MidpointRounding.AwayFromZero);

    /// <summary>El mismo valor en texto español con un decimal como máximo, sin el símbolo de porcentaje.</summary>
    internal static string PercentTextOf(int closed, int total) =>
        Math.Round(closed * 100.0 / total, 1).ToString("0.#", Spanish);

    /// <summary>Cierra un subproceso de esta fase. Cerrarlo otra vez no cambia nada ni vuelve a avisar.</summary>
    /// <exception cref="ArgumentException">El subproceso no pertenece a esta fase.</exception>
    public void MarkClosed(PhaseSubprocess id)
    {
        EnsureOwnPhase(id);

        if (_closed.Contains(id))
        {
            return;
        }

        Snapshot before = Capture();
        bool wasFailed = _failed.Remove(id);

        _closed.Add(id);

        if (wasFailed)
        {
            OnPropertyChanged(nameof(Failed));
        }

        Announce(before);
    }

    /// <summary>
    /// La fase no se va a ejecutar: sus partes quedan cerradas y marcadas como omitidas, para que el anillo
    /// llegue al 100 % sin que una fase cerrada por omisión se lea como trabajo hecho.
    /// </summary>
    public void MarkOmitted()
    {
        foreach (PhaseSubprocessInfo step in _steps)
        {
            MarkClosed(step.Id);
        }

        OmittedCount = Total;
    }

    /// <summary>
    /// La fase terminó: se anuncia una sola vez y volver a llamarlo no cambia nada, como cerrar un subproceso. Ya no
    /// está trabajando, así que ninguno de sus pasos queda en curso.
    /// </summary>
    public void MarkFinished()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        SetWorking(false);
        OnPropertyChanged(nameof(IsFinished));
    }

    /// <summary>
    /// A92: la fase se reconstruyó desde el estado guardado y su detalle no quedó registrado. No se puede
    /// afirmar cuáles pasos alcanzaron a cerrarse, así que la tarjeta lo dice en vez de inventar un 0 %.
    /// </summary>
    public bool IsDetailUnavailable { get; private set; }

    /// <summary>
    /// A92: vuelve la fase a cero para reconstruirla desde el estado guardado. Es la única forma de deshacer lo
    /// que la pantalla mostraba: cerrar un subproceso durante la corrida nunca se deshace.
    /// </summary>
    /// <remarks>
    /// §2.24 (0.25): deshace también las marcas de la corrida, así que después de esto la fase vuelve a leerse como
    /// una fase que no corrió y su estado sale otra vez de la foto del lote.
    /// </remarks>
    public void Reset()
    {
        _closed.Clear();
        _failed.Clear();
        _finished = false;
        _omittedCount = 0;
        _ranInSession = false;
        _isWorking = false;
        _outcome = null;
        IsDetailUnavailable = false;
        AnnounceEverything();
    }

    /// <summary>A92: cierra todos los subprocesos porque el estado guardado dice que la fase quedó completada.</summary>
    public void MarkAllClosed()
    {
        foreach (PhaseSubprocessInfo step in _steps)
        {
            MarkClosed(step.Id);
        }
    }

    /// <summary>
    /// A92: la fase quedó a medias y el estado guardado no registró cuáles pasos se cerraron. Cuenta ninguno y
    /// la tarjeta lo dice; no se marca como omitida, porque nadie decidió no hacerla.
    /// </summary>
    public void MarkDetailUnavailable()
    {
        if (IsDetailUnavailable)
        {
            return;
        }

        IsDetailUnavailable = true;
        OnPropertyChanged(nameof(IsDetailUnavailable));
    }

    /// <summary>Deja registrada una falla sin contarla como cerrada, para que el avance no mienta.</summary>
    /// <exception cref="ArgumentException">El subproceso no pertenece a esta fase.</exception>
    public void MarkFailed(PhaseSubprocess id)
    {
        EnsureOwnPhase(id);

        if (_closed.Contains(id) || _failed.Contains(id))
        {
            return;
        }

        Snapshot before = Capture();

        _failed.Add(id);

        OnPropertyChanged(nameof(Failed));
        Announce(before);
    }

    /// <summary>
    /// Estado del subproceso dentro de su fase: cerrado, fallido, el que la fase está haciendo o pendiente. Un
    /// subproceso no puede estar cerrado y fallido a la vez. El que la fase está haciendo sólo se pinta «en curso»
    /// mientras <see cref="IsWorking"/> dice que la fase está trabajando; de esa decisión, que vive acá, sale la
    /// tarjeta del detalle, así que ella no guarda ninguna bandera propia (spec 0.27).
    /// </summary>
    /// <exception cref="ArgumentException">El subproceso no pertenece a esta fase.</exception>
    public SubprocessState StateOf(PhaseSubprocess id)
    {
        EnsureOwnPhase(id);

        if (_closed.Contains(id))
        {
            return SubprocessState.Closed;
        }

        if (_failed.Contains(id))
        {
            return SubprocessState.Failed;
        }

        return Current == id ? SubprocessState.Current : SubprocessState.Pending;
    }

    /// <summary>Avisa sólo los miembros cuyo valor cambió, y con el valor ya calculado.</summary>
    private void Announce(Snapshot before)
    {
        Snapshot after = Capture();

        if (before.ClosedCount != after.ClosedCount)
        {
            OnPropertyChanged(nameof(ClosedCount));
        }

        if (before.IsFailed != after.IsFailed)
        {
            OnPropertyChanged(nameof(IsFailed));
        }

        if (!before.Fraction.Equals(after.Fraction))
        {
            OnPropertyChanged(nameof(Fraction));
        }

        if (before.Percent != after.Percent)
        {
            OnPropertyChanged(nameof(Percent));
        }

        if (before.PercentText != after.PercentText)
        {
            OnPropertyChanged(nameof(PercentText));
        }

        if (before.Current != after.Current)
        {
            OnPropertyChanged(nameof(Current));
        }

        if (before.Previous != after.Previous)
        {
            OnPropertyChanged(nameof(Previous));
        }

        if (before.Next != after.Next)
        {
            OnPropertyChanged(nameof(Next));
        }

        if (before.LastClosed != after.LastClosed)
        {
            OnPropertyChanged(nameof(LastClosed));
        }
    }

    private Snapshot Capture() =>
        new(ClosedCount, Fraction, Percent, PercentText, IsFailed, Current, Previous, Next, LastClosed);

    /// <summary>A92: al reconstruir la fase desde el estado guardado se avisa todo, sin comparar contra un resto.</summary>
    private void AnnounceEverything()
    {
        OnPropertyChanged(nameof(ClosedCount));
        OnPropertyChanged(nameof(Fraction));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(Failed));
        OnPropertyChanged(nameof(OmittedCount));
        OnPropertyChanged(nameof(IsFinished));
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Previous));
        OnPropertyChanged(nameof(Next));
        OnPropertyChanged(nameof(LastClosed));
        OnPropertyChanged(nameof(IsDetailUnavailable));
        OnPropertyChanged(nameof(IsWorking));
    }

    private int? IndexOfCurrent()
    {
        int index = Array.FindIndex(_steps, step => !_closed.Contains(step.Id));

        return index < 0 ? null : index;
    }

    /// <summary>El índice del último subproceso cerrado: el que más avanzó en el orden del catálogo.</summary>
    private int? IndexOfLastClosed()
    {
        for (int index = _steps.Length - 1; index >= 0; index--)
        {
            if (_closed.Contains(_steps[index].Id))
            {
                return index;
            }
        }

        return null;
    }

    /// <summary>El vecino de <see cref="Current"/> en el orden del catálogo, o nulo si se sale de la fase.</summary>
    private PhaseSubprocess? Neighbour(int offset)
    {
        if (IndexOfCurrent() is not int index)
        {
            return null;
        }

        int neighbour = index + offset;

        return neighbour >= 0 && neighbour < _steps.Length ? _steps[neighbour].Id : null;
    }

    private void EnsureOwnPhase(PhaseSubprocess id)
    {
        if (Array.Exists(_steps, step => step.Id == id))
        {
            return;
        }

        throw new ArgumentException($"El subproceso {id} no pertenece a la fase {Phase}.", nameof(id));
    }

    /// <summary>Los valores que se avisan; se comparan antes y después de cerrar para no avisar de más.</summary>
    private readonly record struct Snapshot(
        int ClosedCount,
        double Fraction,
        int Percent,
        string PercentText,
        bool IsFailed,
        PhaseSubprocess? Current,
        PhaseSubprocess? Previous,
        PhaseSubprocess? Next,
        PhaseSubprocess? LastClosed);
}
