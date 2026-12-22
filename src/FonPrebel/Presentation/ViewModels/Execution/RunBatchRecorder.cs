using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// A77 (F1-5 y F2-9, §2.24.5 y §3): el registro del lote y de las horas de la corrida. Abre el lote con su
/// ejecución y las huellas de los dos insumos, arranca la fila de cada fase y la cierra con su resultado.
/// </summary>
/// <remarks>
/// <para>
/// El lote se crea una vez por corrida, después de leer y contar los dos insumos —las filas ya se conocen— y
/// antes de la confirmación de la escritura, así el estado de las fases sobrevive al cierre de la ventana. Una
/// corrida nueva abre su propio lote: nunca se reusa el de la anterior (§2.8 regla 5).
/// </para>
/// <para>
/// Cumple <see cref="IPhaseExecutionService"/> para no repetir sus reglas: acá sólo se arma qué se guarda, y un
/// rechazo se devuelve tal cual para que la pantalla lo registre. Ninguno de los métodos lanza.
/// </para>
/// </remarks>
internal sealed class RunBatchRecorder
{
    private readonly IBatchService _batches;
    private readonly IInputFingerprintService _fingerprints;
    private readonly IPhaseExecutionService _phases;

    internal RunBatchRecorder(
        IBatchService batches,
        IInputFingerprintService fingerprints,
        IPhaseExecutionService phases)
    {
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(fingerprints);
        ArgumentNullException.ThrowIfNull(phases);

        _batches = batches;
        _fingerprints = fingerprints;
        _phases = phases;
    }

    private RunBatchRecorder(
        IBatchService batches,
        IInputFingerprintService fingerprints,
        IPhaseExecutionService phases,
        int batchId,
        int executionId,
        string code,
        DateTime period,
        DateTime createdAtUtc,
        DateTime startedAtUtc)
    {
        _batches = batches;
        _fingerprints = fingerprints;
        _phases = phases;
        BatchId = batchId;
        ExecutionId = executionId;
        Code = code;
        Period = period;
        CreatedAtUtc = createdAtUtc;
        StartedAtUtc = startedAtUtc;
    }

    /// <summary>
    /// Se ata al lote y la ejecución que la base ya tiene guardados, para que la fase 4 pueda escribir sobre el
    /// lote abierto que la pantalla cargó al reabrir la aplicación (§2.30 r14).
    /// </summary>
    internal static RunBatchRecorder Attach(
        IBatchService batches,
        IInputFingerprintService fingerprints,
        IPhaseExecutionService phases,
        int batchId,
        int executionId,
        string code,
        DateTime period,
        DateTime createdAtUtc,
        DateTime startedAtUtc) =>
        new(batches, fingerprints, phases, batchId, executionId, code, period, createdAtUtc, startedAtUtc);

    /// <summary>
    /// S156: el periodo del lote sale de la pestaña de la PLANILLA. Se toma el mes reconocido en el nombre de la
    /// hoja; el año, de la hoja si lo trae y, si no, del periodo ya elegido por la corrida cuando coincide con ese
    /// mes —y, si no corresponde, del año en curso—. Si la hoja no dice un mes, se conserva el periodo elegido.
    /// </summary>
    internal static EmailSendPeriod PeriodForBatch(string? planillaSheet, EmailSendPeriod chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        SheetMonth? sheet = InputSheetRoles.MonthOf(planillaSheet);

        if (sheet is null)
        {
            return chosen;
        }

        int year = sheet.Year
            ?? (chosen.MonthNumber == sheet.Month ? chosen.Year : DateTime.Now.Year);

        return new EmailSendPeriod(BatchFolderResolver.MonthFolder(sheet.Month), year);
    }

    /// <summary>Ejecución del lote de esta corrida; nula mientras no se haya podido abrir el lote.</summary>
    internal int? ExecutionId { get; private set; }

    /// <summary>
    /// Lote de esta corrida. Lo necesita la fase 3 para dejar el resultado de cada jubilado en su destinatario
    /// (T1): sin lote no hay dónde registrarlo.
    /// </summary>
    internal int? BatchId { get; private set; }

    /// <summary>Identificador legible del lote de esta corrida.</summary>
    internal string Code { get; private set; } = string.Empty;

    /// <summary>S156: periodo con el que se abrió el lote: el mes de la pestaña de la PLANILLA.</summary>
    internal DateTime Period { get; private set; }

    /// <summary>
    /// Fecha de creación del lote en UTC: es la del inicio de su ejecución. Con ella —y no con la hora en que se
    /// escribe cada archivo— se resuelve la carpeta del lote (S143).
    /// </summary>
    internal DateTime CreatedAtUtc { get; private set; }

    /// <summary>Hora a la que se abrió el lote, que es el inicio de la ejecución.</summary>
    internal DateTime StartedAtUtc { get; private set; }

    /// <summary>
    /// Abre el lote de la corrida: lo crea, inicia su ejecución, registra la huella de los dos archivos ya
    /// leídos y arranca la fila de la fase 1 con las filas contadas. Devuelve el motivo cuando algo falla.
    /// </summary>
    internal async Task<string?> OpenAsync(
        string basePath,
        string planillaPath,
        int rows,
        EmailSendPeriod period,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(period);

        // S156: el periodo del lote sale de la pestaña de la PLANILLA, no del reloj; el reloj es la fecha de
        // creación del lote, que resuelve su carpeta.
        Period = new DateTime(period.Year, period.MonthNumber, 1);
        CreatedAtUtc = DateTime.UtcNow;
        StartedAtUtc = CreatedAtUtc;

        BatchOperationResult<BatchCreated> created = await _batches
            .CreateAsync(
                new BatchCreationRequest(Period.Year, Period.Month, Environment.UserName),
                cancellationToken)
            .ConfigureAwait(false);

        if (!created.Succeeded)
        {
            return created.Detail;
        }

        ExecutionId = created.Value!.ExecutionId;
        BatchId = created.Value.BatchId;
        Code = created.Value.Code;

        BatchOperationResult<ExecutionAppended> started = await _batches
            .StartExecutionAsync(ExecutionId.Value, cancellationToken)
            .ConfigureAwait(false);

        if (!started.Succeeded)
        {
            return started.Detail;
        }

        // Las huellas son las de los dos archivos que la fase 1 acaba de leer: el lote queda atado al contenido
        // real de los insumos, no a su nombre (§Anexo F.4).
        BatchOperationResult captured = await _fingerprints
            .CaptureAsync(
                ExecutionId.Value,
                [
                    new InputFileDescriptor(InputFileRole.Consolidated, basePath),
                    new InputFileDescriptor(InputFileRole.AnalystFile, planillaPath),
                ],
                cancellationToken)
            .ConfigureAwait(false);

        if (!captured.Succeeded)
        {
            return captured.Detail;
        }

        BatchOperationResult phase = await _phases
            .StartAsync(ExecutionId.Value, 1, rows, cancellationToken)
            .ConfigureAwait(false);

        return phase.Succeeded ? null : phase.Detail;
    }

    /// <summary>Arranca la fila de una fase con su universo; sin lote abierto no hay nada que arrancar.</summary>
    internal Task<BatchOperationResult> StartPhaseAsync(
        int phase,
        int? totalCount,
        CancellationToken cancellationToken = default) =>
        ExecutionId is int executionId
            ? _phases.StartAsync(executionId, phase, totalCount, cancellationToken)
            : Task.FromResult(NoBatch());

    /// <summary>La fase terminó bien: queda completada, con su avance y sus horas.</summary>
    internal Task<BatchOperationResult> CloseCompletedAsync(
        int phase,
        int processedCount,
        int? totalCount,
        CancellationToken cancellationToken = default) =>
        CloseAsync(phase, PhaseStatus.COMPLETADA, processedCount, totalCount, null, null, cancellationToken);

    /// <summary>La fase no se hizo: queda cancelada, con el motivo a la vista y sin afirmar que salió bien.</summary>
    internal Task<BatchOperationResult> CloseCancelledAsync(
        int phase,
        int processedCount,
        int? totalCount,
        string code,
        string reason,
        CancellationToken cancellationToken = default) =>
        CloseAsync(phase, PhaseStatus.CANCELADA, processedCount, totalCount, code, reason, cancellationToken);

    /// <summary>La fase falló: queda fallida, con su código y su motivo, y no se toca el avance anterior.</summary>
    internal Task<BatchOperationResult> CloseFailedAsync(
        int phase,
        string code,
        string reason,
        int? totalCount = null,
        CancellationToken cancellationToken = default) =>
        CloseAsync(phase, PhaseStatus.FALLIDA, 0, totalCount, code, reason, cancellationToken);

    /// <summary>
    /// §2.27 regla 2: la corrida la canceló el analista, así que el lote y su ejecución quedan cerrados como
    /// <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/>. Un lote en ese estado se descarta: no se reanuda, no se
    /// reprocesa y no se toca en ninguna corrida posterior.
    /// </summary>
    internal Task<BatchOperationResult> CloseAsCancelledByAnalystAsync(CancellationToken cancellationToken = default) =>
        ExecutionId is int executionId
            ? _batches.CloseExecutionAsync(executionId, BatchStatus.CANCELADO_POR_ANALISTA, cancellationToken)
            : Task.FromResult(NoBatch());

    /// <summary>
    /// §2.30 r14 (T13): al terminar la fase 3 el lote queda abierto esperando el envío de correos, en
    /// <see cref="BatchStatus.LISTO"/>: no terminal y no reanudable, sin confundirse con una corrida interrumpida.
    /// </summary>
    internal Task<BatchOperationResult> MarkAwaitingSendingAsync(CancellationToken cancellationToken = default) =>
        ExecutionId is int executionId
            ? _batches.SetStateAsync(executionId, BatchStatus.LISTO, cancellationToken)
            : Task.FromResult(NoBatch());

    /// <summary>
    /// §2.28 regla 14: la fase 4 terminó de enviar lo que correspondía y el lote se cierra <c>COMPLETADO</c> con
    /// su hora de fin.
    /// </summary>
    internal Task<BatchOperationResult> CloseAsCompletedAsync(CancellationToken cancellationToken = default) =>
        ExecutionId is int executionId
            ? _batches.CloseExecutionAsync(executionId, BatchStatus.COMPLETADO, cancellationToken)
            : Task.FromResult(NoBatch());

    /// <summary>
    /// §2.28 regla 10: guarda la ruta del respaldo que la escritura de la PLANILLA usó, con la ruta original del
    /// archivo. Es lo que permite que la cancelación restaure ese respaldo y no uno cualquiera del mismo nombre.
    /// </summary>
    internal Task<BatchOperationResult> RecordPlanillaRestorePointAsync(
        string planillaPath,
        string backupPath,
        CancellationToken cancellationToken = default) =>
        ExecutionId is int executionId
            ? _batches.SetPlanillaRestorePointAsync(executionId, planillaPath, backupPath, cancellationToken)
            : Task.FromResult(NoBatch());

    private Task<BatchOperationResult> CloseAsync(
        int phase,
        PhaseStatus status,
        int processedCount,
        int? totalCount,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken) =>
        ExecutionId is int executionId
            ? _phases.CloseAsync(
                executionId,
                phase,
                status,
                processedCount,
                totalCount,
                errorCode,
                errorMessage,
                cancellationToken)
            : Task.FromResult(NoBatch());

    private static BatchOperationResult NoBatch() =>
        BatchOperationResult.Failed(
            BatchOutcome.ExecutionNotFound,
            "La corrida no tiene lote registrado: no hay hora de fase que guardar.");
}
