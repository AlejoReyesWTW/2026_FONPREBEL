using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// El contexto de la corrida de las fases 1 y 2: las piezas que la pantalla necesita, las rutas y hojas
/// guardadas en Configuración, la confirmación previa a escribir y la lectura de cada clave.
/// </summary>
/// <remarks>
/// Va aparte de <c>ExecutionViewModel.Run.cs</c> para que el archivo del flujo quede corto y se lea de arriba
/// abajo, como pide S2. El flujo —fase 1, fase 2 y el avance de los subprocesos— vive en el otro archivo.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>La escritura nunca arranca sola: el analista ve la ruta y los conteos antes de confirmar.</summary>
    private static bool ConfirmWrite(IConfirmationDialog dialog, string planillaPath, PlanillaFillPlan plan, EmailSendPeriod period)
    {
        string message =
            $"Se va a escribir en este archivo:\n\n{planillaPath}\n\n" +
            ExecutionNotices.ConfirmationGroups(plan) +
            $"Cuotas a completar: {plan.Values.Count}.\n" +
            $"Totales por grupo: {plan.Totals.Count}.\n" +
            $"Celdas a combinar: {RunTrace.Combinations(plan)}.\n\n" +
            "Antes de escribir se guarda una copia de respaldo del archivo, junto a él, en la carpeta " +
            $"Respaldo\\{period.Year:0000}\\{period.MonthNumber:00}. Si algo falla, el archivo original no se toca.\n\n" +
            "El archivo se sobrescribe en el lugar y no se puede deshacer. ¿Escribir?";

        return dialog.Confirm("Escribir la PLANILLA", message);
    }

    /// <summary>Las piezas del proceso; sin todas ellas la pantalla no lee ni escribe nada.</summary>
    private RunTools? ResolveTools() =>
        _configuration is null || _workbooks is null || _calculator is null || _writer is null || _confirmationDialog is null
            ? null
            : new RunTools(_configuration, _workbooks, _calculator, _writer, _confirmationDialog);

    /// <summary>Lee las cuatro claves del proceso; si falta alguna no hay nada que leer (S42).</summary>
    private static async Task<RunSettings?> ReadRunSettingsAsync(RunTools tools)
    {
        string? basePath = await ReadTextAsync(tools, AppConfigurationKeys.ConsolidadoPath).ConfigureAwait(true);
        string? planillaPath = await ReadTextAsync(tools, AppConfigurationKeys.PlanillaPath).ConfigureAwait(true);
        string? baseSheet = await ReadTextAsync(tools, AppConfigurationKeys.ConsolidatedSheet).ConfigureAwait(true);
        string? planillaSheet = await ReadTextAsync(tools, AppConfigurationKeys.PlanillaSheet).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(basePath)
            || string.IsNullOrWhiteSpace(planillaPath)
            || string.IsNullOrWhiteSpace(baseSheet)
            || string.IsNullOrWhiteSpace(planillaSheet))
        {
            return null;
        }

        return new RunSettings(basePath, baseSheet, planillaPath, planillaSheet, EmailSendText.PeriodFromSheet(planillaSheet, DateTime.Now));
    }

    /// <summary>
    /// S59: la alerta amarilla aparece cuando la corrida escribió el resto y dejó grupos sin completar; cuando
    /// dejó todo completo se apaga, y al empezar otra corrida la apaga <see cref="ResetRun"/>.
    /// </summary>
    private void ShowIncompleteCellsAlert(PlanillaFillPlan plan)
    {
        HasIncompleteCellsAlert = plan.UntouchedGroups.Count > 0;
        IncompleteCellsCountText = HasIncompleteCellsAlert
            ? ExecutionNotices.IncompleteCellsCount(plan.UntouchedGroups.Count, plan.Groups)
            : string.Empty;
    }

    /// <summary>
    /// S57: cada grupo que quedó sin tocar se escribe como aviso —queda en <c>ejecucion.log</c> en el orden de la
    /// corrida— y, por la marca del evento, también en <c>inconsistencias.log</c>, que es la que se revisa para
    /// decidir qué corregir. <c>errores.log</c> no recibe nada de esto.
    /// </summary>
    private static void LogInconsistencies(WorkbookSheet target, PlanillaFillPlan plan)
    {
        foreach (string line in InconsistencyLines.From(target.SheetName, plan))
        {
            InconsistencyLog.Write(Log.Logger, line);
        }
    }

    private static async Task<string?> ReadTextAsync(RunTools tools, string key)
    {
        ConfigurationReadResult<string> read = await tools.Configuration.ReadTextAsync(key).ConfigureAwait(true);

        return read.Succeeded ? read.Value : null;
    }

    /// <summary>Publica el resultado general de la corrida; nunca afirma que se escribió si no se escribió.</summary>
    private void ShowRunResult(string text)
    {
        RunResultText = text;
        HasRunResult = text.Length > 0;
    }

    /// <summary>Mientras el proceso corre, la acción principal es pausa y su tooltip lo dice.</summary>
    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        OnPropertyChanged(nameof(CanRequestStop));
        OnPropertyChanged(nameof(ShowsCancelAction));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CancelToolTip));
        OnPropertyChanged(nameof(ShowsStopHereAction));
        OnPropertyChanged(nameof(CanStopHere));
        OnPropertyChanged(nameof(StopHereToolTip));
        OnPropertyChanged(nameof(ShowsInterruptedActions));
        OnPropertyChanged(nameof(CanResumeInterrupted));
        OnPropertyChanged(nameof(CanCancelInterrupted));
        NotifyPrimaryActionChanged();
        StartCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        RequestStopCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        StopHereCommand.NotifyCanExecuteChanged();
        CancelInterruptedCommand.NotifyCanExecuteChanged();
        NotifySendEmailsChanged();
    }

    /// <summary>
    /// A95: la marca de pausa. Se consulta sólo entre pasos —antes del respaldo y después del reemplazo
    /// atómico—, nunca dentro de la escritura: un pulso durante el reemplazo deja la marca para después.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRequestStop))]
    [NotifyPropertyChangedFor(nameof(PauseToolTip))]
    [NotifyCanExecuteChangedFor(nameof(RequestStopCommand))]
    private bool _isStopRequested;

    /// <summary>La pausa pedida cambia el tooltip y el habilitado de la misma acción principal.</summary>
    partial void OnIsStopRequestedChanged(bool value) => NotifyPrimaryActionChanged();

    /// <summary>
    /// A98: la pausa que el analista pidió en esta sesión. Es lo único que pinta el botón de amarillo: un lote
    /// cargado de la base no es una pausa. Se limpia al empezar otra corrida.
    /// </summary>
    [ObservableProperty]
    private bool _isPausedByAnalyst;

    /// <summary>La pausa del analista cambia el color, el tooltip y el nombre accesible del único botón.</summary>
    partial void OnIsPausedByAnalystChanged(bool value) => NotifyPrimaryActionChanged();

    /// <summary>
    /// A95: los cuatro estados visuales de la única acción principal de la pantalla. Las palabras son las del
    /// analista: sin configurar, listo para dar play, detenido en pausa —y se puede continuar— y corriendo.
    /// </summary>
    public enum PrimaryActionState
    {
        /// <summary>Falta la configuración mínima: verde opaco y deshabilitado (S49).</summary>
        NotConfigured,

        /// <summary>Se puede dar play: la configuración mínima está completa y no hay nada corriendo.</summary>
        Ready,

        /// <summary>
        /// El analista pidió detenerse y la corrida se detuvo en un punto de control: amarillo con el play. Es la
        /// única pausa que pinta el botón; un lote cargado de la base no lo es.
        /// </summary>
        Paused,

        /// <summary>El proceso corre sin pausa pedida: el ícono es la pausa.</summary>
        Running,
    }

    /// <summary>
    /// A95 y S84: el estado de la acción principal es la única fuente de sus cuatro caras —ícono, tooltip,
    /// habilitado y color—; con el lote esperando envío el play sigue verde vivo con el ícono de play.
    /// </summary>
    public PrimaryActionState ActionState => IsRunning
        ? PrimaryActionState.Running
        : IsAwaitingSend
            ? PrimaryActionState.Ready
            : !_gate.IsConfigurationComplete
                ? PrimaryActionState.NotConfigured
                : IsPausedByAnalyst
                    ? PrimaryActionState.Paused
                    : PrimaryActionState.Ready;

    /// <summary>Play para iniciar; pausa mientras el proceso corre.</summary>
    public SymbolRegular PrimaryActionSymbol => ActionState == PrimaryActionState.Running
        ? SymbolRegular.Pause24
        : SymbolRegular.Play24;

    /// <summary>Detenido, el tooltip dice qué autoriza el play: iniciar, continuar o enviar los correos.</summary>
    public string PrimaryIdleToolTip => ActionState == PrimaryActionState.Paused
        ? ExecutionNotices.PausedExplanation
        : IsAwaitingSend
            ? PrimaryActionLegend
            : StartToolTip;

    /// <summary>A95: el tooltip del único botón: pausa si corre; detenido, qué hace el play.</summary>
    public string PrimaryActionToolTip => ActionState == PrimaryActionState.Running
        ? PauseToolTip
        : PrimaryIdleToolTip;

    /// <summary>
    /// A95 y S84: el botón actúa si tiene algo que hacer —pausar, enviar los correos o iniciar—; con el lote
    /// esperando envío, sin correo activo o sin destinatarios enviables queda deshabilitado (§2.28 r4).
    /// </summary>
    public bool PrimaryActionIsEnabled => ActionState == PrimaryActionState.Running
        ? CanRequestStop
        : IsAwaitingSend
            ? CanSendEmails
            : CanStart;

    /// <summary>
    /// A95 y S84: la única acción de la pantalla. Con el lote esperando envío ejecuta la fase 4; con un lote
    /// nuevo inicia la corrida; mientras corre sólo pide la pausa.
    /// </summary>
    [RelayCommand(CanExecute = nameof(PrimaryActionIsEnabled))]
    private async Task PrimaryActionAsync()
    {
        if (!PrimaryActionIsEnabled)
        {
            return;
        }

        if (ActionState == PrimaryActionState.Running)
        {
            RequestStop();

            return;
        }

        if (IsAwaitingSend)
        {
            await SendEmailsAsync(OffersRetryFailed).ConfigureAwait(true);
            return;
        }

        await PrimaryIdleAsync().ConfigureAwait(true);
    }

    /// <summary>Avisa a la vista que la acción principal cambió, con todo lo que sale de su estado.</summary>
    private void NotifyPrimaryActionChanged()
    {
        OnPropertyChanged(nameof(ActionState));
        OnPropertyChanged(nameof(PrimaryActionSymbol));
        OnPropertyChanged(nameof(PrimaryActionToolTip));
        OnPropertyChanged(nameof(PrimaryActionIsEnabled));
        OnPropertyChanged(nameof(IsAwaitingSend));
        OnPropertyChanged(nameof(OffersRetryFailed));
        OnPropertyChanged(nameof(PrimaryActionLegend));
        OnPropertyChanged(nameof(PrimaryActionAutomationName));
        PrimaryActionCommand.NotifyCanExecuteChanged();
    }

    /// <summary>La pausa se puede pedir mientras corre y todavía no se pidió.</summary>
    public bool CanRequestStop => IsRunning && !IsStopRequested;

    /// <summary>Qué hace la pausa en el punto en que está la corrida.</summary>
    public string PauseToolTip => IsStopRequested ? PauseRequestedToolTip : PauseReadyToolTip;

    /// <summary>
    /// A98: con el proceso detenido la acción principal arranca una corrida nueva. La continuación de un lote a
    /// medias todavía no está implementada (bloque B), así que el botón no la promete: un lote cargado no lo
    /// vuelve amarillo ni lo deja pulsando un reanudar que no hace nada.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task PrimaryIdleAsync() => await StartAsync().ConfigureAwait(true);

    /// <summary>
    /// A95: pedir la pausa sólo deja la marca para el próximo punto de control. No cancela la lectura ni
    /// interrumpe la escritura; no hay cuadrado de detener porque cancelar el lote es la tarea B7.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRequestStop))]
    private void RequestStop()
    {
        if (!CanRequestStop)
        {
            return;
        }

        IsStopRequested = true;
        ShowNotice((PauseRequestedNotice, InfoBarSeverity.Informational));
    }

    /// <summary>
    /// Consume la marca en un punto de control autorizado: devuelve verdadero una sola vez por pedido y la
    /// deja limpia para la corrida siguiente. El escritor del libro nunca la consulta. A98: la pausa aceptada es
    /// la que el analista pidió en esta sesión, y es lo único que deja el botón en amarillo.
    /// </summary>
    private bool ConsumeStopRequest()
    {
        if (!IsStopRequested)
        {
            return false;
        }

        IsStopRequested = false;
        IsPausedByAnalyst = true;

        return true;
    }

    /// <summary>Punto de control anterior al respaldo: si se pidió la pausa, la corrida no escribe nada.</summary>
    private bool StopRequestedBeforeWrite()
    {
        if (!ConsumeStopRequest())
        {
            return false;
        }

        ShowRunResult(StoppedBeforeWriteOutcome);
        Log.Information("Proceso desde Ejecución: pausa pedida antes de escribir — no se escribió nada");

        return true;
    }

    /// <summary>
    /// A95: el resultado de la escritura y su alerta. Cuando la pausa se pidió en medio del reemplazo, la nota
    /// se agrega después de la frase que afirma que la PLANILLA quedó completa, para no contradecirla.
    /// </summary>
    private void ShowWriteOutcome(PlanillaFillPlan plan, bool stoppedAfterWrite)
    {
        if (stoppedAfterWrite)
        {
            ShowNotice((StoppedAfterWriteNote, InfoBarSeverity.Informational));
            Log.Information("Proceso desde Ejecución: pausa pedida durante la escritura — se atendió después del reemplazo");
        }

        string outcome = plan.UntouchedGroups.Count > 0
            ? ExecutionNotices.PartiallyCompletedOutcome(plan)
            : ExecutionNotices.RunCompletedOutcome;

        ShowRunResult(stoppedAfterWrite ? $"{outcome} {StoppedAfterWriteNote}" : outcome);
        ShowIncompleteCellsAlert(plan);
    }

    /// <summary>Deja la pantalla como al abrir la sección: dos fases pendientes, sin resultado ni avisos.</summary>
    private void ResetRun()
    {
        ReadPhase.Reset();
        CompletePhase.Reset();
        PdfPhase.Reset();
        EmailPhase.Reset();
        RunProgress = new RunProgress();
        PdfProgressText = string.Empty;
        HasPdfProgress = false;
        PdfOutcomeText = string.Empty;
        HasPdfOutcome = false;
        EmailProgressText = string.Empty;
        HasEmailProgress = false;
        EmailOutcomeText = string.Empty;
        HasEmailOutcome = false;
        RunResultText = string.Empty;
        HasRunResult = false;
        ReadErrorText = string.Empty;
        HasReadError = false;
        HasNotice = false;
        HasIncompleteCellsAlert = false;
        IncompleteCellsCountText = string.Empty;
        IsStopRequested = false;
        IsPausedByAnalyst = false;
        IsCancelRequested = false;
        _stopDiscardsChanges = true;
        _cancelHonoured = false;
        _runningPhase = 0;
        ResetEmailSendScreen();
        ClearRunBatch();
    }

    /// <summary>Tooltip de la pausa mientras el proceso corre: qué hace y qué no interrumpe.</summary>
    private const string PauseReadyToolTip =
        "Puedes pedir que el proceso se detenga al terminar el paso actual. La escritura del archivo no se interrumpe.";

    /// <summary>Tooltip de la pausa después de pedirla: el botón espera al próximo punto de control.</summary>
    private const string PauseRequestedToolTip =
        "Ya pediste detenerte: el proceso se detendrá al terminar el paso actual, sin interrumpir la escritura.";

    /// <summary>Aviso al pedir la pausa, con el mismo contenido que el tooltip.</summary>
    private const string PauseRequestedNotice =
        "Pediste detenerte: el proceso se detendrá al terminar el paso actual, sin interrumpir la escritura.";

    /// <summary>Resultado de la corrida detenida en el punto de control anterior al respaldo.</summary>
    private const string StoppedBeforeWriteOutcome =
        "Te detuviste antes de escribir: no se escribió nada y la PLANILLA quedó como estaba.";

    /// <summary>Nota cuando la pausa se pidió en medio de la escritura: el reemplazo ya estaba hecho.</summary>
    private const string StoppedAfterWriteNote =
        "Te detuviste después de reemplazar el archivo: la escritura ya estaba hecha y verificada.";

    /// <summary>Rutas, hojas y período de la pestaña de la PLANILLA tal como quedaron al pulsar INICIAR.</summary>
    private sealed record RunSettings(string BasePath, string BaseSheet, string PlanillaPath, string PlanillaSheet, EmailSendPeriod Period);

    /// <summary>Lo que la pantalla necesita para leer, calcular y escribir la PLANILLA.</summary>
    private sealed record RunTools(
        IAppConfigurationStore Configuration,
        IWorkbookReader Workbooks,
        IPlanillaFillCalculator Calculator,
        IWorkbookWriter Writer,
        IConfirmationDialog ConfirmationDialog);
}
