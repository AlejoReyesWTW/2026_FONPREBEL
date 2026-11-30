using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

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

    /// <summary>Mientras el proceso corre, INICIAR se apaga y su tooltip lo dice.</summary>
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
