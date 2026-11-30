using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Una de las cinco fases tal como la pinta la pantalla Ejecución (ficha V1, §2.18): el número, el nombre,
/// el punto de estado, el porcentaje y el contador "procesados de total", más el anillo segmentado del §2.25.
/// </summary>
/// <remarks>
/// <para>
/// El ítem es uno solo por fase y por corrida: toma una vez el <see cref="PhaseProgress"/> de A74 y delega en
/// él las partes del anillo, el porcentaje y el paso en curso. Así el llenado del anillo continúa en lugar de
/// reiniciarse en cada refresco; la vista no vuelve a proyectar los ítems cuando el avance cambia.
/// </para>
/// <para>
/// La fila persistida (<c>PhaseExecution.ProcessedCount</c> y <c>TotalCount</c>) se relee con
/// <see cref="Update"/> sin recrear el ítem: es otra lectura de lo mismo, no el avance vivo del anillo.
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
    private string _dotFill = string.Empty;
    private string _dotStroke = string.Empty;
    private string _numberForeground = string.Empty;
    private bool _showsSpinner;
    private bool _hasKnownTotal;
    private double _progressValue;
    private string _percentageText = string.Empty;
    private string _countText = string.Empty;
    private bool _disposed;

    private ExecutionPhaseItem(int number, PhaseProgress progress)
    {
        Number = number;
        NumberText = number.ToString();
        Name = ExecutionLabels.PhaseName(number);
        Progress = progress;
        LoadSteps(number);
        progress.PropertyChanged += OnProgressChanged;

        ApplyNoBatch();
    }

    /// <summary>Número de la fase: 1 a 5.</summary>
    public int Number { get; }

    /// <summary>El número de la fase en texto.</summary>
    public string NumberText { get; }

    /// <summary>Nombre de la fase, en el orden del §3 del spec.</summary>
    public string Name { get; }

    /// <summary>Rótulo de la barra: "Fase 1 · Consolidación".</summary>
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

    /// <summary>Relleno del punto de estado.</summary>
    public string DotFill => _dotFill;

    /// <summary>Borde del punto de estado.</summary>
    public string DotStroke => _dotStroke;

    /// <summary>Color del número de la fase sobre el punto.</summary>
    public string NumberForeground => _numberForeground;

    /// <summary>La fase muestra el anillo de actividad en lugar del número.</summary>
    public bool ShowsSpinner => _showsSpinner;

    /// <summary>El número se oculta cuando el punto muestra el anillo de actividad.</summary>
    public bool ShowsNumber => !ShowsSpinner;

    /// <summary>La fase tiene un total persistido del que sale el porcentaje de la barra.</summary>
    public bool HasKnownTotal => _hasKnownTotal;

    /// <summary>Avance persistido de la fase, entre 0 y 100, para la barra.</summary>
    public double ProgressValue => _progressValue;

    /// <summary>Porcentaje persistido, redondeado sin decimales y con el símbolo: "42 %".</summary>
    public string PercentageText => _percentageText;

    /// <summary>Contador persistido: "1.234 de 4.500".</summary>
    public string CountText => _countText;

    /// <summary>Ítem de una fase cuando no hay ninguna ejecución: se lee "Sin lote" y el punto va vacío.</summary>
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

    /// <summary>Sin lote la fase se lee "Sin lote" y su punto va vacío: no es lo mismo que pendiente.</summary>
    private void ApplyNoBatch()
    {
        Set(ref _statusLabel, ExecutionLabels.NoBatchStatus, nameof(StatusLabel));
        Set(ref _statusName, ExecutionLabels.NoBatchStatus, nameof(StatusName));
        Set(ref _statusColor, ExecutionLabels.PendingColor, nameof(StatusColor));
        Set(ref _dotFill, "Transparent", nameof(DotFill));
        Set(ref _dotStroke, "#B4B4B4", nameof(DotStroke));
        Set(ref _numberForeground, "#7A7A7A", nameof(NumberForeground));
        SetShowsSpinner(false);
        Set(ref _hasKnownTotal, false, nameof(HasKnownTotal));
        Set(ref _progressValue, 0d, nameof(ProgressValue));
        Set(ref _percentageText, "—", nameof(PercentageText));
        Set(ref _countText, "—", nameof(CountText));
        SetIsWorking(false);
    }

    /// <summary>La fila persistida de una fase dentro de una ejecución. Sin fila se lee como pendiente.</summary>
    private void ApplyPhase(PhaseSnapshot? snapshot)
    {
        PhaseStatus status = snapshot?.Status ?? PhaseStatus.PENDIENTE;
        int processed = snapshot?.ProcessedCount ?? 0;
        int? total = snapshot?.TotalCount;

        bool hasKnownTotal = total is > 0;
        double progress = hasKnownTotal ? Math.Clamp(processed * 100.0 / total!.Value, 0, 100) : 0;
        string percentage = hasKnownTotal ? ExecutionLabels.Percentage(progress) : "—";
        string count = hasKnownTotal
            ? $"{ExecutionLabels.Count(processed)} de {ExecutionLabels.Count(total!.Value)}"
            : $"{ExecutionLabels.Count(processed)} procesados · total pendiente";

        Set(ref _statusLabel, ExecutionLabels.PhaseStatusLabel(status), nameof(StatusLabel));
        Set(ref _statusName, status.ToString(), nameof(StatusName));
        Set(ref _statusColor, ExecutionLabels.PhaseStatusColor(status), nameof(StatusColor));
        Set(ref _dotFill, FillFor(status), nameof(DotFill));
        Set(ref _dotStroke, StrokeFor(status), nameof(DotStroke));
        Set(ref _numberForeground, ForegroundFor(status), nameof(NumberForeground));
        SetShowsSpinner(status is PhaseStatus.EN_EJECUCION or PhaseStatus.ESPERANDO_CONFIRMACION);
        Set(ref _hasKnownTotal, hasKnownTotal, nameof(HasKnownTotal));
        Set(ref _progressValue, progress, nameof(ProgressValue));
        Set(ref _percentageText, percentage, nameof(PercentageText));
        Set(ref _countText, count, nameof(CountText));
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

    /// <summary>Completada, fallida y cancelada van con el punto lleno; el resto, con el borde pintado.</summary>
    private static string FillFor(PhaseStatus status) => status switch
    {
        PhaseStatus.COMPLETADA => ExecutionLabels.CompletedColor,
        PhaseStatus.FALLIDA => ExecutionLabels.FailedColor,
        PhaseStatus.CANCELADA => ExecutionLabels.CancelledColor,
        _ => "Transparent",
    };

    private static string StrokeFor(PhaseStatus status) => status switch
    {
        PhaseStatus.COMPLETADA => ExecutionLabels.CompletedColor,
        PhaseStatus.FALLIDA => ExecutionLabels.FailedColor,
        PhaseStatus.CANCELADA => ExecutionLabels.CancelledColor,
        PhaseStatus.EN_EJECUCION => ExecutionLabels.RunningColor,
        PhaseStatus.ESPERANDO_CONFIRMACION => ExecutionLabels.WaitingColor,
        _ => "#B4B4B4",
    };

    /// <summary>El número se lee en blanco sobre el punto lleno y con el color del estado sobre el vacío.</summary>
    private static string ForegroundFor(PhaseStatus status) => status switch
    {
        PhaseStatus.COMPLETADA or PhaseStatus.FALLIDA or PhaseStatus.CANCELADA => "White",
        PhaseStatus.EN_EJECUCION => ExecutionLabels.RunningColor,
        PhaseStatus.ESPERANDO_CONFIRMACION => ExecutionLabels.WaitingColor,
        _ => "#7A7A7A",
    };
}
