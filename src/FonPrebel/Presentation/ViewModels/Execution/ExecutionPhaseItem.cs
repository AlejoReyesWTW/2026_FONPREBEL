using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Una de las cinco fases tal como la pinta la pantalla Ejecución (ficha V1, §2.18): el número, el nombre,
/// el punto de estado y el anillo segmentado del §2.25 con el porcentaje de su centro.
/// </summary>
/// <remarks>
/// <para>
/// El ítem es uno solo por fase y por corrida: toma una vez el <see cref="PhaseProgress"/> de A74 y delega en
/// él las partes del anillo, el porcentaje y el paso en curso. Así el llenado del anillo continúa en lugar de
/// reiniciarse en cada refresco; la vista no vuelve a proyectar los ítems cuando el avance cambia.
/// </para>
/// <para>
/// La fila persistida de la fase se relee con <see cref="Update"/> sin recrear el ítem: de ahí sale el estado
/// del punto y el anillo de actividad. El avance que se pinta es el del anillo; A105 retiró la tarjeta que
/// además pedía el porcentaje y el contador de grupos de esa fila.
/// </para>
/// </remarks>
public sealed partial class ExecutionPhaseItem : ObservableObject, IDisposable
{
    /// <summary>
    /// S117: rótulo de una fase que la base dejó FALLIDA o CANCELADA pero cuyo anillo se muestra lleno porque una
    /// fase posterior ya se ejecutó. «Fallida» junto a un anillo al 100 % se lee contradictorio; «Completada con
    /// avisos» dice lo que pasó: la fase hizo su trabajo y quedó con avisos.
    /// </summary>
    private const string CompletedWithWarningsLabel = "Completada con avisos";

    /// <summary>El literal del estado «Completada con avisos», que se conserva como texto alternativo en la vista.</summary>
    private const string CompletedWithWarningsName = nameof(PhaseStatus.COMPLETADA);

    /// <summary>Los miembros que el ítem delega en su fase; se avisan cuando la fase los avisa.</summary>
    private static readonly HashSet<string> Delegated = new(StringComparer.Ordinal)
    {
        nameof(Total),
        nameof(ClosedCount),
        nameof(OmittedCount),
        nameof(IsFailed),
        nameof(PercentText),
        nameof(Current),
        nameof(Previous),
        nameof(Next),
        nameof(IsDetailUnavailable),
    };

    private string _statusLabel = string.Empty;
    private string _statusName = string.Empty;
    private string _statusColor = string.Empty;
    private bool _showsSpinner;
    private bool _disposed;

    private ExecutionPhaseItem(int number, PhaseProgress progress)
    {
        Number = number;
        Name = ExecutionLabels.PhaseName(number);
        Progress = progress;
        LoadSteps(number);
        progress.PropertyChanged += OnProgressChanged;

        ApplyNoBatch();
    }

    /// <summary>Número de la fase: 1 a 5.</summary>
    public int Number { get; }

    /// <summary>Nombre de la fase, en el orden del §3 del spec.</summary>
    public string Name { get; }

    /// <summary>Rótulo de la fase: "Fase 1 · Consolidación".</summary>
    public string Label => $"Fase {Number} · {Name}";

    /// <summary>El avance vivo de la fase: la fuente del anillo segmentado y de la tarjeta del detalle (A93).</summary>
    public PhaseProgress Progress { get; }

    /// <summary>Partes del anillo: los subprocesos de la fase, según el catálogo del §2.25.1.</summary>
    public int Total => Progress.Total;

    /// <summary>Partes cumplidas de la fase.</summary>
    public int ClosedCount => Progress.ClosedCount;

    /// <summary>Partes cerradas por omisión: cuentan como cumplidas y el anillo las marca en ámbar.</summary>
    public int OmittedCount => Progress.OmittedCount;

    /// <summary>La fase tiene un subproceso fallido: el anillo va con el color de error.</summary>
    public bool IsFailed => Progress.IsFailed;

    /// <summary>El porcentaje de la fase en texto español, con coma decimal y sin el símbolo: "12,5".</summary>
    public string PercentText => Progress.PercentText;

    /// <summary>El subproceso que se está haciendo: el primero de la fase que todavía no está cerrado.</summary>
    public PhaseSubprocess? Current => Progress.Current;

    /// <summary>El subproceso anterior al que se está haciendo; nulo en el primero.</summary>
    public PhaseSubprocess? Previous => Progress.Previous;

    /// <summary>El subproceso siguiente al que se está haciendo; nulo en el último.</summary>
    public PhaseSubprocess? Next => Progress.Next;

    /// <summary>
    /// A92: la fase quedó a medias y su detalle no se guardó. La tarjeta lo dice en vez de mostrar un 0 % que se
    /// leería como «no se hizo nada».
    /// </summary>
    public bool IsDetailUnavailable => Progress.IsDetailUnavailable;

    /// <summary>A92: el aviso de una fase cortada a la mitad; vacío en una completada o en una pendiente.</summary>
    public string StepDetailNote => IsDetailUnavailable ? ExecutionLabels.InterruptedStepDetail : string.Empty;

    /// <summary>Etiqueta legible del estado persistido de la fase.</summary>
    public string StatusLabel => _statusLabel;

    /// <summary>El literal del estado, que se conserva como texto alternativo en la vista.</summary>
    public string StatusName => _statusName;

    /// <summary>Color del estado de la fase.</summary>
    public string StatusColor => _statusColor;

    /// <summary>La fase muestra el anillo de actividad en lugar del número.</summary>
    public bool ShowsSpinner => _showsSpinner;

    /// <summary>El número se oculta cuando el punto muestra el anillo de actividad.</summary>
    public bool ShowsNumber => !ShowsSpinner;

    /// <summary>Ítem de una fase cuando no hay ninguna ejecución: se lee "Sin lote".</summary>
    public static ExecutionPhaseItem WithoutBatch(int number) => new(number, new PhaseProgress(number));

    /// <summary>Ítem de una fase dentro de una ejecución, con el avance vivo de su fase.</summary>
    public static ExecutionPhaseItem ForPhase(int number, PhaseSnapshot? snapshot) =>
        ForPhase(number, snapshot, new PhaseProgress(number));

    /// <summary>Ítem de una fase que delega el anillo en el avance vivo de esa fase.</summary>
    public static ExecutionPhaseItem ForPhase(int number, PhaseSnapshot? snapshot, PhaseProgress progress)
    {
        ExecutionPhaseItem item = new(number, progress);

        item.ApplyPhase(execution: null, snapshot);

        return item;
    }

    /// <summary>
    /// Relee la fila persistida de la fase sin recrear el ítem: el anillo conserva su avance vivo. §2.24 (0.25):
    /// la fase que corrió en esta sesión conserva además el estado con el que la dejó la corrida, así que una foto
    /// del lote —o su ausencia— no la reescribe ni la devuelve a «Sin lote».
    /// </summary>
    /// <param name="finishedRunOnScreen">
    /// S161: el tablero está mostrando el resultado de la corrida que terminó en esta sesión y la base ya no trae
    /// el lote como activo. La fase que no llegó a correr está pendiente de ese lote, no «Sin lote».
    /// </param>
    public void Update(ExecutionSnapshot? execution, bool finishedRunOnScreen = false)
    {
        if (Progress.HasRun)
        {
            ApplyRunOutcome();

            return;
        }

        if (execution is null)
        {
            if (finishedRunOnScreen)
            {
                ApplyStatus(PhaseStatus.PENDIENTE);
            }
            else
            {
                ApplyNoBatch();
            }

            return;
        }

        ApplyPhase(execution, execution.Phases.FirstOrDefault(phase => phase.Phase == Number));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Progress.PropertyChanged -= OnProgressChanged;
    }

    /// <summary>Sin lote la fase se lee "Sin lote": no es lo mismo que pendiente.</summary>
    private void ApplyNoBatch() => ApplyStatus(
        ExecutionLabels.NoBatchStatus,
        ExecutionLabels.NoBatchStatus,
        ExecutionLabels.PendingColor,
        working: false);

    /// <summary>
    /// La fila persistida de una fase dentro de una ejecución. Sin fila se lee como pendiente. S117: si la base la
    /// dejó FALLIDA o CANCELADA pero una fase posterior ya se ejecutó, el anillo se llena y el estado visible lo
    /// acompaña: se lee «Completada con avisos», en ámbar, en lugar de «Fallida» en rojo junto a un 100 %.
    /// </summary>
    private void ApplyPhase(ExecutionSnapshot? execution, PhaseSnapshot? snapshot)
    {
        if (snapshot is not null && RunProgress.ShowsFullFromLaterPhase(execution, Number, snapshot.Status))
        {
            ApplyStatus(
                CompletedWithWarningsLabel,
                CompletedWithWarningsName,
                ExecutionLabels.WaitingColor,
                working: false);

            return;
        }

        ApplyStatus(snapshot?.Status ?? PhaseStatus.PENDIENTE);
    }

    /// <summary>
    /// §2.24 (0.25): el estado de una fase que corrió en esta sesión. Manda el desenlace que la corrida registró
    /// —completada, fallida o cancelada—; una fase cerrada por omisión se lee «Omitida», que es lo que pasó, y no
    /// un trabajo hecho ni un cero.
    /// </summary>
    private void ApplyRunOutcome()
    {
        if (!Progress.HasRun)
        {
            return;
        }

        if (Progress.OmittedCount > 0)
        {
            ApplyStatus(
                ExecutionLabels.OmittedPhaseLabel,
                ExecutionLabels.OmittedPhaseName,
                ExecutionLabels.CancelledColor,
                working: false);

            return;
        }

        ApplyStatus(Progress.RunOutcome ?? PhaseStatus.EN_EJECUCION);
    }

    /// <summary>Un estado del catálogo persistido: su etiqueta, su literal, su color y si enciende el anillo.</summary>
    private void ApplyStatus(PhaseStatus status) =>
        ApplyStatus(
            ExecutionLabels.PhaseStatusLabel(status),
            status.ToString(),
            ExecutionLabels.PhaseStatusColor(status),
            status is PhaseStatus.EN_EJECUCION or PhaseStatus.ESPERANDO_CONFIRMACION);

    /// <summary>
    /// Escribe el estado de la fase en un solo paso: la vista no tiene forma de leerlo a medias. Si la fase está
    /// trabajando se lo dice a su avance, que es el único que decide en qué paso va la tarjeta (spec 0.27).
    /// </summary>
    private void ApplyStatus(string label, string name, string color, bool working)
    {
        Set(ref _statusLabel, label, nameof(StatusLabel));
        Set(ref _statusName, name, nameof(StatusName));
        Set(ref _statusColor, color, nameof(StatusColor));
        SetShowsSpinner(working);
        Progress.SetWorking(working);
    }

    /// <summary>Cada miembro que la fase avisa se reanuncia desde el ítem; el resto no se toca.</summary>
    private void OnProgressChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not { } name)
        {
            return;
        }

        if (Delegated.Contains(name))
        {
            OnPropertyChanged(name);
        }

        if (name == nameof(PhaseProgress.IsDetailUnavailable))
        {
            OnPropertyChanged(nameof(StepDetailNote));
        }

        // §2.24 (0.25): el estado de la fase que corre se sigue solo; al terminar queda el desenlace de la corrida.
        if (name is nameof(PhaseProgress.HasRun) or nameof(PhaseProgress.RunOutcome))
        {
            ApplyRunOutcome();
        }

        // Spec 0.27: la tarjeta se rearma con cualquier aviso de la fase. Una lista de nombres elegidos a mano dejó
        // afuera movimientos que el anillo sí pintaba, y la tarjeta esperaba al final de la fase para llenarse.
        RefreshSteps();
    }

    private void SetShowsSpinner(bool value)
    {
        if (_showsSpinner == value)
        {
            return;
        }

        _showsSpinner = value;
        OnPropertyChanged(nameof(ShowsSpinner));
        OnPropertyChanged(nameof(ShowsNumber));
    }

    /// <summary>Avisa sólo lo que de verdad cambió: la vista no repinta por gusto.</summary>
    private void Set<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(propertyName);
    }
}
