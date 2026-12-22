using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A77 (F1-5 y F2-9): la corrida crea su lote con el código, el inicio y las huellas de los dos insumos, y
/// cierra cada fase con sus horas y su estado. Lo que se guarda se lee con un contexto nuevo, así el lote y
/// las horas sobreviven al cierre de la ventana.
/// </summary>
public sealed class ExecutionRunBatchTests
{
    /// <summary>
    /// Un lote por corrida: el código, el inicio, la ejecución y las dos huellas apuntando a los dos archivos
    /// reales que la corrida leyó.
    /// </summary>
    [Fact]
    public async Task A_run_creates_one_batch_with_its_code_start_and_the_two_fingerprints()
    {
        using RunBatchFixture fixture = new();

        await fixture.RunAsync();

        using AppDbContext context = fixture.Context();

        Batch batch = await context.Batches.Include(item => item.Executions).SingleAsync();

        Assert.False(string.IsNullOrWhiteSpace(batch.Code));
        // S156 r1: el periodo del lote sale de la pestaña de la PLANILLA configurada (AGOSTO), no del reloj.
        Assert.Equal(DateTime.Now.Year, batch.PeriodYear);
        Assert.Equal(8, batch.PeriodMonth);
        Assert.Equal(Environment.UserName, batch.CreatedBy);
        Assert.True((DateTime.UtcNow - batch.CreatedAtUtc).Duration() < TimeSpan.FromMinutes(2));

        BatchExecution execution = Assert.Single(batch.Executions);

        // §2.30 r14 (T13): al terminar la fase 3 el lote queda abierto esperando el envío de correos: no se cierra
        // COMPLETADO hasta que la fase 4 termine de enviar lo que correspondía.
        Assert.Equal(BatchStatus.LISTO, execution.Status);
        Assert.Equal(BatchStatus.LISTO, batch.Status);
        Assert.True((DateTime.UtcNow - execution.StartedAtUtc).Duration() < TimeSpan.FromMinutes(2));
        Assert.Null(execution.FinishedAtUtc);

        List<ExecutionInputFingerprint> fingerprints = await context.ExecutionInputFingerprints
            .Where(fingerprint => fingerprint.BatchExecutionId == execution.Id)
            .OrderBy(fingerprint => fingerprint.Role)
            .ToListAsync();

        Assert.Equal(2, fingerprints.Count);
        Assert.Equal(
            [InputFileRole.AnalystFile, InputFileRole.Consolidated],
            fingerprints.Select(fingerprint => fingerprint.Role));
        Assert.Equal(
            [fixture.PlanillaPath, fixture.BasePath],
            fingerprints.Select(fingerprint => fingerprint.FilePath));
        Assert.All(fingerprints, fingerprint => Assert.Equal(64, fingerprint.Sha256.Length));
        Assert.All(fingerprints, fingerprint => Assert.True(fingerprint.FileSizeBytes > 0));
    }

    /// <summary>Una segunda corrida abre su propio lote: no reusa el de la primera ni sus huellas.</summary>
    [Fact]
    public async Task A_second_run_creates_a_second_batch_and_does_not_reuse_the_first()
    {
        using RunBatchFixture fixture = new();

        await fixture.RunAsync();

        string firstCode;

        using (AppDbContext first = fixture.Context())
        {
            firstCode = (await first.Batches.SingleAsync()).Code;
        }

        await fixture.RunAsync();

        using AppDbContext context = fixture.Context();
        List<Batch> batches = await context.Batches.OrderBy(batch => batch.Id).ToListAsync();

        Assert.Equal(2, batches.Count);
        Assert.NotEqual(batches[0].Code, batches[1].Code);
        Assert.Equal(firstCode, batches[0].Code);

        List<BatchExecution> executions = await context.BatchExecutions.ToListAsync();

        Assert.Equal(2, executions.Count);
        Assert.Equal(
            batches.Select(batch => batch.Id).Order(),
            executions.Select(execution => execution.BatchId).Order());

        // Cada ejecución guardó sus dos huellas: la segunda no hereda las filas de la primera.
        Assert.All(
            executions,
            execution => Assert.Equal(
                2,
                context.ExecutionInputFingerprints.Count(
                    fingerprint => fingerprint.BatchExecutionId == execution.Id)));
    }

    /// <summary>
    /// Fase 1 y fase 2 dejan sus horas y su estado; una fase que falla deja el motivo y no hay lote ni
    /// ejecución que digan que la corrida salió bien.
    /// </summary>
    [Fact]
    public async Task A_failed_phase_persists_the_failure_and_no_batch_claims_success()
    {
        using RunBatchFixture fixture = new();
        fixture.Writer.Failure = new WorkbookWriteException(
            "La verificación posterior no coincidió con lo que se escribió.");

        await fixture.RunAsync();

        using AppDbContext context = fixture.Context();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        List<PhaseExecution> phases = await context.PhaseExecutions
            .Where(phase => phase.BatchExecutionId == execution.Id)
            .ToListAsync();

        PhaseExecution reading = Assert.Single(phases, phase => phase.Phase == 1);
        PhaseExecution completing = Assert.Single(phases, phase => phase.Phase == 2);

        Assert.Equal(PhaseStatus.COMPLETADA, reading.Status);
        Assert.NotNull(reading.StartedAtUtc);
        Assert.NotNull(reading.FinishedAtUtc);
        Assert.True(reading.FinishedAtUtc >= reading.StartedAtUtc);

        Assert.Equal(PhaseStatus.FALLIDA, completing.Status);
        Assert.NotNull(completing.StartedAtUtc);
        Assert.NotNull(completing.FinishedAtUtc);
        Assert.True(completing.FinishedAtUtc >= completing.StartedAtUtc);
        Assert.Equal("ESCRITURA_RECHAZADA", completing.LastErrorCode);
        Assert.Contains("no coincidió", completing.LastErrorMessage!, StringComparison.Ordinal);
        Assert.Equal(0, completing.ProcessedCount);

        // Fase 3 a fase 5 no se corrieron: siguen pendientes y sin horas de fin.
        Assert.All(
            phases.Where(phase => phase.Phase > 2),
            phase => Assert.Equal(PhaseStatus.PENDIENTE, phase.Status));

        Batch batch = await context.Batches.SingleAsync();

        Assert.NotEqual(BatchStatus.COMPLETADO, batch.Status);
        Assert.NotEqual(BatchStatus.CANCELADO, batch.Status);
        Assert.NotEqual(BatchStatus.COMPLETADO, execution.Status);
        Assert.Null(execution.FinishedAtUtc);
    }

    /// <summary>
    /// Con la corrida completa la fase 1 llega a sus cinco partes y la fase 2 a sus ocho; al terminar, S91
    /// conserva el avance logrado en los anillos y contadores mientras la base conserva las dos fases completadas.
    /// </summary>
    [Fact]
    public async Task A_full_run_closes_the_two_phases_in_the_database_and_keeps_the_progress_achieved()
    {
        using RunBatchFixture fixture = new();

        int readingClosed = 0;
        int phaseOneTotal = 0;
        SubprocessState? phaseOneRecords = null;
        SubprocessState? phaseTwoRecords = null;

        fixture.Writer.WhileWriting = () =>
        {
            RunProgress live = fixture.Execution.RunProgress;

            readingClosed = live.For(1).ClosedCount;
            phaseOneTotal = live.For(1).Total;
            phaseOneRecords = live.For(1).StateOf(PhaseSubprocess.Phase1RecordsBatch);
            phaseTwoRecords = live.For(2).StateOf(PhaseSubprocess.Phase2RecordsBatch);
        };

        await fixture.RunAsync();

        Assert.Equal(5, readingClosed);
        Assert.Equal(5, phaseOneTotal);
        Assert.Equal(SubprocessState.Closed, phaseOneRecords);
        Assert.Equal(SubprocessState.Pending, phaseTwoRecords);

        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(25, progress.Total);
        Assert.Equal(5, progress.For(1).ClosedCount);
        Assert.Equal(8, progress.For(2).ClosedCount);
        Assert.Equal(5, progress.For(3).ClosedCount);
        Assert.Equal(5, progress.For(3).OmittedCount);
        Assert.Equal(18, progress.ClosedCount);
        Assert.Equal(72, progress.Percent);
        Assert.Contains(3, progress.OmittedPhases);

        using AppDbContext context = fixture.Context();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        List<PhaseExecution> phases = await context.PhaseExecutions
            .Where(row => row.BatchExecutionId == execution.Id)
            .ToListAsync();

        Assert.Equal(PhaseStatus.COMPLETADA, phases.Single(row => row.Phase == 1).Status);
        Assert.Equal(PhaseStatus.COMPLETADA, phases.Single(row => row.Phase == 2).Status);
        Assert.Equal(PhaseStatus.CANCELADA, phases.Single(row => row.Phase == 3).Status);
    }

    /// <summary>La pantalla muestra el lote activo y su identificador mientras la corrida está en curso.</summary>
    [Fact]
    public async Task The_screen_shows_the_batch_code_while_the_run_is_in_progress()
    {
        using RunBatchFixture fixture = new();

        bool hasBatch = false;
        bool showsEmptyState = true;
        string codeInProgress = string.Empty;

        fixture.Dialog.WhileConfirming = () =>
        {
            hasBatch = fixture.Execution.HasBatch;
            showsEmptyState = fixture.Execution.ShowsEmptyState;
            codeInProgress = fixture.Execution.BatchCode;
        };

        await fixture.RunAsync();

        string storedCode;

        using (AppDbContext context = fixture.Context())
        {
            storedCode = (await context.Batches.SingleAsync()).Code;
        }

        Assert.True(hasBatch);
        Assert.False(showsEmptyState);
        Assert.Equal(storedCode, codeInProgress);

        // Al terminar, el lote y su código siguen a la vista.
        Assert.True(fixture.Execution.HasBatch);
        Assert.Equal(storedCode, fixture.Execution.BatchCode);
        Assert.False(fixture.Execution.ShowsEmptyState);
    }
}

/// <summary>
/// Corrida real de las fases 1 y 2 sobre una base temporal: el lote, las huellas y las horas se guardan de
/// verdad. Los dos libros y la confirmación son dobles, y los dos archivos de entrada existen en una carpeta
/// temporal para que la huella se calcule sobre contenido real.
/// </summary>
internal sealed class RunBatchFixture : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly TempDirectory _folder = new();
    private readonly TestDatabase _database = new();
    private bool _seeded;

    internal RunBatchFixture()
    {
        _database.Migrate();

        BasePath = Path.Combine(_folder.Path, "BASE ASEGURADOS 2026.xlsx");
        PlanillaPath = Path.Combine(_folder.Path, RunBatchConfirmation.PlanillaFileName);

        File.WriteAllBytes(BasePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
        File.WriteAllBytes(PlanillaPath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x01]);

        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelBatches();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(_database.Factory);

        _provider = services.BuildServiceProvider();

        Store = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);

        Execution = new ExecutionViewModel(
            Gate,
            stateQuery: null,
            resumeService: null,
            configurationStore: Store,
            workbookReader: Reader,
            fillCalculator: Calculator,
            workbookWriter: Writer,
            confirmationDialog: Dialog,
            batchService: _provider.GetRequiredService<IBatchService>(),
            fingerprintService: _provider.GetRequiredService<IInputFingerprintService>(),
            phaseExecutionService: _provider.GetRequiredService<IPhaseExecutionService>());
    }

    internal string BasePath { get; }

    internal string PlanillaPath { get; }

    internal ConfigurationReadinessGate Gate { get; } = new();

    internal FakeWorkbookReader Reader { get; } = new();

    internal FakeFillCalculator Calculator { get; } = new();

    internal FakeWorkbookWriter Writer { get; } = new();

    internal RunBatchConfirmation Dialog { get; } = new();

    internal AppConfigurationStore Store { get; }

    internal ExecutionViewModel Execution { get; }

    internal async Task RunAsync()
    {
        await SeedAsync();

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

    /// <summary>Contexto nuevo: lo que se lee viene de la base, no de la memoria de la corrida.</summary>
    internal AppDbContext Context() => _database.CreateContext();

    public void Dispose()
    {
        Execution.Dispose();
        _provider.Dispose();
        _database.Dispose();
        _folder.Dispose();
    }

    private async Task SeedAsync()
    {
        if (_seeded)
        {
            return;
        }

        await Store.WriteTextAsync(AppConfigurationKeys.ConsolidadoPath, BasePath);
        await Store.WriteTextAsync(AppConfigurationKeys.PlanillaPath, PlanillaPath);
        await Store.WriteTextAsync(AppConfigurationKeys.ConsolidatedSheet, RunFixture.SheetName);
        await Store.WriteTextAsync(AppConfigurationKeys.PlanillaSheet, RunFixture.SheetName);

        _seeded = true;
    }
}
