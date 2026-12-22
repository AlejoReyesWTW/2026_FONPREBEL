using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// §2.24 (spec 0.25) y S152: los avisos que la pantalla Ejecución da **antes de habilitar el play**. Primero, que la
/// BASE y la PLANILLA se puedan escribir: si alguna está abierta en otro programa, el play queda inactivo y la
/// alerta nombra cuál cerrar. Después, que la PLANILLA llegue vacía en las dos columnas que el proceso llena. Y
/// encima, el chequeo de rutas: cruzadas o con una BASE sin importes, el play queda inactivo con su leyenda.
/// </summary>
/// <remarks>
/// <para>
/// La comprobación corre fuera del hilo de la interfaz, así que la pantalla nunca se congela esperando al disco. Sin
/// sonda registrada no se revisa nada: la pantalla del producto siempre la tiene, y las verificaciones de la
/// interfaz que construyen este ViewModel sin archivos siguen funcionando como antes.
/// </para>
/// <para>
/// La única fuente de estos avisos es una: <see cref="BeginStartChecksAsync"/>. Ni la vista ni el play
/// vuelven a preguntar por su cuenta si un archivo está tomado.
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>La comprobación previa al arranque; sin ella la pantalla no revisa archivos.</summary>
    private readonly IStartReadinessProbe? _startProbe;

    /// <summary>Hay un insumo tomado por otro programa: el play queda inactivo mientras siga así.</summary>
    [ObservableProperty]
    private bool _hasLockedInput;

    /// <summary>El aviso del insumo tomado: nombra cuál de los dos es, el archivo y qué hacer.</summary>
    [ObservableProperty]
    private string _lockedInputText = string.Empty;

    /// <summary>La PLANILLA trae importes en las celdas de las pólizas: se avisa antes de empezar.</summary>
    [ObservableProperty]
    private bool _hasFilledPolicyCells;

    /// <summary>Última lectura de la sonda, para reaplicar el aviso cuando cambia el estado del lote.</summary>
    private StartReadiness? _lastReadiness;

    /// <summary>
    /// Filas de póliza con importes que la comprobación previa ya informó en la bitácora. La pantalla relee su
    /// estado muchas veces, así que la línea se escribe cuando el hallazgo cambia y no en cada refresco.
    /// </summary>
    private int _reportedFilledPolicyRows;

    /// <summary>El aviso de la PLANILLA llena: qué columnas vaciar y por qué.</summary>
    [ObservableProperty]
    private string _filledPolicyCellsText = string.Empty;

    /// <summary>S152: hay algo que decir de las rutas de los insumos: enciende la leyenda amarilla.</summary>
    [ObservableProperty]
    private bool _hasInputRoutesAlert;

    /// <summary>S152: la leyenda amarilla del chequeo de rutas: qué está mal y dónde se corrige.</summary>
    [ObservableProperty]
    private string _inputRoutesAlertText = string.Empty;

    /// <summary>S152: el hallazgo de rutas deja el play inactivo con esta leyenda como explicación.</summary>
    [ObservableProperty]
    private bool _hasBlockingInputRoutes;

    /// <summary>Título de la alerta del insumo tomado.</summary>
    public string LockedInputTitle => StartNotices.LockedTitle;

    /// <summary>Título de la alerta de la PLANILLA con valores ya escritos.</summary>
    public string FilledPolicyCellsTitle => StartNotices.FilledPolicyCellsTitle;

    /// <summary>S88: serializa las comprobaciones previas; nunca corren dos a la vez.</summary>
    private readonly SemaphoreSlim _startChecksLock = new(1, 1);

    /// <summary>
    /// S88: vuelve a evaluar los chequeos previos y publica el resultado en pantalla. Es el camino del aviso de la
    /// ventana, del vigilante de archivos y de las pruebas. Con una corrida en curso no hace nada: el estado que
    /// manda es el de la corrida. Nunca lanza hacia la interfaz.
    /// </summary>
    public async Task RefreshStartChecksAsync(CancellationToken token = default)
    {
        if (_disposed || _startProbe is null || IsRunning)
        {
            return;
        }

        try
        {
            await BeginStartChecksAsync(token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Otro refresco o el cierre de la vista canceló la comprobación: no se pisa lo que ya se mostró.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warning(
                "Ejecución: no se pudieron volver a comprobar los insumos — {Motivo}",
                exception.Message);
        }
    }

    /// <summary>
    /// Corre la comprobación previa: los dos insumos se tienen que poder escribir y la PLANILLA tiene que llegar
    /// vacía. Se llama al leer el estado del lote y al mostrarse la pantalla, así el analista ve el aviso antes de
    /// pulsar el play.
    /// </summary>
    private async Task BeginStartChecksAsync(CancellationToken token)
    {
        if (_startProbe is null)
        {
            return;
        }

        await _startChecksLock.WaitAsync(token).ConfigureAwait(true);

        try
        {
            await RunStartChecksAsync(token).ConfigureAwait(true);
        }
        finally
        {
            _startChecksLock.Release();
        }
    }

    /// <summary>La comprobación en sí: lee las rutas, ajusta el vigilante y publica lo que encontró.</summary>
    private async Task RunStartChecksAsync(CancellationToken token)
    {
        if (_startProbe is not { } probe)
        {
            return;
        }

        StartReadinessRequest? request = await ReadStartRequestAsync().ConfigureAwait(true);

        if (request is null)
        {
            WatchInputs(null);
            ApplyReadiness(StartReadiness.Clear);
            ShowInputRoutes(InputRoutesFinding.None);

            return;
        }

        WatchInputs(request);

        try
        {
            StartReadiness readiness = await Task
                .Run(() => probe.Inspect(request), token)
                .ConfigureAwait(true);

            if (!token.IsCancellationRequested)
            {
                ApplyReadiness(readiness);
                LogFilledPolicyCells(request, readiness);
                await ApplyInputRoutesAsync(readiness, token).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // Otro refresco o el cierre de la vista canceló la comprobación: no se pisa lo que ya se mostró.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // El disco no respondió: la pantalla no puede afirmar que los archivos estén libres, así que el play
            // queda inactivo con un aviso que dice la verdad —no se pudo comprobar— en lugar de habilitarlo con
            // una respuesta que nadie verificó.
            Log.Warning(
                "Proceso desde Ejecución: no se pudo comprobar si los dos insumos se pueden escribir — {Motivo}",
                exception.Message);

            _lastReadiness = null;
            HasLockedInput = true;
            LockedInputText = StartNotices.Unverifiable;
            HasFilledPolicyCells = false;
            FilledPolicyCellsText = string.Empty;
            ShowInputRoutes(InputRoutesFinding.None);
        }
    }

    /// <summary>Publica lo que la comprobación encontró, en un solo paso, para que la vista no lo lea a medias.</summary>
    private void ApplyReadiness(StartReadiness readiness)
    {
        _lastReadiness = readiness;
        HasLockedInput = !readiness.CanStart;
        LockedInputText = HasLockedInput ? StartNotices.LockedInputs(readiness.LockedInputs) : string.Empty;
        ApplyFilledPolicyWarning();
    }

    /// <summary>
    /// S118: el aviso de celdas con importe sólo corresponde a una corrida que empieza de cero. En un lote
    /// avanzado esas celdas las llenó la propia Fase 2, así que el aviso ni se muestra ni bloquea el play.
    /// </summary>
    private void ApplyFilledPolicyWarning()
    {
        bool filled = _lastReadiness is { HasFilledPolicyCells: true } readiness
            && !HasLockedInput
            && !HasAdvancedBatch;

        HasFilledPolicyCells = filled;
        FilledPolicyCellsText = filled
            ? StartNotices.FilledPolicyCells(_lastReadiness!.FilledPolicyRows)
            : string.Empty;
    }

    /// <summary>Vuelve a aplicar el aviso de la PLANILLA con el estado del lote ya refrescado.</summary>
    internal void ReapplyFilledPolicyWarning() => ApplyFilledPolicyWarning();

    /// <summary>
    /// §2.29 (spec 0.30, regla 3): la PLANILLA que llega con importes es una incongruencia detectada, así que deja su
    /// línea en la bitácora de incongruencias —y, por la marca del evento, también en la de ejecución— con el
    /// archivo, la hoja y cuántas filas son. Antes se quedaba en la alerta de la pantalla y se iba con ella.
    /// </summary>
    /// <remarks>
    /// Se escribe sólo cuando el hallazgo cambia: la pantalla vuelve a comprobar cada vez que se abre y antes de
    /// cada corrida, y la bitácora no es un eco de los refrescos. Con un insumo tomado no se leyó la PLANILLA —la
    /// sonda devuelve cero—, así que tampoco se informa un hallazgo que no se comprobó.
    /// </remarks>
    private void LogFilledPolicyCells(StartReadinessRequest request, StartReadiness readiness)
    {
        int rows = readiness.CanStart ? readiness.FilledPolicyRows : 0;

        if (rows == _reportedFilledPolicyRows)
        {
            return;
        }

        _reportedFilledPolicyRows = rows;

        if (rows == 0)
        {
            return;
        }

        InconsistencyLog.Write(
            Log.Logger,
            StartInconsistencyLines.FilledPolicyCells(request.PlanillaPath, request.PlanillaSheet, rows));
    }

    /// <summary>Las rutas y la hoja de la PLANILLA que están guardadas; nulo cuando falta alguna de las dos rutas.</summary>
    private async Task<StartReadinessRequest?> ReadStartRequestAsync()
    {
        string? basePath = await ReadSettingAsync(AppConfigurationKeys.ConsolidadoPath).ConfigureAwait(true);
        string? planillaPath = await ReadSettingAsync(AppConfigurationKeys.PlanillaPath).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(basePath) && string.IsNullOrWhiteSpace(planillaPath))
        {
            return null;
        }

        string? planillaSheet = await ReadSettingAsync(AppConfigurationKeys.PlanillaSheet).ConfigureAwait(true);

        return new StartReadinessRequest(basePath, planillaPath, planillaSheet);
    }

    /// <summary>S152 y S154: el chequeo de rutas de los insumos, que corre después de la sonda. Las rutas cruzadas,
    /// los papeles invertidos o una hoja de la BASE sin importes en <c>CUOTA MENSUAL</c> dejan el play inactivo con
    /// su leyenda; lo que no se puede leer no bloquea: se avisa.</summary>
    private async Task ApplyInputRoutesAsync(StartReadiness readiness, CancellationToken token)
    {
        // El archivo tomado por otro programa ya tiene su aviso propio: mientras esté, no se lee la hoja de la BASE.
        if (readiness.LockedInputs.Count > 0)
        {
            ShowInputRoutes(InputRoutesFinding.None);
            return;
        }

        string? basePath = await ReadSettingAsync(AppConfigurationKeys.ConsolidadoPath).ConfigureAwait(true);
        string? baseSheet = await ReadSettingAsync(AppConfigurationKeys.ConsolidatedSheet).ConfigureAwait(true);
        string? planillaPath = await ReadSettingAsync(AppConfigurationKeys.PlanillaPath).ConfigureAwait(true);
        string? planillaSheet = await ReadSettingAsync(AppConfigurationKeys.PlanillaSheet).ConfigureAwait(true);
        InputRoutesFinding finding = await InspectInputRoutesAsync(basePath, baseSheet, planillaPath, planillaSheet, token).ConfigureAwait(true);

        if (!token.IsCancellationRequested)
        {
            ShowInputRoutes(finding);
        }
    }

    /// <summary>
    /// S152 y S154: primero las rutas cruzadas —mismo archivo y misma hoja— y después el CONTENIDO: qué libro es
    /// cada uno, con los papeles al derecho (<c>Consolidado 1</c> = el Excel anual con los importes;
    /// <c>Consolidado 2</c> = la planilla que se rellena).
    /// </summary>
    private async Task<InputRoutesFinding> InspectInputRoutesAsync(string? basePath, string? baseSheet, string? planillaPath, string? planillaSheet, CancellationToken token)
    {
        // Sin alguna de las cuatro claves no hay nada que comparar: el aviso del Anexo D ya dice que falta configurar.
        if (string.IsNullOrWhiteSpace(basePath) || string.IsNullOrWhiteSpace(baseSheet)
            || string.IsNullOrWhiteSpace(planillaPath) || string.IsNullOrWhiteSpace(planillaSheet))
        {
            return InputRoutesFinding.None;
        }

        string baseName = basePath.Trim();
        string sheetName = baseSheet.Trim();
        string planillaName = planillaPath.Trim();
        string planillaSheetName = planillaSheet.Trim();

        bool sameFile = string.Equals(NormalizePath(baseName), NormalizePath(planillaName), StringComparison.OrdinalIgnoreCase);

        if (sameFile && string.Equals(sheetName, planillaSheetName, StringComparison.OrdinalIgnoreCase))
        {
            return new(true, ExecutionNotices.CrossedInputRoutes);
        }

        if (_workbooks is not { } workbooks)
        {
            return UnverifiedBaseQuota(Path.GetFileName(baseName), sheetName);
        }

        InputRolesCheck check = await Task
            .Run(() => InputSheetRoles.Inspect(workbooks, baseName, sheetName, planillaName, planillaSheetName), token)
            .ConfigureAwait(true);

        return FindingFor(check, Path.GetFileName(baseName), sheetName, Path.GetFileName(planillaName), planillaSheetName);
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

    /// <summary>
    /// §2.24: con un insumo tomado el play queda inactivo. Avisar de eso cambia el habilitado, el color y el
    /// tooltip de la única acción principal, así que se anuncian las cuatro cosas juntas.
    /// </summary>
    partial void OnHasLockedInputChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        StartCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        NotifyPrimaryActionChanged();
    }

    /// <summary>
    /// S88 (spec 0.38): la PLANILLA con importes en las celdas de las pólizas también deja el play inactivo, con su
    /// leyenda como explicación; al limpiarla el play se habilita solo.
    /// </summary>
    partial void OnHasFilledPolicyCellsChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        StartCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        NotifyPrimaryActionChanged();
    }

    /// <summary>S152: el hallazgo de rutas cambia el habilitado, el tooltip y las acciones que lo leen, como el insumo tomado.</summary>
    partial void OnHasBlockingInputRoutesChanged(bool value)
    {
        OnPropertyChanged(nameof(StartToolTip));
        OnPropertyChanged(nameof(PrimaryIdleToolTip));
        StartCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        NotifyPrimaryActionChanged();
    }
}
