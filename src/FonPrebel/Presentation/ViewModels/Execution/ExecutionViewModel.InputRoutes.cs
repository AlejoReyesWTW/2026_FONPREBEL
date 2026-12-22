using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S152, S154 y S155 (spec 0.55): el chequeo de rutas de los insumos, separado en dos partes. El cruce —mismo
/// archivo y misma hoja— se avisa siempre, porque comparar archivo y hoja no necesita leer el libro. La
/// comprobación de contenido —si la hoja de la BASE trae importes en <c>CUOTA MENSUAL</c>— sí necesita leer, y
/// cuando el archivo está abierto queda en «no se pudo comprobar» sin bloquear por eso. La conclusión del chequeo
/// queda en <c>ejecucion.log</c> sin datos del negocio.
/// </summary>
/// <remarks>
/// Vive aparte de <c>ExecutionViewModel.StartChecks.cs</c> para que ese archivo siga por debajo del tope de 400
/// líneas de S2, y para que la regla del cruce y la del contenido se lean en el orden en que corren.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>Última conclusión del chequeo de rutas que ya quedó en la bitácora; evita repetirla en cada refresco.</summary>
    private string _reportedInputRoutesLog = string.Empty;

    /// <summary>S152, S154 y S155: el chequeo de rutas, que corre después de la sonda de escritura.</summary>
    private async Task ApplyInputRoutesAsync(StartReadiness readiness, CancellationToken token)
    {
        string? basePath = await ReadSettingAsync(AppConfigurationKeys.ConsolidadoPath).ConfigureAwait(true);
        string? baseSheet = await ReadSettingAsync(AppConfigurationKeys.ConsolidatedSheet).ConfigureAwait(true);
        string? planillaPath = await ReadSettingAsync(AppConfigurationKeys.PlanillaPath).ConfigureAwait(true);
        string? planillaSheet = await ReadSettingAsync(AppConfigurationKeys.PlanillaSheet).ConfigureAwait(true);

        // Sin alguna de las cuatro claves no hay nada que comparar: el aviso del Anexo D ya dice que falta configurar.
        if (string.IsNullOrWhiteSpace(basePath) || string.IsNullOrWhiteSpace(baseSheet)
            || string.IsNullOrWhiteSpace(planillaPath) || string.IsNullOrWhiteSpace(planillaSheet))
        {
            _reportedInputRoutesLog = string.Empty;
            ShowInputRoutes(InputRoutesFinding.None);

            return;
        }

        string baseName = basePath.Trim();
        string sheetName = baseSheet.Trim();
        string planillaName = planillaPath.Trim();
        string planillaSheetName = planillaSheet.Trim();
        string baseFile = Path.GetFileName(baseName);
        string planillaFile = Path.GetFileName(planillaName);

        // S155: el cruce se comprueba SIEMPRE, también con el archivo abierto en Excel: no hay que leerlo.
        bool sameFile = string.Equals(NormalizePath(baseName), NormalizePath(planillaName), StringComparison.OrdinalIgnoreCase);

        if (sameFile && string.Equals(sheetName, planillaSheetName, StringComparison.OrdinalIgnoreCase))
        {
            if (!token.IsCancellationRequested)
            {
                PublishInputRoutes(
                    new InputRoutesFinding(true, ExecutionNotices.CrossedInputRoutes),
                    InputRoutesCheckLines.Crossed(baseFile, sheetName));
            }

            return;
        }

        // S155: la comprobación de importes necesita leer. Con la BASE abierta se avisa que no se pudo comprobar,
        // sin bloquear por eso. El aviso de la PLANILLA abierta ya tiene su propia alerta (T99).
        if (readiness.LockedInputs.Count > 0)
        {
            bool baseLocked = readiness.LockedInputs.Any(input => input.Kind == StartInputKind.Base);

            if (!token.IsCancellationRequested)
            {
                InputRoutesFinding finding = baseLocked
                    ? UnverifiedBaseQuota(baseFile, sheetName)
                    : InputRoutesFinding.None;
                string line = baseLocked
                    ? InputRoutesCheckLines.UnverifiedBaseLocked(baseFile, sheetName)
                    : string.Empty;

                PublishInputRoutes(finding, line);
            }

            return;
        }

        if (_workbooks is not { } workbooks)
        {
            if (!token.IsCancellationRequested)
            {
                PublishInputRoutes(
                    UnverifiedBaseQuota(baseFile, sheetName),
                    InputRoutesCheckLines.UnverifiedBase(baseFile, sheetName));
            }

            return;
        }

        InputRolesCheck check = await Task
            .Run(() => InputSheetRoles.Inspect(workbooks, baseName, sheetName, planillaName, planillaSheetName), token)
            .ConfigureAwait(true);

        if (!token.IsCancellationRequested)
        {
            PublishInputRoutes(
                FindingFor(check, baseFile, sheetName, planillaFile, planillaSheetName),
                InputRoutesCheckLines.For(check, baseFile, sheetName, planillaFile, planillaSheetName));
        }
    }

    /// <summary>S152 y S154: el veredicto del contenido en la leyenda de Ejecución; lo no comprobable no bloquea (T99).</summary>
    private static InputRoutesFinding FindingFor(
        InputRolesCheck check,
        string baseFile,
        string baseSheet,
        string planillaFile,
        string planillaSheet) =>
        check.Verdict switch
        {
            InputRolesVerdict.Swapped => new(true, InputRolesNotices.SwappedRoutesLegend(baseFile, baseSheet, planillaFile, planillaSheet)),
            InputRolesVerdict.PlanillaAsConsolidated1 => new(true, InputRolesNotices.PlanillaInBaseSlotLegend(baseFile, baseSheet)),
            InputRolesVerdict.BaseAsConsolidated2 => new(true, InputRolesNotices.BaseInPlanillaSlotLegend(planillaFile, planillaSheet)),
            InputRolesVerdict.BaseWithoutAmounts => new(true, ExecutionNotices.BaseWithoutAmounts(baseFile, baseSheet)),
            InputRolesVerdict.Unverified when check.Consolidated1 is null || !check.Consolidated1.HasBaseColumns
                => UnverifiedBaseQuota(baseFile, baseSheet),
            InputRolesVerdict.Unverified => new(false, InputRolesNotices.PlanillaUnverifiedLegend(planillaFile, planillaSheet)),
            _ => InputRoutesFinding.None,
        };

    /// <summary>La hoja de la BASE no se pudo leer: no se inventa un problema, pero la pantalla no calla (S152).</summary>
    private static InputRoutesFinding UnverifiedBaseQuota(string fileName, string sheetName) =>
        new(false, ExecutionNotices.BaseQuotaUnverified(fileName, sheetName));

    /// <summary>Publica el hallazgo en un solo paso y deja su conclusión en <c>ejecucion.log</c> (S155).</summary>
    private void PublishInputRoutes(InputRoutesFinding finding, string logLine)
    {
        ShowInputRoutes(finding);

        if (logLine.Length == 0 || string.Equals(logLine, _reportedInputRoutesLog, StringComparison.Ordinal))
        {
            return;
        }

        _reportedInputRoutesLog = logLine;
        Log.Information("{Chequeo:l}", logLine);
    }

    /// <summary>Publica el hallazgo en un solo paso: la leyenda y, si bloquea, el play inactivo (S152).</summary>
    private void ShowInputRoutes(InputRoutesFinding finding)
    {
        HasInputRoutesAlert = finding.Text.Length > 0;
        InputRoutesAlertText = finding.Text;
        HasBlockingInputRoutes = finding.BlocksStart;
    }

    /// <summary>S152: lo que encontró el chequeo de rutas —si bloquea el play— y la leyenda que lo explica.</summary>
    private sealed record InputRoutesFinding(bool BlocksStart, string Text)
    {
        internal static InputRoutesFinding None { get; } = new(false, string.Empty);
    }
}

/// <summary>
/// S155: las líneas de <c>ejecucion.log</c> con la conclusión del chequeo de rutas. Sólo nombran los archivos, las
/// hojas y la columna <c>CUOTA MENSUAL</c>: nunca cédulas, nombres, pólizas ni importes.
/// </summary>
internal static class InputRoutesCheckLines
{
    private const string Tag = "Chequeo de rutas de los insumos";

    internal static string Crossed(string baseFile, string sheet) =>
        $"{Tag}: cruzado — el Consolidado 1 (la BASE) y el Consolidado 2 (la PLANILLA) apuntan al mismo archivo " +
        $"«{baseFile}» y a la misma hoja «{sheet}».";

    internal static string UnverifiedBaseLocked(string baseFile, string sheet) =>
        $"{Tag}: no se pudo comprobar — la BASE (archivo «{baseFile}», hoja «{sheet}») está abierta en otro programa " +
        $"y no se pudo comprobar si trae importes en la columna {InputSheetRoles.QuotaHeader}.";

    internal static string UnverifiedBase(string baseFile, string sheet) =>
        $"{Tag}: no se pudo comprobar — no se pudo leer la BASE (archivo «{baseFile}», hoja «{sheet}») para " +
        $"comprobar la columna {InputSheetRoles.QuotaHeader}.";

    internal static string UnverifiedPlanilla(string planillaFile, string planillaSheet) =>
        $"{Tag}: no se pudo comprobar — no se pudo leer la PLANILLA (archivo «{planillaFile}», hoja " +
        $"«{planillaSheet}»).";

    internal static string WithoutAmounts(string baseFile, string sheet) =>
        $"{Tag}: sin importes — la BASE (archivo «{baseFile}», hoja «{sheet}») no trae importes en la columna " +
        $"{InputSheetRoles.QuotaHeader}.";

    internal static string Correct(string baseFile, string baseSheet, string planillaFile, string planillaSheet) =>
        $"{Tag}: correcto — la BASE (archivo «{baseFile}», hoja «{baseSheet}») trae importes en la columna " +
        $"{InputSheetRoles.QuotaHeader} y la PLANILLA (archivo «{planillaFile}», hoja «{planillaSheet}») es la " +
        "planilla que se rellena.";

    internal static string For(
        InputRolesCheck check,
        string baseFile,
        string baseSheet,
        string planillaFile,
        string planillaSheet) =>
        check.Verdict switch
        {
            InputRolesVerdict.Correct => Correct(baseFile, baseSheet, planillaFile, planillaSheet),
            InputRolesVerdict.BaseWithoutAmounts => WithoutAmounts(baseFile, baseSheet),
            InputRolesVerdict.Swapped => $"{Tag}: cruzado — los papeles están invertidos: el Consolidado 1 " +
                $"(archivo «{baseFile}», hoja «{baseSheet}») es la planilla que se rellena y el Consolidado 2 " +
                $"(archivo «{planillaFile}», hoja «{planillaSheet}») es el Excel anual con los importes.",
            InputRolesVerdict.PlanillaAsConsolidated1 => $"{Tag}: cruzado — el Consolidado 1 (archivo " +
                $"«{baseFile}», hoja «{baseSheet}») es la planilla que se rellena, no el Excel anual con los importes.",
            InputRolesVerdict.BaseAsConsolidated2 => $"{Tag}: cruzado — el Consolidado 2 (archivo " +
                $"«{planillaFile}», hoja «{planillaSheet}») es el Excel anual con los importes, no la planilla que se rellena.",
            InputRolesVerdict.Unverified when check.Consolidated1 is null || !check.Consolidated1.HasBaseColumns
                => UnverifiedBase(baseFile, baseSheet),
            InputRolesVerdict.Unverified => UnverifiedPlanilla(planillaFile, planillaSheet),
            _ => string.Empty,
        };
}
