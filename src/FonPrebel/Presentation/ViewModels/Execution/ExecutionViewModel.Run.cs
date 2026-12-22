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
/// su lugar. Faltando una columna obligatoria deja el motivo a la vista y el detalle en la bitácora, y no
/// escribe; un grupo con incongruencia se deja intacto y el resto se escribe (S55).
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
/// hace, y sólo los que hace: los de las fases 4 y 5 quedan pendientes a propósito. T1: la fase 3 corre después
/// de la fase 2 y deja el resultado de cada jubilado en el lote.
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
    /// Una corrida nueva o una parada del analista reemplazan el avance —y es el momento en que los ítems de las fases
    /// se vuelven a crear para apuntar al avance nuevo—: el anillo de cada fase arranca de cero, y desde ahí la fase
    /// que corre manda sobre cualquier foto del lote (§2.24, S91).
    /// </summary>
    partial void OnRunProgressChanged(RunProgress value) => BuildPhases(_lastExecution);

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

    /// <summary>Las filas de avance de la corrida, en el orden del §3 del spec.</summary>
    public IReadOnlyList<RunPhaseItem> RunPhases => [ReadPhase, CompletePhase, PdfPhase, EmailPhase];

    /// <summary>
    /// INICIAR: corre las fases 1 y 2 sobre lo configurado. No arranca con el gate cerrado ni con el proceso
    /// ya en curso, así que pulsarlo dos veces no lee ni escribe dos veces.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRunStart))]
    private async Task StartAsync()
    {
        if (!CanRunStart || _disposed)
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

            // §2.29 regla 3: el arranque del analista queda en la bitácora con los dos insumos que se van a leer.
            Log.Information(
                "{Paso:l}",
                RunTrace.Started(settings.BasePath, settings.BaseSheet, settings.PlanillaPath, settings.PlanillaSheet));

            // §2.24: la comprobación se repite justo antes de abrir los archivos. Entre el refresco de la pantalla
            // y el clic el analista pudo abrir el Excel, que es el caso que se reportó.
            await BeginStartChecksAsync(CancellationToken.None).ConfigureAwait(true);

            if (HasLockedInput)
            {
                ShowRunResult(LockedInputText);

                return;
            }

            if (!await ReadInputsAsync(tools, settings).ConfigureAwait(true))
            {
                return;
            }

            // §2.30 r14 (T13): al terminar la fase 3 el lote queda abierto esperando el envío de correos. No se cierra
            // COMPLETADO hasta que la fase 4 termine de enviar lo que correspondía; el estado LISTO evita que la
            // aplicación lo confunda con una corrida interrumpida al abrirla.
            await KeepBatchOpenForSendingAsync().ConfigureAwait(true);
            await RefreshEmailSendStateAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (IsCancelRequested)
            {
                // §2.27: el analista pidió cancelar y el paso en curso terminó con un error. Manda la
                // cancelación: el lote se descarta en lugar de quedar como una falla que nadie pidió.
                Log.Warning(
                    exception,
                    "Proceso desde Ejecución: el paso falló después de pedir la cancelación");
                await HonourPendingCancelAsync().ConfigureAwait(true);

                return;
            }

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
            // §2.27: una cancelación confirmada cuando ya no quedaba otro punto de control se atiende acá, al
            // terminar el último paso, para que el lote no siga diciendo que está corriendo.
            await HonourPendingCancelAsync().ConfigureAwait(true);

            // T3: la corrida dejó de estar viva. Si la base todavía dice EJECUTANDO, la próxima lectura la
            // detecta como corrida interrumpida en lugar de dejar el play muerto para siempre.
            // S131 (spec 0.46): al completar las fases 1-3 el lote queda esperando el envío, así que su avance se
            // conserva; los anillos se reinician cuando la corrida cierra su ciclo —el informe de la Fase 5, o
            // cualquiera de las dos paradas del analista—.
            MarkRunStopped();
            IsRunning = false;

            // S155 (spec 0.55): al terminar la corrida —bien, fallida, cancelada o detenida— la pantalla vuelve a
            // leer el estado: cabecera, estado, hora y banderas del play al día. Una parada conserva su cabecera
            // terminal ya puesta por HonourCancel.
            await ReloadStateAfterRunAsync(keepTerminalHeader: _cancelHonoured).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// S155: el arranque exige también que el chequeo de rutas no esté bloqueando. El botón ya lo consulta, pero
    /// la acción tiene que respetarlo igual que <see cref="CanStart"/>.
    /// </summary>
    private bool CanRunStart => CanStart && !HasBlockingInputRoutes;

    /// <summary>
    /// S155: relee el estado persistido al terminar una corrida. Conserva el aviso del resultado y, en las dos
    /// paradas del analista, la cabecera terminal que HonourCancel dejó a la vista. Sin lector ni sonda no hace
    /// nada, así las pantallas sin estado persistido siguen como estaban.
    /// </summary>
    private async Task ReloadStateAfterRunAsync(bool keepTerminalHeader)
    {
        if (_disposed || (_reader is null && _startProbe is null))
        {
            return;
        }

        bool hadNotice = HasNotice;
        string noticeText = NoticeText;
        InfoBarSeverity noticeSeverity = NoticeSeverity;
        string code = BatchCode;
        string period = PeriodText;
        string status = BatchStatusText;
        string color = BatchStatusColor;
        string started = StartedAtText;
        string execution = ExecutionText;
        bool hasBatch = HasBatch;

        try
        {
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Otro refresco o el cierre de la vista canceló la lectura: no se pisa lo que ya se mostró.
        }

        if (keepTerminalHeader)
        {
            BatchCode = code;
            PeriodText = period;
            BatchStatusText = status;
            BatchStatusColor = color;
            StartedAtText = started;
            ExecutionText = execution;
            HasBatch = hasBatch;
            OnPropertyChanged(nameof(ShowsEmptyState));
        }

        if (hadNotice && !HasNotice)
        {
            ShowNotice((noticeText, noticeSeverity));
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
        EnterPhase(1);

        WorkbookSheet? source = await ReadInputSheetAsync(
            tools,
            settings.BasePath,
            settings.BaseSheet,
            PhaseSubprocess.Phase1ReadsBase).ConfigureAwait(true);

        if (source is null || await StopsForCancelAsync(1).ConfigureAwait(true))
        {
            return false;
        }

        // §2.29 regla 2: el recorrido se registra paso por paso, con lo que trajo cada hoja.
        LogStep(RunTrace.BaseRead(source));

        WorkbookSheet? target = await ReadInputSheetAsync(
            tools,
            settings.PlanillaPath,
            settings.PlanillaSheet,
            PhaseSubprocess.Phase1ReadsPlanilla).ConfigureAwait(true);

        if (target is null)
        {
            return false;
        }

        LogStep(RunTrace.PlanillaRead(target));

        // §2.27 regla 5: con las dos hojas leídas y antes de abrir el lote, la cancelación se atiende.
        if (await StopsForCancelAsync(1).ConfigureAwait(true))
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

        // Con el lote ya registrado, una cancelación confirmada acá lo deja descartado (§2.27 regla 2).
        if (await StopsForCancelAsync(1, 0, rows).ConfigureAwait(true))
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

        // A95: primer punto de control, entre la lectura y el respaldo; nunca dentro de la escritura.
        // §2.27: la cancelación se atiende en el mismo punto y manda sobre la pausa.
        if (await StopsForCancelAsync(1).ConfigureAwait(true) || StopRequestedBeforeWrite())
        {
            return false;
        }

        // T1: con la PLANILLA escrita y verificada, la fase 3 arma sus documentos desde el archivo, no desde lo
        // que la fase 1 leyó antes de escribir.
        if (!await CompleteSheetAsync(tools, settings, source, target).ConfigureAwait(true))
        {
            return false;
        }

        return await GeneratePdfsAsync(tools, settings).ConfigureAwait(true);
    }
}
