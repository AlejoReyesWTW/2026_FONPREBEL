using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Dobles de la pantalla Ejecución para las pruebas de las fases 1 y 2: la configuración en memoria, el
/// lector y el escritor de libros —que cuentan las llamadas y pueden fallar a pedido—, la calculadora del
/// plan y la confirmación modal. Ningún libro real se abre ni se escribe.
/// </summary>
internal sealed class RunFixture : IDisposable
{
    /// <summary>Ruta ficticia de la BASE: no existe ningún archivo.</summary>
    internal const string BasePath = @"C:\datos\BASE ASEGURADOS 2026.xlsx";

    /// <summary>Ruta ficticia de la PLANILLA: no existe ningún archivo.</summary>
    internal const string PlanillaPath = @"C:\datos\PLANILLA DE COBROS 2026.xlsx";

    /// <summary>Hoja configurada de los dos libros.</summary>
    internal const string SheetName = "AGOSTO";

    internal RunFixture(IBatchStateQuery? stateQuery = null, IBatchResumeService? resumeService = null)
    {
        Store[AppConfigurationKeys.ConsolidadoPath] = BasePath;
        Store[AppConfigurationKeys.PlanillaPath] = PlanillaPath;
        Store[AppConfigurationKeys.ConsolidatedSheet] = SheetName;
        Store[AppConfigurationKeys.PlanillaSheet] = SheetName;

        Execution = new ExecutionViewModel(
            Gate,
            stateQuery: stateQuery,
            resumeService: resumeService,
            configurationStore: Store,
            workbookReader: Reader,
            fillCalculator: Calculator,
            workbookWriter: Writer,
            confirmationDialog: Dialog);
    }

    internal ConfigurationReadinessGate Gate { get; } = new();

    internal FakeRunConfigurationStore Store { get; } = new();

    internal FakeWorkbookReader Reader { get; } = new();

    internal FakeFillCalculator Calculator { get; } = new();

    internal FakeWorkbookWriter Writer { get; } = new();

    internal FakeConfirmationDialog Dialog { get; } = new();

    internal ExecutionViewModel Execution { get; }

    public void Dispose() => Execution.Dispose();
}

/// <summary>Parámetros de configuración en memoria: ni base ni archivos.</summary>
internal sealed class FakeRunConfigurationStore : IAppConfigurationStore
{
    private readonly Dictionary<string, string> _values = [];

    internal string this[string key]
    {
        set => _values[key] = value;
    }

    public Task<ConfigurationReadResult<string>> ReadTextAsync(
        string key,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            ConfigurationReadResult<string>.Ok(_values.TryGetValue(key, out string? value) ? value : null));

    public Task<ConfigurationIntResult> ReadIntAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationIntResult.Failed(ConfigurationStoreOutcome.KeyNotRegistered));

    public Task<ConfigurationBoolResult> ReadBoolAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationBoolResult.Failed(ConfigurationStoreOutcome.KeyNotRegistered));

    public Task<ConfigurationDurationResult> ReadDurationAsync(
        string key,
        ConfigurationTimeUnit unit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationDurationResult.Failed(ConfigurationStoreOutcome.KeyNotRegistered));

    public Task<ConfigurationWriteResult> WriteTextAsync(
        string key,
        string? value,
        CancellationToken cancellationToken = default)
    {
        _values[key] = value ?? string.Empty;

        return Task.FromResult(ConfigurationWriteResult.Success);
    }

    public Task<ConfigurationWriteResult> WriteIntAsync(
        string key,
        int? value,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.KeyNotRegistered));

    public Task<ConfigurationWriteResult> WriteBoolAsync(
        string key,
        bool? value,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.KeyNotRegistered));

    public Task<ConfigurationWriteResult> WriteDurationAsync(
        string key,
        TimeSpan? value,
        ConfigurationTimeUnit unit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.KeyNotRegistered));

    public Task<ConfigurationWriteResult> EnsureDefaultsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationWriteResult.Success);
}

/// <summary>Lector de libros que cuenta las lecturas y puede fallar a pedido.</summary>
internal sealed class FakeWorkbookReader : IWorkbookReader
{
    internal int ReadCalls { get; private set; }

    internal int BaseRows { get; set; } = 3;

    internal int PlanillaRows { get; set; } = 2;

    internal WorkbookReadException? Failure { get; set; }

    /// <summary>Se ejecuta dentro de la lectura, para observar el estado de la pantalla mientras trabaja.</summary>
    internal Action? WhileReading { get; set; }

    internal List<(string Path, string Sheet)> RequestedSheets { get; } = [];

    public IReadOnlyList<string> ListSheets(string path) => [RunFixture.SheetName];

    public WorkbookSheet ReadSheet(string path, string sheetName)
    {
        ReadCalls++;
        RequestedSheets.Add((path, sheetName));
        WhileReading?.Invoke();

        if (Failure is not null)
        {
            throw Failure;
        }

        int rows = path == RunFixture.PlanillaPath ? PlanillaRows : BaseRows;

        return new WorkbookSheet(
            sheetName,
            [],
            Enumerable
                .Range(0, rows)
                .Select(index => new WorkbookRow(index + 2, new Dictionary<string, string>()))
                .ToArray());
    }
}

/// <summary>Calculadora que devuelve el plan que fija la prueba.</summary>
internal sealed class FakeFillCalculator : IPlanillaFillCalculator
{
    internal int BuildCalls { get; private set; }

    internal PlanillaFillPlan Plan { get; set; } = new([], [], [], [], [], []);

    /// <summary>Falla a pedido, para cubrir un error que no se esperaba.</summary>
    internal Exception? Failure { get; set; }

    public PlanillaFillPlan Build(WorkbookSheet source, WorkbookSheet target)
    {
        BuildCalls++;

        if (Failure is not null)
        {
            throw Failure;
        }

        return Plan;
    }
}

/// <summary>Escritor que cuenta las escrituras y recuerda la ruta en la que escribió.</summary>
internal sealed class FakeWorkbookWriter : IWorkbookWriter
{
    internal int ApplyCalls { get; private set; }

    internal string? LastPath { get; private set; }

    /// <summary>Carpeta del lote que recibió el escritor para dejar el respaldo verificado (S143).</summary>
    internal string? LastBackupFolder { get; private set; }

    /// <summary>Falla a pedido: cubre el rechazo del escritor y el respaldo que no se pudo crear.</summary>
    internal WorkbookWriteException? Failure { get; set; }

    /// <summary>Se ejecuta dentro de la escritura, para observar el estado de la pantalla mientras escribe.</summary>
    internal Action? WhileWriting { get; set; }

    public WorkbookWriteResult Apply(
        string path,
        WorkbookSheet target,
        PlanillaFillPlan plan,
        string backupFolder)
    {
        ApplyCalls++;
        LastPath = path;
        LastBackupFolder = backupFolder;
        WhileWriting?.Invoke();

        if (Failure is not null)
        {
            throw Failure;
        }

        return new WorkbookWriteResult(plan.Values.Count, plan.Totals.Count, plan.Merges.Count, []);
    }
}
