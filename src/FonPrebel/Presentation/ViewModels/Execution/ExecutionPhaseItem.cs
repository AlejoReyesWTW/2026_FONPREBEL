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
public sealed class ExecutionPhaseItem : ObservableObject, IDisposable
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
    };

    /// <summary>Los avisos de la fase que cambian los tres rótulos de la ruleta (§2.25.5).</summary>
    private static readonly HashSet<string> MovesTheRoulette = new(StringComparer.Ordinal)
    {
        nameof(OmittedCount),
        nameof(Current),
        nameof(Previous),
        nameof(Next),

        // A81: al terminar la fase el centro pasa al último paso cerrado, así que el aviso también la mueve.
        nameof(PhaseProgress.IsFinished),
    };

    /// <summary>Los subprocesos de esta fase, en orden de ejecución: de acá salen los nombres de la ruleta.</summary>
    private readonly IReadOnlyList<PhaseSubprocessInfo> _steps;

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
    private string _currentStepText = string.Empty;
    private string _previousStepText = string.Empty;
    private string _nextStepText = string.Empty;
    private bool _disposed;

    private ExecutionPhaseItem(int number, PhaseProgress progress)
    {
        Number = number;
        NumberText = number.ToString();
        Name = ExecutionLabels.PhaseName(number);
        Progress = progress;
        _steps = SubprocessCatalog.ForPhase(number);
        progress.PropertyChanged += OnProgressChanged;

        ApplyNoBatch();
        RefreshStepTexts();
    }

    /// <summary>Número de la fase: 1 a 5.</summary>
    public int Number { get; }

    /// <summary>El número de la fase en texto.</summary>
    public string NumberText { get; }

    /// <summary>Nombre de la fase, en el orden del §3 del spec.</summary>
    public string Name { get; }

    /// <summary>Rótulo de la barra: "Fase 1 · Consolidación".</summary>
    public string Label => $"Fase {Number} · {Name}";

    /// <summary>El avance vivo de la fase: la fuente del anillo segmentado y de la ruleta de pasos (A76).</summary>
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

    /// <summary>El subproceso que se está haciendo, para la ruleta de pasos.</summary>
    public PhaseSubprocess? Current => Progress.Current;

    /// <summary>El subproceso anterior al que se está haciendo; nulo en el primero.</summary>
    public PhaseSubprocess? Previous => Progress.Previous;

    /// <summary>El subproceso siguiente al que se está haciendo; nulo en el último.</summary>
    public PhaseSubprocess? Next => Progress.Next;

    /// <summary>
    /// §2.25.5: el nombre del paso que va en el centro de la ruleta. Una fase omitida no simula pasos: dice
    /// "Omitida".
    /// </summary>
    public string CurrentStepText => _currentStepText;

    /// <summary>El nombre del paso de arriba; vacío en el primer paso, porque la ruleta no da vueltas en círculo.</summary>
    public string PreviousStepText => _previousStepText;

    /// <summary>El nombre del paso de abajo; vacío en el último paso, por la misma razón.</summary>
    public string NextStepText => _nextStepText;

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

        if (MovesTheRoulette.Contains(name))
        {
            RefreshStepTexts();
        }
    }

    /// <summary>
    /// §2.25.5 / A81: los tres rótulos de la ruleta, con el nombre que el catálogo del §2.25.1 le da a cada paso,
    /// en este orden: una fase omitida dice "Omitida" y no simula pasos; una fase terminada deja en el centro el
    /// último paso cerrado, con el anterior arriba y nada abajo; mientras corre, el centro es el primer paso sin
    /// cerrar. Sólo se avisa lo que de verdad cambió, para que la ruleta no gire cuando el paso es el mismo.
    /// </summary>
    private void RefreshStepTexts()
    {
        if (OmittedCount > 0)
        {
            Set(ref _currentStepText, ExecutionLabels.OmittedStepText, nameof(CurrentStepText));
            Set(ref _previousStepText, string.Empty, nameof(PreviousStepText));
            Set(ref _nextStepText, string.Empty, nameof(NextStepText));

            return;
        }

        if (Progress.IsFinished)
        {
            PhaseSubprocess? lastClosed = Progress.LastClosed;

            ShowSteps(StepBefore(lastClosed), lastClosed, next: null);

            return;
        }

        ShowSteps(Progress.Previous, Progress.Current, Progress.Next);
    }

    /// <summary>Los tres rótulos de la ruleta, cada uno con el nombre del paso que le toca.</summary>
    private void ShowSteps(PhaseSubprocess? previous, PhaseSubprocess? current, PhaseSubprocess? next)
    {
        Set(ref _currentStepText, StepName(current), nameof(CurrentStepText));
        Set(ref _previousStepText, StepName(previous), nameof(PreviousStepText));
        Set(ref _nextStepText, StepName(next), nameof(NextStepText));
    }

    /// <summary>El nombre del catálogo del subproceso; vacío si no hay paso, que es lo que lee la ruleta.</summary>
    private string StepName(PhaseSubprocess? step)
    {
        int index = step is PhaseSubprocess id ? IndexOf(id) : -1;

        return index >= 0 ? _steps[index].Name : string.Empty;
    }

    /// <summary>El subproceso anterior a uno de esta fase: es el vecino de arriba del último paso cerrado.</summary>
    private PhaseSubprocess? StepBefore(PhaseSubprocess? step)
    {
        int index = step is PhaseSubprocess id ? IndexOf(id) : -1;

        return index > 0 ? _steps[index - 1].Id : null;
    }

    /// <summary>El lugar de un subproceso en el orden de ejecución de la fase; -1 si no es de esta fase.</summary>
    private int IndexOf(PhaseSubprocess step)
    {
        for (int index = 0; index < _steps.Count; index++)
        {
            if (_steps[index].Id == step)
            {
                return index;
            }
        }

        return -1;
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
