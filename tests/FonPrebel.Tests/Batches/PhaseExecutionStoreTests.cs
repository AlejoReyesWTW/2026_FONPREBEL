using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Tests.Batches;

/// <summary>
/// A77 (F1-5 y F2-9, §2.24.5 y §3): cada fase deja en su fila la hora de inicio, la de fin, su estado y el
/// motivo cuando falla. La prueba lee con un contexto nuevo, así que lo que encuentra no puede venir de la
/// memoria del proceso.
/// </summary>
public sealed class PhaseExecutionStoreTests
{
    [Fact]
    public async Task Start_and_close_leave_the_phase_hours_in_the_database()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();

        BatchOperationResult started = await fixture.Store.StartAsync(executionId, 1, 5);
        BatchOperationResult closed = await fixture.Store.CloseAsync(
            executionId,
            1,
            PhaseStatus.COMPLETADA,
            5,
            5,
            errorCode: null,
            errorMessage: null);

        Assert.True(started.Succeeded);
        Assert.True(closed.Succeeded);

        using AppDbContext context = fixture.Database.CreateContext();
        PhaseExecution row = await SinglePhaseAsync(context, executionId, 1);

        Assert.Equal(PhaseStatus.COMPLETADA, row.Status);
        Assert.NotNull(row.StartedAtUtc);
        Assert.NotNull(row.FinishedAtUtc);
        Assert.True(row.FinishedAtUtc >= row.StartedAtUtc);
        Assert.Equal(5, row.ProcessedCount);
        Assert.Equal(5, row.TotalCount);
        Assert.Null(row.LastErrorCode);
        Assert.Null(row.LastErrorMessage);

        // Las otras cuatro fases de la ejecución siguen pendientes: cerrar una no toca el resto.
        Assert.Equal(
            4,
            await context.PhaseExecutions.CountAsync(
                phase => phase.BatchExecutionId == executionId && phase.Status == PhaseStatus.PENDIENTE));
    }

    [Fact]
    public async Task Closing_twice_leaves_one_row_with_the_same_hours()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();

        await fixture.Store.StartAsync(executionId, 1, 5);
        await fixture.Store.CloseAsync(executionId, 1, PhaseStatus.COMPLETADA, 5, 5, null, null);

        DateTime? firstFinished;

        using (AppDbContext first = fixture.Database.CreateContext())
        {
            firstFinished = (await SinglePhaseAsync(first, executionId, 1)).FinishedAtUtc;
        }

        // El reintento de un cierre no vuelve a cerrar ni mueve las horas.
        BatchOperationResult again = await fixture.Store.CloseAsync(
            executionId,
            1,
            PhaseStatus.COMPLETADA,
            9,
            9,
            null,
            null);

        Assert.True(again.Succeeded);

        using AppDbContext context = fixture.Database.CreateContext();

        Assert.Equal(
            1,
            await context.PhaseExecutions.CountAsync(
                phase => phase.BatchExecutionId == executionId && phase.Phase == 1));

        PhaseExecution row = await SinglePhaseAsync(context, executionId, 1);

        Assert.Equal(PhaseStatus.COMPLETADA, row.Status);
        Assert.Equal(firstFinished, row.FinishedAtUtc);
        Assert.Equal(5, row.ProcessedCount);
        Assert.Equal(5, row.TotalCount);
    }

    [Fact]
    public async Task A_failure_stays_a_failure_even_if_the_phase_is_closed_again_as_completed()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();

        await fixture.Store.StartAsync(executionId, 2, 3);
        await fixture.Store.CloseAsync(
            executionId,
            2,
            PhaseStatus.FALLIDA,
            0,
            3,
            "ESCRITURA_RECHAZADA",
            "La escritura no coincidió con lo calculado.");

        BatchOperationResult retry = await fixture.Store.CloseAsync(
            executionId,
            2,
            PhaseStatus.COMPLETADA,
            3,
            3,
            null,
            null);

        Assert.True(retry.Succeeded);

        using AppDbContext context = fixture.Database.CreateContext();
        PhaseExecution row = await SinglePhaseAsync(context, executionId, 2);

        Assert.Equal(PhaseStatus.FALLIDA, row.Status);
        Assert.Equal("ESCRITURA_RECHAZADA", row.LastErrorCode);
        Assert.Equal("La escritura no coincidió con lo calculado.", row.LastErrorMessage);
        Assert.Equal(0, row.ProcessedCount);
    }

    [Fact]
    public async Task The_failure_reason_is_stored_capped_and_without_the_surplus()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();
        string longReason = new('x', IPhaseExecutionService.MaxErrorLength + 500);

        await fixture.Service.StartAsync(executionId, 1, 5);
        BatchOperationResult closed = await fixture.Service.CloseAsync(
            executionId,
            1,
            PhaseStatus.FALLIDA,
            5,
            5,
            "LECTURA",
            longReason);

        Assert.True(closed.Succeeded);

        using AppDbContext context = fixture.Database.CreateContext();
        PhaseExecution row = await SinglePhaseAsync(context, executionId, 1);

        Assert.Equal(PhaseStatus.FALLIDA, row.Status);
        Assert.Equal("LECTURA", row.LastErrorCode);
        Assert.Equal(IPhaseExecutionService.MaxErrorLength, row.LastErrorMessage!.Length);
    }

    [Fact]
    public async Task Starting_a_phase_leaves_it_in_progress_with_its_total()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();

        BatchOperationResult started = await fixture.Store.StartAsync(executionId, 2, 8);

        Assert.True(started.Succeeded);

        using AppDbContext context = fixture.Database.CreateContext();
        PhaseExecution row = await SinglePhaseAsync(context, executionId, 2);

        Assert.Equal(PhaseStatus.EN_EJECUCION, row.Status);
        Assert.NotNull(row.StartedAtUtc);
        Assert.Null(row.FinishedAtUtc);
        Assert.Equal(8, row.TotalCount);
        Assert.Equal(0, row.ProcessedCount);
    }

    [Fact]
    public async Task An_execution_without_that_phase_is_left_alone()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();

        BatchOperationResult started = await fixture.Store.StartAsync(executionId + 500, 1, 5);
        BatchOperationResult closed = await fixture.Store.CloseAsync(
            executionId,
            9,
            PhaseStatus.COMPLETADA,
            5,
            5,
            null,
            null);

        Assert.Equal(BatchOutcome.ExecutionNotFound, started.Outcome);
        Assert.Equal(BatchOutcome.ExecutionNotFound, closed.Outcome);

        using AppDbContext context = fixture.Database.CreateContext();

        Assert.Equal(
            5,
            await context.PhaseExecutions.CountAsync(phase => phase.BatchExecutionId == executionId));
    }

    [Fact]
    public async Task A_phase_out_of_the_five_is_rejected()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();

        BatchOperationResult started = await fixture.Service.StartAsync(executionId, 6, 5);
        BatchOperationResult closed = await fixture.Service.CloseAsync(
            executionId,
            0,
            PhaseStatus.COMPLETADA,
            5,
            5,
            null,
            null);

        Assert.Equal(BatchOutcome.InvalidData, started.Outcome);
        Assert.Equal(BatchOutcome.InvalidData, closed.Outcome);
    }

    [Fact]
    public async Task A_failure_needs_its_reason_code_and_a_closing_status()
    {
        using PhaseFixture fixture = new();
        int executionId = await fixture.NewExecutionAsync();

        BatchOperationResult withoutCode = await fixture.Service.CloseAsync(
            executionId,
            1,
            PhaseStatus.FALLIDA,
            0,
            5,
            "   ",
            "falló la lectura");

        BatchOperationResult notClosing = await fixture.Service.CloseAsync(
            executionId,
            1,
            PhaseStatus.EN_EJECUCION,
            0,
            5,
            null,
            null);

        Assert.Equal(BatchOutcome.InvalidData, withoutCode.Outcome);
        Assert.Equal(BatchOutcome.InvalidData, notClosing.Outcome);

        using AppDbContext context = fixture.Database.CreateContext();

        Assert.Equal(PhaseStatus.PENDIENTE, (await SinglePhaseAsync(context, executionId, 1)).Status);
    }

    private static Task<PhaseExecution> SinglePhaseAsync(AppDbContext context, int executionId, int phase) =>
        context.PhaseExecutions.SingleAsync(
            row => row.BatchExecutionId == executionId && row.Phase == phase);
}

/// <summary>
/// Base temporal migrada y los servicios de lotes registrados como en la aplicación, para crear una ejecución
/// real con sus cinco fases antes de tocar las horas.
/// </summary>
internal sealed class PhaseFixture : IDisposable
{
    private readonly ServiceProvider _provider;

    internal PhaseFixture()
    {
        Database = new TestDatabase();
        Database.Migrate();

        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelBatches();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(Database.Factory);

        _provider = services.BuildServiceProvider();

        Batches = _provider.GetRequiredService<IBatchService>();
        Store = _provider.GetRequiredService<IPhaseExecutionStore>();
        Service = _provider.GetRequiredService<IPhaseExecutionService>();
    }

    internal TestDatabase Database { get; }

    internal IBatchService Batches { get; }

    internal IPhaseExecutionStore Store { get; }

    internal IPhaseExecutionService Service { get; }

    /// <summary>Lote con su ejecución 1 y las cinco fases en <c>PENDIENTE</c>.</summary>
    internal async Task<int> NewExecutionAsync()
    {
        BatchOperationResult<BatchCreated> created = await Batches.CreateAsync(
            new BatchCreationRequest(2026, 11, "analista"));

        Assert.True(created.Succeeded);

        return created.Value!.ExecutionId;
    }

    public void Dispose()
    {
        _provider.Dispose();
        Database.Dispose();
    }
}
