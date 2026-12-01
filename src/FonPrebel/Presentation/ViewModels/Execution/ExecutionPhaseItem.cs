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

        item.ApplyPhase(snapshot);

        return item;
    }

    /// <summary>Relee la fila persistida de la fase sin recrear el ítem: el anillo conserva su avance vivo.</summary>
    public void Update(ExecutionSnapshot? execution)
    {
        if (execution is null)
        {
            ApplyNoBatch();

            return;
        }

        ApplyPhase(execution.Phases.FirstOrDefault(phase => phase.Phase == Number));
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
    private void ApplyNoBatch()
    {
        Set(ref _statusLabel, ExecutionLabels.NoBatchStatus, nameof(StatusLabel));
        Set(ref _statusName, ExecutionLabels.NoBatchStatus, nameof(StatusName));
        Set(ref _statusColor, ExecutionLabels.PendingColor, nameof(StatusColor));
        SetShowsSpinner(false);
        SetIsWorking(false);
    }

    /// <summary>La fila persistida de una fase dentro de una ejecución. Sin fila se lee como pendiente.</summary>
    private void ApplyPhase(PhaseSnapshot? snapshot)
    {
        PhaseStatus status = snapshot?.Status ?? PhaseStatus.PENDIENTE;

        Set(ref _statusLabel, ExecutionLabels.PhaseStatusLabel(status), nameof(StatusLabel));
        Set(ref _statusName, status.ToString(), nameof(StatusName));
        Set(ref _statusColor, ExecutionLabels.PhaseStatusColor(status), nameof(StatusColor));
        SetShowsSpinner(status is PhaseStatus.EN_EJECUCION or PhaseStatus.ESPERANDO_CONFIRMACION);
        SetIsWorking(status is PhaseStatus.EN_EJECUCION or PhaseStatus.ESPERANDO_CONFIRMACION);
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

        OnStepOfProgressChanged(name);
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
