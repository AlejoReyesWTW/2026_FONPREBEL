using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Corrida real de las fases 1 y 2 sobre una base temporal, con la consulta de estado y la reanudación
/// registradas de verdad para poder preguntar si el lote cancelado se ofrece o no.
/// </summary>
internal sealed class CancelRunFixture : IDisposable
{
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";

    /// <summary>Contenido con el que arranca la PLANILLA: después de cancelar tiene que seguir igual.</summary>
    internal static readonly byte[] PlanillaBytes = [0x50, 0x4B, 0x03, 0x04, 0x14, 0x01];

    private readonly ServiceProvider _provider;
    private readonly TempDirectory _folder = new();
    private readonly TestDatabase _database = new();
    private bool _seeded;

    internal CancelRunFixture()
    {
        _database.Migrate();

        BasePath = Path.Combine(_folder.Path, BaseFileName);
        PlanillaPath = Path.Combine(_folder.Path, PlanillaFileName);
        LocalFolder = Path.Combine(_folder.Path, "local");

        File.WriteAllBytes(BasePath, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);
        File.WriteAllBytes(PlanillaPath, PlanillaBytes);

        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelBatches();
        services.AddSingleton<IDbContextFactory<AppDbContext>>(_database.Factory);

        _provider = services.BuildServiceProvider();

        Store = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);

        State = _provider.GetRequiredService<IBatchStateQuery>();
        Batches = _provider.GetRequiredService<IBatchService>();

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
            discardService: _provider.GetRequiredService<IBatchDiscardService>(),
            paths: new AppPaths(LocalFolder));
    }

    internal string BasePath { get; }

    internal string PlanillaPath { get; }

    /// <summary>Carpeta local de la aplicación: el último lugar donde pueden vivir los descartados (§2.28 r12).</summary>
    internal string LocalFolder { get; }

    internal ConfigurationReadinessGate Gate { get; } = new();

    internal FakeWorkbookReader Reader { get; } = new();

    internal FakeFillCalculator Calculator { get; } = new();

    internal FakeWorkbookWriter Writer { get; } = new();

    internal CancelDialog Dialog { get; } = new();

    internal AppConfigurationStore Store { get; }

    internal IBatchStateQuery State { get; }

    internal IBatchService Batches { get; }

    internal ExecutionViewModel Execution { get; }

    /// <summary>Una corrida completa desde el botón, con la configuración mínima ya válida.</summary>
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

    /// <summary>Contexto nuevo: lo que se afirma viene de la base, no de la memoria de la corrida.</summary>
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

/// <summary>
/// Diálogo de prueba de la cancelación: distingue los tres modales de la pantalla —escribir la PLANILLA,
/// cancelar una corrida viva y cancelar una corrida interrumpida— y responde a cada uno lo que fija la prueba. El
/// gancho de cada modal corre una sola vez, para que el modal de cancelar no se vuelva a disparar a sí mismo.
/// </summary>
internal sealed class CancelDialog : IConfirmationDialog
{
    internal bool WriteResponse { get; set; } = true;

    internal bool CancelResponse { get; set; }

    internal bool InterruptedResponse { get; set; }

    internal int WriteRequests { get; private set; }

    internal int CancelRequests { get; private set; }

    internal int InterruptedRequests { get; private set; }

    internal string LastCancelTitle { get; private set; } = string.Empty;

    internal string LastCancelMessage { get; private set; } = string.Empty;

    internal string LastCancelConfirmLabel { get; private set; } = string.Empty;

    internal string LastCancelDeclineLabel { get; private set; } = string.Empty;

    internal string LastInterruptedTitle { get; private set; } = string.Empty;

    internal string LastInterruptedMessage { get; private set; } = string.Empty;

    internal string LastInterruptedConfirmLabel { get; private set; } = string.Empty;

    internal string LastInterruptedDeclineLabel { get; private set; } = string.Empty;

    internal Action? WhileConfirmingWrite { get; set; }

    internal Action? WhileConfirmingCancel { get; set; }

    public bool Confirm(string title, string message)
    {
        if (title == ExecutionNotices.CancelConfirmationTitle)
        {
            CancelRequests++;
            LastCancelTitle = title;
            LastCancelMessage = message;

            Action? cancel = WhileConfirmingCancel;
            WhileConfirmingCancel = null;
            cancel?.Invoke();

            return CancelResponse;
        }

        if (title == InterruptedNotices.CancelConfirmationTitle)
        {
            InterruptedRequests++;
            LastInterruptedTitle = title;
            LastInterruptedMessage = message;

            return InterruptedResponse;
        }

        WriteRequests++;

        Action? write = WhileConfirmingWrite;
        WhileConfirmingWrite = null;
        write?.Invoke();

        return WriteResponse;
    }

    public bool Confirm(string title, string message, string confirmLabel, string declineLabel)
    {
        if (title == ExecutionNotices.CancelConfirmationTitle)
        {
            CancelRequests++;
            LastCancelTitle = title;
            LastCancelMessage = message;
            LastCancelConfirmLabel = confirmLabel;
            LastCancelDeclineLabel = declineLabel;

            Action? cancel = WhileConfirmingCancel;
            WhileConfirmingCancel = null;
            cancel?.Invoke();

            return CancelResponse;
        }

        if (title == InterruptedNotices.CancelConfirmationTitle)
        {
            InterruptedRequests++;
            LastInterruptedTitle = title;
            LastInterruptedMessage = message;
            LastInterruptedConfirmLabel = confirmLabel;
            LastInterruptedDeclineLabel = declineLabel;

            return InterruptedResponse;
        }

        return Confirm(title, message);
    }

    public void Acknowledge(string title, string message)
    {
    }
}
