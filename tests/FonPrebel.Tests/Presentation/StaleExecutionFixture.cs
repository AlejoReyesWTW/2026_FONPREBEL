using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T3: un lote que quedó en <c>EJECUTANDO</c> sin ningún proceso vivo, sobre una base SQLite real y con los
/// servicios reales de lotes, huellas y fases. Reproduce el estado que dejó el paso de verdad —el lote
/// <c>2026-11-002</c>, con las fases 1 y 2 completadas y el resto pendientes— sin escribir nada en
/// <c>%LOCALAPPDATA%</c>.
/// </summary>
/// <remarks>
/// El lote se arma con los mismos servicios que usa la aplicación: crear el lote, iniciar su ejecución, registrar
/// las huellas de los dos insumos y cerrar las fases 1 y 2 como completadas. La corrida queda viva en la base y no
/// en el registro de la sesión, que es exactamente la huella de un proceso que murió.
/// </remarks>
internal sealed class StaleExecutionFixture : IDisposable
{
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";

    /// <summary>Cédula del jubilado cuyo PDF la corrida interrumpida dejó en la carpeta de salida.</summary>
    internal const string Cedula = "8123456";

    /// <summary>Bytes del PDF sembrado: lo que se afirma es que se movió, no que se pueda abrir.</summary>
    internal static readonly byte[] PdfBytes = [0x25, 0x50, 0x44, 0x46];

    private readonly ServiceProvider _provider;
    private readonly TempDirectory _folder = new();
    private readonly TestDatabase _database = new();
    private bool _seeded;

    internal StaleExecutionFixture()
    {
        _database.Migrate();

        BasePath = Path.Combine(_folder.Path, BaseFileName);
        PlanillaPath = Path.Combine(_folder.Path, PlanillaFileName);
        // S158: la clave guarda la raíz de salida; los PDF y el respaldo van en sus subcarpetas «PDFs» y «Respaldo».
        OutputFolder = Path.Combine(_folder.Path, "salida");

        File.WriteAllBytes(BasePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
        File.WriteAllBytes(PlanillaPath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x01]);

        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelBatches();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(_database.Factory);

        _provider = services.BuildServiceProvider();

        Store = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);

        State = _provider.GetRequiredService<IBatchStateQuery>();
        Batches = _provider.GetRequiredService<IBatchService>();        Phases = _provider.GetRequiredService<IPhaseExecutionService>();
        Fingerprints = _provider.GetRequiredService<IInputFingerprintService>();
        Interrupted = _provider.GetRequiredService<IInterruptedExecutionService>();
        Recipients = _provider.GetRequiredService<IBatchRecipientService>();

        Execution = new ExecutionViewModel(
            Gate,
            stateQuery: State,
            resumeService: _provider.GetRequiredService<IBatchResumeService>(),
            configurationStore: Store,
            workbookReader: Reader,
            fillCalculator: Calculator,
            workbookWriter: Writer,
            confirmationDialog: Dialog,
            batchService: Batches,
            fingerprintService: Fingerprints,
            phaseExecutionService: Phases,
            interruptedExecutionService: Interrupted,
            discardService: _provider.GetRequiredService<IBatchDiscardService>(),
            paths: _database.Paths);
    }

    internal string BasePath { get; }

    internal string PlanillaPath { get; }

    /// <summary>Carpeta de salida configurada: es donde la fase 3 deja sus PDFs y donde la cancelación los busca.</summary>
    internal string OutputFolder { get; }

    internal ConfigurationReadinessGate Gate { get; } = new();

    internal FakeWorkbookReader Reader { get; } = new();

    internal FakeFillCalculator Calculator { get; } = new();

    internal FakeWorkbookWriter Writer { get; } = new();

    internal CancelDialog Dialog { get; } = new();

    internal AppConfigurationStore Store { get; }

    internal IBatchStateQuery State { get; }

    internal IBatchService Batches { get; }

    internal IPhaseExecutionService Phases { get; }

    internal IInputFingerprintService Fingerprints { get; }

    internal IInterruptedExecutionService Interrupted { get; }

    /// <summary>Destinatarios del lote con los servicios reales, para sembrar y leer estados del PDF.</summary>
    internal IBatchRecipientService Recipients { get; }

    internal ExecutionViewModel Execution { get; }

    /// <summary>
    /// Deja el lote en el estado del paso de verdad: ejecución en <c>EJECUTANDO</c>, huellas de los dos insumos
    /// registradas, fases 1 y 2 completadas y las fases 3 a 5 pendientes.
    /// </summary>
    internal async Task<StuckRun> SeedStuckRunAsync()
    {
        BatchOperationResult<BatchCreated> created = await Batches.CreateAsync(
            new BatchCreationRequest(2026, 11, "analista"));

        Assert.True(created.Succeeded, $"El lote de prueba debe crearse: {created.Outcome} {created.Detail}");

        BatchCreated batch = created.Value!;

        BatchOperationResult<ExecutionAppended> started = await Batches.StartExecutionAsync(batch.ExecutionId);

        Assert.True(started.Succeeded, $"La ejecución debe iniciarse: {started.Outcome} {started.Detail}");

        BatchOperationResult captured = await Fingerprints.CaptureAsync(
            batch.ExecutionId,
            [
                new InputFileDescriptor(InputFileRole.Consolidated, BasePath),
                new InputFileDescriptor(InputFileRole.AnalystFile, PlanillaPath),
            ]);

        Assert.True(captured.Succeeded, $"Las huellas deben registrarse: {captured.Outcome} {captured.Detail}");

        await CompletePhaseAsync(batch.ExecutionId, phase: 1, processed: 1167);
        await CompletePhaseAsync(batch.ExecutionId, phase: 2, processed: 120, total: 127);

        return new StuckRun(batch.BatchId, batch.Code, batch.ExecutionId);
    }

    /// <summary>
    /// El estado que deja un proceso que murió **después** de escribir la PLANILLA y de generar un PDF: el lote en
    /// <c>EJECUTANDO</c>, el respaldo de esa escritura guardado en su ejecución, la PLANILLA ya escrita en su ruta y
    /// el PDF del jubilado en la carpeta de salida. Es el escenario del analista que corrió con una ruta equivocada y
    /// no pudo volver a intentarlo.
    /// </summary>
    internal async Task<StuckRun> SeedInterruptedRunWithWrittenPlanillaAsync()
    {
        StuckRun run = await SeedStuckRunAsync();

        await SeedConfigurationAsync();

        // La carpeta de salida sólo se configura en este escenario: es donde la fase 3 dejó el PDF que hay que mover.
        await Store.WriteTextAsync(AppConfigurationKeys.OutputFolder, OutputFolder);

        // El respaldo tiene el contenido original; la PLANILLA quedó con el que la fase 2 escribió.
        OriginalPlanillaBytes = await File.ReadAllBytesAsync(PlanillaPath);

        // S143: la carpeta del lote sale de su fecha de creación y de su código; el respaldo y el PDF que la
        // corrida dejó van en ella.
        BatchStateSnapshot snapshot = (await State.GetBatchAsync(run.BatchId))!;
        string batchFolder = BatchFolderResolver.BatchFolder(
            OutputFolder,
            snapshot.CreatedAtUtc.ToLocalTime(),
            run.Code);

        Directory.CreateDirectory(batchFolder);

        // S158 y S164: el respaldo del lote vive en la subcarpeta «Respaldo» de la raíz de salida, llamado como
        // el archivo original con su código al final; la carpeta del lote se queda con sus PDFs.
        BackupPath = BatchFolderResolver.BackupPath(
            OutputFolder,
            snapshot.CreatedAtUtc.ToLocalTime(),
            run.Code,
            PlanillaFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
        File.WriteAllBytes(BackupPath, OriginalPlanillaBytes);
        File.WriteAllBytes(PlanillaPath, [0x50, 0x4B, 0x03, 0x04, 0x77, 0x88]);

        BatchOperationResult recorded = await Batches
            .SetPlanillaRestorePointAsync(run.ExecutionId, PlanillaPath, BackupPath);

        Assert.True(recorded.Succeeded, $"La restauración tiene que quedar registrada: {recorded.Outcome} {recorded.Detail}");

        PdfPath = Path.Combine(batchFolder, "JUBILADO CON PDF.pdf");
        File.WriteAllBytes(PdfPath, PdfBytes);

        BatchOperationResult registered = await Recipients.RegisterAsync(
            run.BatchId,
            [new RecipientRegistration(Cedula, "JUBILADO CON PDF")]);

        Assert.True(registered.Succeeded, $"El jubilado debe registrarse: {registered.Outcome} {registered.Detail}");

        BatchOperationResult generated = await Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(run.BatchId, Cedula, PdfStatus.GENERADO, PdfPath));

        Assert.True(generated.Succeeded, $"El PDF debe quedar GENERADO: {generated.Outcome} {generated.Detail}");

        return run;
    }

    /// <summary>Contenido con el que la PLANILLA arrancó: es lo que la restauración tiene que devolver.</summary>
    internal byte[] OriginalPlanillaBytes { get; private set; } = [];

    /// <summary>Ruta del respaldo que la corrida guardó en su ejecución.</summary>
    internal string BackupPath { get; private set; } = string.Empty;

    /// <summary>Ruta del PDF que la corrida dejó en la carpeta de salida.</summary>
    internal string PdfPath { get; private set; } = string.Empty;

    /// <summary>
    /// S143: carpeta del lote descartado —<c>&lt;Descartados&gt;\AAAA\MES\DÍA\CÓDIGO</c>—, con la fecha de
    /// creación del lote y su código.
    /// </summary>
    internal string DiscardedBatchFolder(string batchCode, DateTime createdAtUtc) =>
        BatchFolderResolver.DiscardedBatchFolder(
            Path.Combine(OutputFolder, BatchFolderResolver.PdfFolderName, BatchFolderResolver.DiscardedFolderName),
            createdAtUtc.ToLocalTime(),
            batchCode);

    /// <summary>Una corrida completa desde el botón, con la configuración mínima ya válida.</summary>
    internal async Task RunAsync()
    {
        await SeedConfigurationAsync();

        Gate.Report(true);
        Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        await Execution.StartCommand.ExecuteAsync(null);
    }

    /// <summary>Contexto nuevo: lo que se afirma viene de la base, no de la memoria de la corrida.</summary>
    internal AppDbContext Context() => _database.CreateContext();

    /// <summary>Las cinco fases de la ejecución tal como quedaron guardadas.</summary>
    internal async Task<PhaseRow[]> ReadPhasesAsync(int executionId)
    {
        using AppDbContext context = Context();

        return await context.PhaseExecutions
            .AsNoTracking()
            .Where(phase => phase.BatchExecutionId == executionId)
            .OrderBy(phase => phase.Phase)
            .Select(phase => new PhaseRow(
                phase.Phase,
                phase.Status,
                phase.ProcessedCount,
                phase.TotalCount,
                phase.FinishedAtUtc,
                phase.LastErrorCode,
                phase.LastErrorMessage))
            .ToArrayAsync();
    }

    /// <summary>Identificador de la única ejecución registrada, para observarla desde dentro de la corrida.</summary>
    internal async Task<int> ReadSingleExecutionIdAsync()
    {
        using AppDbContext context = Context();

        return await context.BatchExecutions.Select(execution => execution.Id).SingleAsync();
    }

    public void Dispose()
    {
        Execution.Dispose();
        _provider.Dispose();
        _database.Dispose();
        _folder.Dispose();
    }

    private async Task CompletePhaseAsync(int executionId, int phase, int processed, int? total = null)
    {
        BatchOperationResult start = await Phases.StartAsync(executionId, phase, total ?? processed);

        Assert.True(start.Succeeded, $"La fase {phase} debe iniciarse: {start.Outcome} {start.Detail}");

        BatchOperationResult closed = await Phases.CloseAsync(
            executionId,
            phase,
            PhaseStatus.COMPLETADA,
            processed,
            total ?? processed,
            errorCode: null,
            errorMessage: null);

        Assert.True(closed.Succeeded, $"La fase {phase} debe cerrarse: {closed.Outcome} {closed.Detail}");
    }

    private async Task SeedConfigurationAsync()
    {
        if (_seeded)
        {
            return;
        }

        await Store.WriteTextAsync(AppConfigurationKeys.ConsolidadoPath, BasePath);
        await Store.WriteTextAsync(AppConfigurationKeys.PlanillaPath, PlanillaPath);
        await Store.WriteTextAsync(AppConfigurationKeys.ConsolidatedSheet, RunFixture.SheetName);
        await Store.WriteTextAsync(AppConfigurationKeys.PlanillaSheet, ExecutionPdfFixture.PlanillaSheet);

        _seeded = true;
    }
}

/// <summary>Lote que quedó a medias: su clave, su identificador legible y su ejecución.</summary>
internal sealed record StuckRun(int BatchId, string Code, int ExecutionId);

/// <summary>Una fila de fase leída de la base, sin arrastrar el contexto.</summary>
internal sealed record PhaseRow(
    int Phase,
    PhaseStatus Status,
    int ProcessedCount,
    int? TotalCount,
    DateTime? FinishedAtUtc,
    string? LastErrorCode,
    string? LastErrorMessage);
