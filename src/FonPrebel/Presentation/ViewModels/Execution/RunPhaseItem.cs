using CommunityToolkit.Mvvm.ComponentModel;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Una de las fases que la pantalla Ejecución corre desde el botón INICIAR (S51 y T1): el número, el nombre,
/// el estado visible, el anillo de actividad y la línea con lo que pasó en esa fase.
/// </summary>
/// <remarks>
/// Es estado de pantalla, no de la base: las fases se marcan acá mientras el proceso corre y su estado
/// persistido vive en <c>PhaseExecution</c>. Los cinco estados posibles son los que el analista lee:
/// pendiente, en curso, listo, con error u omitida.
/// </remarks>
public sealed partial class RunPhaseItem : ObservableObject
{
    /// <summary>Todavía no se corrió nada en esta fase.</summary>
    public const string PendingState = "Pendiente";

    /// <summary>La fase está trabajando en este momento.</summary>
    public const string RunningState = "En curso";

    /// <summary>La fase terminó bien.</summary>
    public const string DoneState = "Listo";

    /// <summary>La fase terminó con un problema y no dejó seguir.</summary>
    public const string FailedState = "Con error";

    /// <summary>La fase no se ejecutó porque falta lo que necesita; el motivo va en el detalle (§2.24.1).</summary>
    public const string OmittedState = "Omitida";

    /// <summary>El analista canceló la corrida con esta fase en curso (§2.27 regla 4).</summary>
    public const string CancelledState = "Cancelada";

    [ObservableProperty]
    private string _stateLabel = PendingState;

    [ObservableProperty]
    private string _statusColor = ExecutionLabels.PendingColor;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNumber))]
    private bool _showsSpinner;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    private bool _hasDetail;

    public RunPhaseItem(int number, string name)
    {
        Number = number;
        Name = name;
    }

    /// <summary>Número de la fase en el orden del §3 del spec: 1, 2 o 3.</summary>
    public int Number { get; }

    /// <summary>Nombre de la fase para el analista: «Lectura», «Completado» o «PDFs».</summary>
    public string Name { get; }

    /// <summary>Rótulo completo: "Fase 1 · Lectura".</summary>
    public string Label => $"Fase {Number} · {Name}";

    /// <summary>El número se oculta cuando el punto muestra el anillo de actividad.</summary>
    public bool ShowsNumber => !ShowsSpinner;

    /// <summary>Vuelve al estado inicial, como si el proceso no hubiera corrido.</summary>
    internal void Reset()
    {
        StateLabel = PendingState;
        StatusColor = ExecutionLabels.PendingColor;
        ShowsSpinner = false;
        SetDetail(string.Empty);
    }

    /// <summary>Marca la fase en curso y enciende su anillo de actividad.</summary>
    internal void Begin()
    {
        StateLabel = RunningState;
        StatusColor = ExecutionLabels.RunningColor;
        ShowsSpinner = true;
        SetDetail(string.Empty);
    }

    /// <summary>Marca la fase terminada, con la línea de lo que hizo.</summary>
    internal void Complete(string detail)
    {
        StateLabel = DoneState;
        StatusColor = ExecutionLabels.CompletedColor;
        ShowsSpinner = false;
        SetDetail(detail);
    }

    /// <summary>Marca la fase terminada con un problema, con el motivo a la vista.</summary>
    internal void Fail(string detail)
    {
        StateLabel = FailedState;
        StatusColor = ExecutionLabels.FailedColor;
        ShowsSpinner = false;
        SetDetail(detail);
    }

    /// <summary>
    /// La fase no se ejecutó: no es un error de la aplicación ni un trabajo hecho, así que se lee «Omitida»
    /// con el motivo que la dejó afuera (§2.24.1).
    /// </summary>
    internal void Omit(string detail)
    {
        StateLabel = OmittedState;
        StatusColor = ExecutionLabels.CancelledColor;
        ShowsSpinner = false;
        SetDetail(detail);
    }

    /// <summary>
    /// §2.27 regla 4: el analista canceló la corrida mientras esta fase estaba en curso. Se lee «Cancelada» con
    /// su motivo, que no es lo mismo que omitida ni que fallida.
    /// </summary>
    internal void Cancel(string detail)
    {
        StateLabel = CancelledState;
        StatusColor = ExecutionLabels.CancelledColor;
        ShowsSpinner = false;
        SetDetail(detail);
    }

    private void SetDetail(string detail)
    {
        Detail = detail;
        HasDetail = detail.Length > 0;
    }
}
