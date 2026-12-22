using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S155: corrida real de las fases 1 y 2 sobre una base SQLite temporal, con la consulta de estado y la
/// detección de corrida interrumpida registradas de verdad. El lector, la calculadora y el escritor son dobles
/// para poder fallar la fase 2 a pedido y observar lo que la pantalla relee al terminar.
/// </summary>
internal sealed class S155ReloadFixture : IDisposable
{
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";

    private readonly ServiceProvider _provider;
    private readonly TempDirectory _folder = new();
    private readonly TestDatabase _database = new();

    internal S155ReloadFixture()
    {
        _database.Migrate();

        BasePath = Path.Combine(_folder.Path, BaseFileName);
        PlanillaPath = Path.Combine(_folder.Path, PlanillaFileName);
        LocalFolder = Path.Combine(_folder.Path, "local");

        File.WriteAllBytes(BasePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
        File.WriteAllBytes(PlanillaPath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x01]);

        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelBatches();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(_database.Factory);

        _provider = services.BuildServiceProvider();

        State = _provider.GetRequiredService<IBatchStateQuery>();
        Batches = _provider.GetRequiredService<IBatchService>();

        Store[AppConfigurationKeys.ConsolidadoPath] = BasePath;
        Store[AppConfigurationKeys.PlanillaPath] = PlanillaPath;
        Store[AppConfigurationKeys.ConsolidatedSheet] = RunFixture.SheetName;
        Store[AppConfigurationKeys.PlanillaSheet] = RunFixture.SheetName;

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
            fingerprintService: _provider.GetRequiredService<IInputFingerprintService>(),
            phaseExecutionService: _provider.GetRequiredService<IPhaseExecutionService>(),
            interruptedExecutionService: _provider.GetRequiredService<IInterruptedExecutionService>(),
            discardService: _provider.GetRequiredService<IBatchDiscardService>(),
            paths: new AppPaths(LocalFolder));
    }

    internal string BasePath { get; }

    internal string PlanillaPath { get; }

    internal string LocalFolder { get; }

    internal ConfigurationReadinessGate Gate { get; } = new();

    internal FakeRunConfigurationStore Store { get; } = new();

    internal FakeWorkbookReader Reader { get; } = new();

    internal FakeFillCalculator Calculator { get; } = new();

    internal FakeWorkbookWriter Writer { get; } = new();

    internal CancelDialog Dialog { get; } = new();

    internal IBatchStateQuery State { get; }

    internal IBatchService Batches { get; }

    internal ExecutionViewModel Execution { get; }

    internal async Task RunAsync()
    {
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

    internal async Task<int> CountBatchesAsync()
    {
        using AppDbContext context = Context();

        return await context.Batches.CountAsync();
    }

    internal async Task<(int BatchId, int ExecutionId, string Code)> SingleExecutionAsync()
    {
        using AppDbContext context = Context();
        Batch batch = await context.Batches.Include(item => item.Executions).SingleAsync();
        BatchExecution execution = batch.Executions.Single();

        return (batch.Id, execution.Id, batch.Code);
    }

    internal async Task CloseExecutionAsCancelledAsync(int executionId)
    {
        BatchOperationResult closed = await Batches
            .CloseExecutionAsync(executionId, BatchStatus.CANCELADO_POR_ANALISTA);

        Assert.True(closed.Succeeded, $"La ejecución debe cerrarse como cancelada: {closed.Outcome} {closed.Detail}");
    }

    internal AppDbContext Context() => _database.CreateContext();

    public void Dispose()
    {
        Execution.Dispose();
        _provider.Dispose();
        _database.Dispose();
        _folder.Dispose();
    }
}
