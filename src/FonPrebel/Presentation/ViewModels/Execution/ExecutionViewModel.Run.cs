using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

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
/// Nada de esto se guarda en SQLite: no se crea un lote ni se escriben filas de fase. La persistencia de la
/// ejecución por lote es otra unidad de trabajo, así que el estado de las dos fases vive en memoria y se
/// pierde al cerrar la aplicación.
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
    /// abrir detiene el proceso con el motivo y sin escribir nada.
    /// </summary>
    private async Task<bool> ReadInputsAsync(RunTools tools, RunSettings settings)
    {
        ReadPhase.Begin();

        WorkbookSheet source;
        WorkbookSheet target;

        try
        {
            (source, target) = await Task.Run(() => (
                tools.Workbooks.ReadSheet(settings.BasePath, settings.BaseSheet),
                tools.Workbooks.ReadSheet(settings.PlanillaPath, settings.PlanillaSheet))).ConfigureAwait(true);
        }
        catch (WorkbookReadException error)
        {
            ReadPhase.Fail(ExecutionNotices.ReadFailed(error.Message));
            ShowRunResult(ExecutionNotices.ReadFailedOutcome(error.Message));
            Log.Warning("Proceso desde Ejecución: no se pudo leer un libro — {Motivo}", error.Message);

            return false;
        }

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

        PlanillaFillPlan plan = tools.Calculator.Build(source, target);

        RunReportText = RunReport.Build(source, target, plan);
        HasRunReport = true;

        // S57: las incongruencias de datos van a su propia bitácora y quedan como avisos en execution.log.
        LogInconsistencies(target, plan);

        if (plan.BlockingIssues.Count > 0)
        {
            CompletePhase.Fail(ExecutionNotices.MissingColumnsDetail);
            ShowRunResult(ExecutionNotices.MissingColumnsOutcome);
            Log.Warning("Proceso desde Ejecución: faltan columnas — {Motivos}", string.Join(" | ", plan.BlockingIssues));

            return false;
        }

        if (!plan.HasWork)
        {
            if (plan.UntouchedGroups.Count > 0)
            {
                CompletePhase.Fail(ExecutionNotices.NothingCompletedDetail(plan.UntouchedGroups.Count));
                ShowRunResult(ExecutionNotices.NothingCompletedOutcome(plan.UntouchedGroups.Count));
                Log.Warning(
                    "Proceso desde Ejecución: ningún grupo se pudo completar — {Grupos} grupo(s) sin tocar",
                    plan.UntouchedGroups.Count);

                return false;
            }

            CompletePhase.Complete(ExecutionNotices.NothingToCompleteDetail);
            ShowRunResult(ExecutionNotices.NothingToCompleteOutcome);
            Log.Information("Proceso desde Ejecución: no hay nada que completar");

            return false;
        }

        if (!ConfirmWrite(tools.ConfirmationDialog, settings.PlanillaPath, plan))
        {
            CompletePhase.Complete(ExecutionNotices.WriteDeclinedDetail);
            ShowRunResult(ExecutionNotices.WriteDeclinedOutcome);
            Log.Information("Proceso desde Ejecución: la escritura no se confirmó");

            return false;
        }

        WorkbookWriteResult result;

        try
        {
            result = await Task.Run(() => tools.Writer.Apply(settings.PlanillaPath, target, plan)).ConfigureAwait(true);
        }
        catch (WorkbookWriteException error)
        {
            CompletePhase.Fail(ExecutionNotices.WriteFailedOutcome(error.Message));
            ShowRunResult(ExecutionNotices.WriteFailedOutcome(error.Message));
            Log.Warning("Proceso desde Ejecución: no se pudo escribir la PLANILLA — {Motivo}", error.Message);

            return false;
        }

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

    /// <summary>La escritura nunca arranca sola: el analista ve la ruta y los conteos antes de confirmar.</summary>
    private static bool ConfirmWrite(IConfirmationDialog dialog, string planillaPath, PlanillaFillPlan plan)
    {
        string message =
            $"Se va a escribir en este archivo:\n\n{planillaPath}\n\n" +
            ExecutionNotices.ConfirmationGroups(plan) +
            $"Cuotas a completar: {plan.Values.Count}.\n" +
            $"Totales por grupo: {plan.Totals.Count}.\n" +
            $"Celdas a combinar: {RunReport.Combinations(plan)}.\n\n" +
            "Antes de escribir se guarda una copia de respaldo del archivo, junto a él, en la carpeta Respaldo. " +
            "Si algo falla, el archivo original no se toca.\n\n" +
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

        return new RunSettings(basePath, baseSheet, planillaPath, planillaSheet);
    }

    /// <summary>
    /// S57: cada grupo que quedó sin tocar se escribe como aviso —queda en <c>execution.log</c> en el orden de la
    /// corrida— y, por la marca del evento, también en <c>inconsistencias.log</c>, que es la que se revisa para
    /// decidir qué corregir. <c>errors.log</c> no recibe nada de esto.
    /// </summary>
    private static void LogInconsistencies(WorkbookSheet target, PlanillaFillPlan plan)
    {
        foreach (string line in InconsistencyLines.From(target.SheetName, plan))
        {
            InconsistencyLog.Write(Log.Logger, line);
        }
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

    private static async Task<string?> ReadTextAsync(RunTools tools, string key)
    {
        ConfigurationReadResult<string> read = await tools.Configuration.ReadTextAsync(key).ConfigureAwait(true);

        return read.Succeeded ? read.Value : null;
    }

    /// <summary>Deja la pantalla como al abrir la sección: dos fases pendientes, sin informe ni resultado.</summary>
    private void ResetRun()
    {
        ReadPhase.Reset();
        CompletePhase.Reset();
        RunReportText = string.Empty;
        HasRunReport = false;
        RunResultText = string.Empty;
        HasRunResult = false;
        ReadErrorText = string.Empty;
        HasReadError = false;
        HasNotice = false;
        HasIncompleteCellsAlert = false;
        IncompleteCellsCountText = string.Empty;
    }

    /// <summary>Publica el resultado general de la corrida; nunca afirma que se escribió si no se escribió.</summary>
    private void ShowRunResult(string text)
    {
        RunResultText = text;
        HasRunResult = text.Length > 0;
    }

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        StartCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Rutas y hojas tal como quedaron guardadas en Configuración al pulsar INICIAR.</summary>
    private sealed record RunSettings(string BasePath, string BaseSheet, string PlanillaPath, string PlanillaSheet);

    /// <summary>Lo que la pantalla necesita para leer, calcular y escribir la PLANILLA.</summary>
    private sealed record RunTools(
        IAppConfigurationStore Configuration,
        IWorkbookReader Workbooks,
        IPlanillaFillCalculator Calculator,
        IWorkbookWriter Writer,
        IConfirmationDialog ConfirmationDialog);
}
