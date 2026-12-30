using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Lo que la pantalla Ejecución hace con el estado que lee: volcarlo en el lote activo, ofrecer la corrida
/// interrumpida y armar las cinco fases del indicador (S64).
/// </summary>
/// <remarks>
/// Va aparte de <c>ExecutionViewModel.cs</c> para que el archivo de la sección siga corto y se lea de arriba abajo,
/// como pide S2: ahí quedan la lectura y sus cancelaciones, y acá lo que se pinta con lo leído.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>Vuelca el estado leído en la pantalla. Sin lote se limpia todo y se arman las fases vacías.</summary>
    private void Apply(ExecutionLoadResult result)
    {
        BatchStateSnapshot? batch = result.ActiveBatch;

        // S130: al abrir la aplicación no se carga solo un lote LISTO, que terminó sus fases y espera una
        // decisión del analista: el play abre el lote siguiente. Si el lote ya es el actual de esta sesión, el
        // refresco lo conserva para poder terminar de operarlo sin volver a cargarlo desde cero.
        if (batch?.Status == BatchStatus.LISTO && !IsCurrentBatch(batch))
        {
            batch = null;
        }

        // S145: la corrida que terminó en esta pantalla sigue a la vista —el lote, su estado y su informe— aunque la
        // base ya no lo devuelva como lote activo; el play ofrece la ejecución nueva y el reintento tiene su lote.
        HasBatch = batch is not null || _finishedLot is not null;

        if (batch is null)
        {
            if (_finishedLot is null)
            {
                BatchCode = string.Empty;
                PeriodText = string.Empty;
                BatchStatusText = string.Empty;
                BatchStatusColor = ExecutionLabels.RunningColor;
                StartedAtText = string.Empty;
                ExecutionText = string.Empty;
            }

            IsBatchRunning = false;
        }
        else
        {
            ExecutionSnapshot? last = batch.LastExecution;

            BatchCode = batch.Code;
            PeriodText = ExecutionLabels.Period(batch.PeriodYear, batch.PeriodMonth);
            BatchStatusText = ExecutionLabels.BatchStatusLabel(batch.Status);
            BatchStatusColor = ExecutionLabels.BatchStatusColor(batch.Status);
            StartedAtText = last is null
                ? $"Lote creado el {ExecutionLabels.Date(batch.CreatedAtUtc)}"
                : $"Inicio de la ejecución {last.Number}: {ExecutionLabels.Date(last.StartedAtUtc)}";
            ExecutionText = last is null
                ? "Sin ejecuciones registradas todavía."
                : $"Ejecución {last.Number} de {batch.Executions.Count}";
            IsBatchRunning = result.Interrupted is null
                && (batch.Status == BatchStatus.EJECUTANDO
                    || last?.Status == BatchStatus.EJECUTANDO);
        }

        // S161 (spec 0.58): el tablero no se reinicia solo al terminar la corrida. Sólo «Cancelar y deshacer», que
        // descarta lo hecho, devuelve los anillos a cero; la corrida completada, la fallida y la detenida conservan
        // a la vista su resultado aunque la base ya no devuelva el lote como activo.
        bool hadSessionLot = _batch?.BatchId is not null || _finishedLot?.BatchId is not null || BatchCode.Length > 0;
        bool dropSessionRun = hadSessionLot && TheRunDiscardedItsWork();

        if (dropSessionRun)
        {
            RunProgress.ResetSessionRun();
        }

        // S131 y S161: un solo punto decide qué ejecución pintan los cinco anillos. Terminada la corrida en esta
        // sesión, el tablero sigue mostrando su resultado: la foto del lote o, si la base ya no lo trae activo, el
        // resultado que la corrida dejó en sus fases.
        BuildPhases(
            dropSessionRun ? null : ShownExecution(batch),
            finishedRunOnScreen: hadSessionLot && !dropSessionRun);

        // T14: la fase 3 COMPLETADA del lote cargado se recuerda para el botón «Enviar correos» y el registro de la
        // corrida en memoria se ata al lote abierto, para que el envío funcione al reabrir la aplicación.
        _snapshotPhase3Completed = batch?.LastExecution?.Phases.Any(
            phase => phase.Phase == 3 && phase.Status == PhaseStatus.COMPLETADA) ?? false;

        if (!IsRunning)
        {
            _batch = CreateLoadedRecorder(batch) ?? _finishedLot;
            _batchCompleted = batch?.Status == BatchStatus.COMPLETADO;
        }

        // T3: sin proceso vivo, el lote en EJECUTANDO es una corrida interrumpida y no una corrida en curso: la
        // pantalla ofrece resolverla en lugar de quedar bloqueada.
        ApplyInterruptedExecution(result.Interrupted);

        IsResumeAvailable = result.Resumable is not null;
        ResumeTargetText = result.Resumable is { } resumable
            ? $"Lote {resumable.BatchCode}, ejecución {resumable.Number}: {ExecutionLabels.BatchStatusLabel(resumable.Status)}. " +
              "La continuación de ese lote llega con el bloque B."
            : string.Empty;

        // A92: una sola decisión de fuente; con una corrida viva no toca nada.
        ApplyProgressSource();

        OnPropertyChanged(nameof(ShowsEmptyState));
    }

    /// <summary>
    /// S131 (spec 0.46): el único punto que decide qué ejecución pintan los cinco anillos. Sin un lote que la
    /// pantalla pueda operar no hay corrida que mostrar: las cinco fases quedan por igual en el estado neutro —0 %
    /// y «Sin lote»—. El lote que se mostró no es el actual: el play abre uno nuevo. S161: terminada la corrida en
    /// esta sesión el tablero conserva su resultado, y la fase que no llegó a correr se lee pendiente de ese lote.
    /// </summary>
    private static ExecutionSnapshot? ShownExecution(BatchStateSnapshot? batch) => batch?.LastExecution;

    /// <summary>
    /// S64: los ítems de las cinco fases se crean una vez por corrida —cada uno con el avance vivo de su fase—
    /// y desde ahí sólo se relee la fila persistida. Recrearlos en cada refresco reiniciaría la animación del
    /// anillo de un paso que ya estaba lleno. Sin ejecución se leen "Sin lote".
    /// </summary>
    private void BuildPhases(ExecutionSnapshot? execution, bool finishedRunOnScreen = false)
    {
        _lastExecution = execution;

        if (!PhasesBoundToCurrentRun())
        {
            foreach (ExecutionPhaseItem stale in Phases)
            {
                stale.PropertyChanged -= OnPhaseItemChanged;
                stale.Dispose();
            }

            Phases.Clear();

            foreach (int number in PhaseCatalog.Numbers)
            {
                ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(number, snapshot: null, RunProgress.For(number));

                // S145: el paso en curso que se lee junto al indicador sale del avance de la fase; el ítem avisa
                // cuando cambia y la pantalla lo vuelve a publicar.
                item.PropertyChanged += OnPhaseItemChanged;
                Phases.Add(item);
            }
        }

        foreach (ExecutionPhaseItem item in Phases)
        {
            item.Update(execution, finishedRunOnScreen);
        }

        NotifyCurrentStepChanged();
    }

    /// <summary>
    /// Relee del lote si la fase 4 terminó y si el lote ya pasó el arranque (S118). Se llama al refrescar la pantalla
    /// y al terminar la corrida; el play ya no ofrece el informe (S145), pero el avance persistido sí decide que un
    /// lote avanzado no lo reinicie el play.
    /// </summary>
    internal async Task RefreshReportAvailabilityAsync()
    {
        if (_disposed)
        {
            return;
        }

        int? batchId = _batch?.BatchId;
        bool phaseFourCompleted = false;
        bool advancedSnapshot = false;

        if (batchId is int id)
        {
            if (_stateQuery is not null)
            {
                BatchStateSnapshot? snapshot = await _stateQuery.GetBatchAsync(id).ConfigureAwait(true);

                if (snapshot?.LastExecution is { } execution)
                {
                    phaseFourCompleted = execution.Phases.Any(
                        phase => phase.Phase == 4 && phase.Status == PhaseStatus.COMPLETADA);
                    advancedSnapshot = execution.Phases.Any(
                        phase => phase.Phase is 3 or 4 && phase.Status == PhaseStatus.COMPLETADA);
                }
            }

            if (!phaseFourCompleted)
            {
                phaseFourCompleted = EmailPhase.StateLabel == RunPhaseItem.DoneState
                    || (_lastExecution?.Phases.Any(
                        phase => phase.Phase == 4 && phase.Status == PhaseStatus.COMPLETADA) ?? false);
            }
        }

        bool changed = _phaseFourCompleted != phaseFourCompleted
            || _snapshotAdvancedBatch != advancedSnapshot;

        _phaseFourCompleted = phaseFourCompleted;
        _snapshotAdvancedBatch = advancedSnapshot;

        if (changed)
        {
            NotifyReportStateChanged();
        }
    }

    /// <summary>El lote leído es el que esta pantalla ya tiene abierto en la sesión actual (S130).</summary>
    private bool IsCurrentBatch(BatchStateSnapshot batch) =>
        (_batch is { Code.Length: > 0 } current && string.Equals(current.Code, batch.Code, StringComparison.Ordinal))
        || (HasBatch && string.Equals(BatchCode, batch.Code, StringComparison.Ordinal));

    /// <summary>Los ítems que hay pertenecen a la corrida en curso: su fase es la de este <see cref="RunProgress"/>.</summary>
    private bool PhasesBoundToCurrentRun() =>
        Phases.Count == PhaseCatalog.Numbers.Count
        && Phases.All(item => ReferenceEquals(item.Progress, RunProgress.For(item.Number)));

    /// <summary>Vigilantes de las carpetas de los dos insumos; se rehacen cuando cambian las rutas.</summary>
    private readonly List<FileSystemWatcher> _inputWatchers = [];

    private List<string> _watchedPaths = [];
    private bool _watchingStartChecks;

    /// <summary>S88: empieza a vigilar los dos insumos configurados; se llama al mostrarse la sección.</summary>
    internal void WatchStartChecks()
    {
        ResumeRunClockTimerIfActive();

        if (!_disposed && _startProbe is not null)
        {
            _watchingStartChecks = true;
        }
    }

    /// <summary>
    /// S88: ajusta los vigilantes a las rutas configuradas —uno por carpeta, sin filtro, y sólo reacciona a los dos
    /// archivos—. Si la carpeta todavía no existe no hay nada que vigilar; el refresco siguiente lo vuelve a probar.
    /// </summary>
    private void WatchInputs(StartReadinessRequest? request)
    {
        if (!_watchingStartChecks || _disposed)
        {
            return;
        }

        List<string> paths = [];

        foreach (string? path in new[] { request?.BasePath, request?.PlanillaPath })
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                paths.Add(NormalizePath(path!));
            }
        }

        if (paths.SequenceEqual(_watchedPaths, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        DisposeInputWatchers();
        _watchedPaths = paths;

        IEnumerable<string> directories = paths
            .Select(TryGetDirectory)
            .Where(directory => !string.IsNullOrWhiteSpace(directory))
            .Select(directory => directory!)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (string directory in directories)
        {
            try
            {
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                FileSystemWatcher watcher = new(directory)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                };

                watcher.Changed += OnInputChanged;
                watcher.Created += OnInputChanged;
                watcher.Deleted += OnInputChanged;
                watcher.Renamed += OnInputRenamed;
                watcher.Error += OnInputWatcherError;
                watcher.EnableRaisingEvents = true;

                _inputWatchers.Add(watcher);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Log.Warning(
                    "Ejecución: no se pudo vigilar la carpeta «{Carpeta}» — {Motivo}",
                    directory,
                    exception.Message);
            }
        }
    }

    private void OnInputChanged(object sender, FileSystemEventArgs e)
    {
        if (IsWatchedInput(e.FullPath))
        {
            NotifyInputsMayHaveChanged();
        }
    }

    private void OnInputRenamed(object sender, RenamedEventArgs e)
    {
        // Excel guarda reemplazando: un archivo temporal se renombra encima del libro real.
        if (IsWatchedInput(e.FullPath) || IsWatchedInput(e.OldFullPath))
        {
            NotifyInputsMayHaveChanged();
        }
    }

    private void OnInputWatcherError(object sender, ErrorEventArgs e)
    {
        Log.Debug("Ejecución: el vigilante de los insumos avisó un error — {Motivo}", e.GetException().Message);
        _watchedPaths = [];
        NotifyInputsMayHaveChanged();
    }

    private static string NormalizePath(string path)
    {
        string trimmed = path.Trim();

        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return trimmed;
        }
    }

    private static string? TryGetDirectory(string path)
    {
        try
        {
            return Path.GetDirectoryName(path);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private bool IsWatchedInput(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full = NormalizePath(path);

        return _watchedPaths.Any(watched => string.Equals(watched, full, StringComparison.OrdinalIgnoreCase));
    }

    private void DisposeInputWatchers()
    {
        foreach (FileSystemWatcher watcher in _inputWatchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Changed -= OnInputChanged;
                watcher.Created -= OnInputChanged;
                watcher.Deleted -= OnInputChanged;
                watcher.Renamed -= OnInputRenamed;
                watcher.Error -= OnInputWatcherError;
                watcher.Dispose();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                // Soltar un vigilante que ya no existe no puede tumbar la pantalla.
            }
        }

        _inputWatchers.Clear();
    }
}
