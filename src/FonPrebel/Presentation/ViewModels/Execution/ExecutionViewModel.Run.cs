using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Fases 1 y 2 desde la pantalla Ejecución (S51): el botón INICIAR lee la hoja configurada de la BASE y la de
/// la PLANILLA, cuenta las filas, arma el llenado y —con la confirmación del analista— escribe la PLANILLA en
/// su lugar. Faltando una columna obligatoria muestra el informe y el motivo, y no escribe; un grupo con
/// incongruencia se deja intacto y el resto se escribe (S55).
/// </summary>
/// <remarks>
/// <para>
/// El avance es de pantalla: dos filas visibles, Fase 1 — Lectura y Fase 2 — Completado, con su estado
/// (pendiente, en curso, listo o con error) y la línea de lo que pasó en cada una. Reusa el anillo de
/// actividad de la pantalla.
/// </para>
/// <para>
/// A77: la corrida abre su propio lote después de leer y contar los dos insumos, con las huellas de los dos
/// archivos, y cierra cada fase con su estado y sus horas. Sin los servicios de registro la pantalla no guarda
/// nada y el avance vive en memoria; con ellos, el lote y las horas sobreviven al cierre de la ventana.
/// </para>
/// <para>
/// S64: además de esas dos filas, la corrida marca en <see cref="RunProgress"/> cada subproceso que de verdad
/// hace, y sólo los que hace: los de las fases 3, 4 y 5 quedan pendientes a propósito.
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    private readonly IAppConfigurationStore? _configuration;
    private readonly IWorkbookReader? _workbooks;
    private readonly IPlanillaFillCalculator? _calculator;
    private readonly IWorkbookWriter? _writer;
    private readonly IConfirmationDialog? _confirmationDialog;

    [ObservableProperty]
    private bool _isRunning;

    /// <summary>
    /// S64: el avance de los 25 subprocesos de la corrida. El anillo de cada fase y la barra general se
    /// alimentan de acá, y se reemplaza al iniciar otra corrida para que vuelvan a cero.
    /// </summary>
    [ObservableProperty]
    private RunProgress _runProgress = new();

    /// <summary>
    /// Una corrida nueva reemplaza el avance, y es el único momento en que los ítems de las fases se vuelven a
    /// crear: el anillo de cada fase puede arrancar de cero, pero un paso dentro de la misma corrida no.
    /// </summary>
    partial void OnRunProgressChanged(RunProgress value) => BuildPhases(_lastExecution);

    [ObservableProperty]
    private string _runReportText = string.Empty;

    [ObservableProperty]
    private bool _hasRunReport;

    [ObservableProperty]
    private string _runResultText = string.Empty;

    [ObservableProperty]
    private bool _hasRunResult;

    /// <summary>
    /// S59: aviso amarillo de la pantalla cuando la última corrida dejó grupos sin completar. Nunca aparece
    /// antes de una corrida, se apaga al iniciar otra y no se muestra si la corrida dejó todo completo.
    /// </summary>
    [ObservableProperty]
    private bool _hasIncompleteCellsAlert;

    /// <summary>Conteo que va debajo del texto de la alerta: «3 grupos sin completar de 117.».</summary>
    [ObservableProperty]
    private string _incompleteCellsCountText = string.Empty;

    /// <summary>Fase 1 — Lectura: lee la hoja configurada de la BASE y la de la PLANILLA y cuenta sus filas.</summary>
    public RunPhaseItem ReadPhase { get; } = new(1, "Lectura");

    /// <summary>Fase 2 — Completado: arma el llenado, pide confirmación y escribe la PLANILLA.</summary>
    public RunPhaseItem CompletePhase { get; } = new(2, "Completado");

    /// <summary>Las dos filas de avance que muestra la pantalla, en el orden del §3 del spec.</summary>
    public IReadOnlyList<RunPhaseItem> RunPhases => [ReadPhase, CompletePhase];

    /// <summary>
    /// INICIAR: corre las fases 1 y 2 sobre lo configurado. No arranca con el gate cerrado ni con el proceso
    /// ya en curso, así que pulsarlo dos veces no lee ni escribe dos veces.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (!CanStart || _disposed)
        {
            return;
        }

        ResetRun();

        RunTools? tools = ResolveTools();
        if (tools is null)
        {
            ShowRunResult(ExecutionNotices.RunUnavailable);

            return;
        }

        IsRunning = true;

        try
        {
            RunSettings? settings = await ReadRunSettingsAsync(tools).ConfigureAwait(true);
            if (settings is null)
            {
                ShowRunResult(ExecutionNotices.RunSettingsMissing);

                return;
            }

            if (!await ReadInputsAsync(tools, settings).ConfigureAwait(true))
            {
                return;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Nada de excepciones sin manejar en la pantalla: la fase que estaba trabajando queda con error y
            // el motivo a la vista, sin afirmar que el archivo quedó intacto.
            RunPhaseItem running = ReadPhase.StateLabel == RunPhaseItem.RunningState ? ReadPhase : CompletePhase;
            string detail = ExecutionNotices.RunUnexpected(exception.Message);

            running.Fail(detail);
            await RecordPhaseFailedAsync(running.Number, "INESPERADO", exception.Message).ConfigureAwait(true);
            ShowRunResult(detail);
            Log.Error(exception, "Proceso desde Ejecución: se detuvo con un error no esperado");
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>
    /// Fase 1: abre la hoja configurada de cada libro y deja a la vista qué se leyó. Un libro que no se puede
    /// abrir detiene el proceso con el motivo y sin escribir nada. Cada hoja revisada cierra su subproceso
    /// (S64), y con las dos leídas queda hecho el conteo de filas.
    /// </summary>
    private async Task<bool> ReadInputsAsync(RunTools tools, RunSettings settings)
    {
        ReadPhase.Begin();

        WorkbookSheet? source = await ReadInputSheetAsync(
            tools,
            settings.BasePath,
            settings.BaseSheet,
            PhaseSubprocess.Phase1ReadsBase).ConfigureAwait(true);

        if (source is null)
        {
            return false;
        }

        WorkbookSheet? target = await ReadInputSheetAsync(
            tools,
            settings.PlanillaPath,
            settings.PlanillaSheet,
            PhaseSubprocess.Phase1ReadsPlanilla).ConfigureAwait(true);

        if (target is null)
        {
            return false;
        }

        // El conteo de filas lo hace el lector al abrir la hoja: con las dos hojas leídas, ya está hecho.
        PhaseProgress reading = RunProgress.For(1);
        reading.MarkClosed(PhaseSubprocess.Phase1CountsRows);

        int rows = source.Count + target.Count;

        // A77 (F1-5): con las filas contadas y antes de la confirmación de la escritura, la corrida abre su lote
        // con las huellas de los dos archivos. Sin lote no hay dónde dejar el avance, así que la corrida se
        // detiene antes de escribir.
        if (!await OpenBatchAsync(settings, rows).ConfigureAwait(true))
        {
            return false;
        }

        // Fase 1, paso 4 (§3): antes de respaldar y de escribir se comprueba que la PLANILLA no esté abierta en
        // otro programa. Si lo está, la fase se detiene con el nombre del archivo y el original queda intacto.
        if (!WorkbookWriteAvailability.CanOpenForWriting(settings.PlanillaPath))
        {
            string fileName = Path.GetFileName(settings.PlanillaPath);
            string locked = ExecutionNotices.DestinationLockedDetail(fileName);

            await RecordPhaseFailedAsync(1, "ARCHIVO_ABIERTO", locked, rows).ConfigureAwait(true);

            ReadPhase.Fail(locked);
            ShowRunResult(ExecutionNotices.DestinationLockedOutcome(fileName));
            Log.Warning(
                "Proceso desde Ejecución: la PLANILLA está abierta en otro programa — {Archivo}; no se escribió nada",
                fileName);

            return false;
        }

        reading.MarkClosed(PhaseSubprocess.Phase1ChecksDestinationNotLocked);

        // A77 (F1-5, §3 fase 1 paso 6): la fase 1 cierra con sus horas y sus filas contadas; con la fila
        // guardada, el subproceso que deja registrado el lote se cierra y la fase llega a sus cinco partes.
        if (await RecordPhaseCompletedAsync(1, rows, rows).ConfigureAwait(true))
        {
            reading.MarkClosed(PhaseSubprocess.Phase1RecordsBatch);
        }

        // A81: con las dos hojas leídas y contadas, la fase 1 terminó: la ruleta deja en el centro el último
        // paso cerrado en vez de quedarse esperando el que la aplicación no hace.
        reading.MarkFinished();

        ReadPhase.Complete(ExecutionNotices.ReadDone(source, target));
        Log.Information(
            "Proceso desde Ejecución: fase 1 leída — BASE {Base} fila(s), PLANILLA {Planilla} fila(s)",
            source.Count,
            target.Count);

        return await CompleteSheetAsync(tools, settings, source, target).ConfigureAwait(true);
    }

    /// <summary>
    /// Fase 2: arma el plan con la BASE y la PLANILLA leídas, muestra el informe y decide. Con columnas
    /// faltantes informa y no escribe; sin trabajo tampoco —y si eso pasa porque ningún grupo se pudo completar,
    /// lo dice—; con trabajo, la escritura no arranca sin la confirmación del analista. Un grupo con
    /// incongruencia se quedó fuera del plan y no se toca (S55).
    /// </summary>
    private async Task<bool> CompleteSheetAsync(
        RunTools tools,
        RunSettings settings,
        WorkbookSheet source,
        WorkbookSheet target)
    {
        CompletePhase.Begin();

        PhaseProgress completing = RunProgress.For(2);
        PlanillaFillPlan plan = tools.Calculator.Build(source, target);

        // El cálculo cruza los dos archivos y aparta los grupos incongruentes en la misma pasada (S55): las
        // dos partes del anillo quedan cerradas juntas, en el orden en que el cálculo las hizo.
        completing.MarkClosed(PhaseSubprocess.Phase2BuildsIndex);
        completing.MarkClosed(PhaseSubprocess.Phase2SetsAsideInconsistencies);

        // A77 (F2-9): la fase 2 arranca su fila con los grupos que va a recorrer y la cierra con lo que hizo.
        await RecordPhaseStartedAsync(2, plan.Groups).ConfigureAwait(true);

        RunReportText = RunReport.Build(source, target, plan);
        HasRunReport = true;

        // S57: las incongruencias de datos van a su propia bitácora y quedan como avisos en execution.log.
        LogInconsistencies(target, plan);

        if (plan.BlockingIssues.Count > 0)
        {
            CompletePhase.Fail(ExecutionNotices.MissingColumnsDetail);
            ShowRunResult(ExecutionNotices.MissingColumnsOutcome);
            await RecordPhaseFailedAsync(2, "COLUMNAS", ExecutionNotices.MissingColumnsDetail, plan.Groups)
                .ConfigureAwait(true);
            Log.Warning("Proceso desde Ejecución: faltan columnas — {Motivos}", string.Join(" | ", plan.BlockingIssues));

            return false;
        }

        if (!plan.HasWork)
        {
            if (plan.UntouchedGroups.Count > 0)
            {
                int untouched = plan.UntouchedGroups.Count;
                string detail = ExecutionNotices.NothingCompletedDetail(untouched);

                CompletePhase.Fail(detail);
                ShowRunResult(ExecutionNotices.NothingCompletedOutcome(untouched));
                await RecordPhaseFailedAsync(2, "SIN_COMPLETAR", detail, plan.Groups).ConfigureAwait(true);
                Log.Warning(
                    "Proceso desde Ejecución: ningún grupo se pudo completar — {Grupos} grupo(s) sin tocar",
                    untouched);

                return false;
            }

            CompletePhase.Complete(ExecutionNotices.NothingToCompleteDetail);
            ShowRunResult(ExecutionNotices.NothingToCompleteOutcome);
            if (await RecordPhaseCompletedAsync(2, 0, plan.Groups).ConfigureAwait(true))
            {
                completing.MarkClosed(PhaseSubprocess.Phase2RecordsBatch);
            }
            Log.Information("Proceso desde Ejecución: no hay nada que completar");

            return false;
        }

        if (!ConfirmWrite(tools.ConfirmationDialog, settings.PlanillaPath, plan))
        {
            CompletePhase.Complete(ExecutionNotices.WriteDeclinedDetail);
            ShowRunResult(ExecutionNotices.WriteDeclinedOutcome);
            await RecordPhaseCancelledAsync(
                2,
                "ESCRITURA_NO_CONFIRMADA",
                ExecutionNotices.WriteDeclinedDetail,
                0,
                plan.Groups).ConfigureAwait(true);
            Log.Information("Proceso desde Ejecución: la escritura no se confirmó");

            return false;
        }

        completing.MarkClosed(PhaseSubprocess.Phase2ConfirmsWrite);

        WorkbookWriteResult result;

        try
        {
            result = await Task.Run(() => tools.Writer.Apply(settings.PlanillaPath, target, plan)).ConfigureAwait(true);
        }
        catch (WorkbookWriteException error)
        {
            // A79 y §2.17: el rechazo del escritor —la verificación posterior no coincidió o el respaldo no se
            // pudo crear— llega como alerta con el archivo y el motivo, y queda en errors.log. Nada de
            // excepciones sin controlar y nada de afirmar que se escribió.
            string fileName = Path.GetFileName(settings.PlanillaPath);
            string notice = ExecutionNotices.WriteRefusedNotice(fileName, error.Message);

            CompletePhase.Fail(ExecutionNotices.WriteRefusedDetail(fileName));
            ShowRunResult(notice);
            ShowNotice((notice, InfoBarSeverity.Error));
            await RecordPhaseFailedAsync(2, "ESCRITURA_RECHAZADA", error.Message, plan.Groups).ConfigureAwait(true);
            Log.Error(
                "Proceso desde Ejecución: la escritura de la PLANILLA se rechazó — {Motivo}",
                error.Message);

            return false;
        }

        // El respaldo verificado, la escritura, la verificación posterior y el reemplazo en un solo paso
        // ocurren dentro de Apply y en ese orden: el escritor lanza si alguno falla, así que llegar hasta acá
        // es la prueba de que las cuatro partes se cerraron (S62, A31, A32).
        completing.MarkClosed(PhaseSubprocess.Phase2BacksUpWorkbook);
        completing.MarkClosed(PhaseSubprocess.Phase2WritesValues);
        completing.MarkClosed(PhaseSubprocess.Phase2VerifiesWrite);
        completing.MarkClosed(PhaseSubprocess.Phase2ReplacesWorkbook);

        // A77 (F2-9, §3 fase 2 paso 9): la fase 2 cierra con sus horas, sus grupos y su resultado; con la fila
        // guardada, el subproceso que deja registrado el lote se cierra y la fase llega a sus ocho partes.
        if (await RecordPhaseCompletedAsync(2, plan.CompletedGroups, plan.Groups).ConfigureAwait(true))
        {
            completing.MarkClosed(PhaseSubprocess.Phase2RecordsBatch);
        }

        // A81: la escritura quedó hecha y verificada, así que la fase 2 terminó: la ruleta deja en el centro el
        // último paso cerrado y no muestra debajo un paso que nadie está haciendo.
        completing.MarkFinished();

        CompletePhase.Complete(ExecutionNotices.Written(result));
        ShowRunResult(plan.UntouchedGroups.Count > 0
            ? ExecutionNotices.PartiallyCompletedOutcome(plan)
            : ExecutionNotices.RunCompletedOutcome);
        ShowIncompleteCellsAlert(plan);
        Log.Information(
            "Proceso desde Ejecución: PLANILLA completada — {Resumen}; grupos completos: {Completos} de {Grupos}, sin tocar: {SinTocar}",
            result.Summary,
            plan.CompletedGroups,
            plan.Groups,
            plan.UntouchedGroups.Count);

        return true;
    }

    /// <summary>Deja la pantalla como al abrir la sección: dos fases pendientes, sin informe ni resultado.</summary>
    private void ResetRun()
    {
        ReadPhase.Reset();
        CompletePhase.Reset();
        RunProgress = new RunProgress();
        RunReportText = string.Empty;
        HasRunReport = false;
        RunResultText = string.Empty;
        HasRunResult = false;
        ReadErrorText = string.Empty;
        HasReadError = false;
        HasNotice = false;
        HasIncompleteCellsAlert = false;
        IncompleteCellsCountText = string.Empty;
        ClearRunBatch();
    }
}
