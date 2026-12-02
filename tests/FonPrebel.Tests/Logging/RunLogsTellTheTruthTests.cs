using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Presentation;
using Serilog;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// §2.29 (spec 0.26): las bitácoras dicen la verdad. La de ejecución registra el recorrido paso por paso —lo
/// que se leyó, el cruce y sus grupos, la escritura de la PLANILLA y sus celdas, los PDFs, y cada fase cerrada
/// con su resultado— y también lo que hizo el analista: inició, reanudó, canceló o descartó. Lo que no se pudo
/// hacer queda con el archivo o la fila que lo causó, y las excepciones de verdad van a la bitácora de errores
/// con su tipo, su mensaje y su origen.
/// </summary>
/// <remarks>
/// Las pruebas leen los archivos reales del día con el mismo lector que usa la pantalla Logs. La bitácora de la
/// aplicación es global, así que la clase la redirige a su carpeta temporal y vive en la colección sin
/// paralelismo: ninguna línea ajena se cruza con lo que se comprueba.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class RunLogsTellTheTruthTests : IDisposable
{
    private const string PlanillaFileName = "PLANILLA DE COBROS 2026.xlsx";
    private const string MissingSheetMessage =
        "La hoja \"AGOSTO\" no existe en la PLANILLA DE COBROS 2026.xlsx. Las hojas del archivo son: SEPTIEMBRE.";

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TempDirectory _logs = new();
    private readonly AppPaths _paths;
    private readonly ILogger _previous;

    public RunLogsTellTheTruthTests()
    {
        _paths = new AppPaths(_logs.Path);
        _previous = Log.Logger;
        Log.Logger = FonPrebelLogging.CreateConfiguration(_paths).CreateLogger();
    }

    public void Dispose()
    {
        Log.CloseAndFlush();
        Log.Logger = _previous;
        _logs.Dispose();
    }

    /// <summary>
    /// §2.29 regla 2: el recorrido de una corrida se lee paso por paso en <c>execution.log</c>, con los
    /// conteos de cada paso y el cierre de cada fase con su resultado.
    /// </summary>
    [Fact]
    public async Task A_run_writes_its_walkthrough_with_counts_into_the_execution_log()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        string[] lines = ReadLines(fixture.Paths.ExecutionLogPath(Today));

        Assert.Contains(lines, line => line.Contains("inició el proceso", StringComparison.Ordinal));

        // Los dos insumos se leen y se nombran, con las filas que trajo cada uno.
        Assert.Contains(
            lines,
            line => line.Contains("BASE", StringComparison.Ordinal)
                    && line.Contains("«AGOSTO»", StringComparison.Ordinal)
                    && line.Contains("fila", StringComparison.Ordinal));
        Assert.Contains(
            lines,
            line => line.Contains("PLANILLA", StringComparison.Ordinal)
                    && line.Contains("«AGOSTO 2026»", StringComparison.Ordinal)
                    && line.Contains("fila", StringComparison.Ordinal));

        // El cruce dice cuántos grupos hay y cuántos quedaron sin tocar.
        Assert.Contains(
            lines,
            line => line.Contains("cruce", StringComparison.OrdinalIgnoreCase)
                    && line.Contains("2 grupos", StringComparison.Ordinal)
                    && line.Contains("sin tocar: 1", StringComparison.Ordinal));

        // La escritura dice cuántas celdas quedaron escritas y en qué archivo.
        Assert.Contains(
            lines,
            line => line.Contains("PLANILLA escrita", StringComparison.Ordinal)
                    && line.Contains("celdas", StringComparison.Ordinal)
                    && line.Contains(PlanillaFileName, StringComparison.Ordinal));

        // Los PDFs dicen cuántos se generaron y dónde.
        Assert.Contains(
            lines,
            line => line.Contains("PDFs", StringComparison.Ordinal)
                    && line.Contains("1 de 1", StringComparison.Ordinal));

        // Cada fase cierra con su resultado.
        Assert.Contains(
            lines,
            line => line.Contains("Fase 1 cerrada", StringComparison.Ordinal)
                    && line.Contains("COMPLETADA", StringComparison.Ordinal));
        Assert.Contains(
            lines,
            line => line.Contains("Fase 2 cerrada", StringComparison.Ordinal)
                    && line.Contains("COMPLETADA", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Fase 3 cerrada", StringComparison.Ordinal));

        // Todas las líneas llevan su fecha y su hora.
        Assert.All(lines, line => Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \| ", line));
    }

    /// <summary>
    /// §2.29 regla 3: el arranque del analista queda registrado con su hora y con el lote que abrió la
    /// corrida, para poder seguir la corrida por su código.
    /// </summary>
    [Fact]
    public async Task The_analyst_start_is_recorded_with_the_batch_code()
    {
        using ExecutionPdfFixture fixture = new();
        string[] lines;

        await fixture.RunAsync();
        string code = fixture.Execution.BatchCode;

        lines = ReadLines(fixture.Paths.ExecutionLogPath(Today));

        Assert.False(string.IsNullOrWhiteSpace(code), "la corrida tiene que haber abierto su lote.");
        Assert.Contains(
            lines,
            line => line.Contains("inició el proceso", StringComparison.Ordinal)
                    && line.Contains(code, StringComparison.Ordinal));
    }

    /// <summary>§2.29 regla 3: «el usuario reanudó el proceso» queda escrito con la hora y el código del lote.</summary>
    [Fact]
    public async Task The_analyst_resume_is_recorded_with_the_batch_code()
    {
        using RunFixture fixture = new(stateQuery: new ResumableOnlyQuery(), resumeService: new FakeResumeService());

        await fixture.Execution.ResumeCommand.ExecuteAsync(null);

        string[] lines = ReadLines(_paths.ExecutionLogPath(Today));

        Assert.Contains(
            lines,
            line => line.Contains("reanudó el proceso", StringComparison.Ordinal)
                    && line.Contains("2026-11-001", StringComparison.Ordinal));
    }

    /// <summary>§2.29 regla 3: la cancelación del analista queda escrita con el código del lote que se descarta.</summary>
    [Fact]
    public async Task The_analyst_cancel_is_recorded_with_the_batch_code()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        string code = fixture.Execution.BatchCode;
        string[] lines = ReadLines(_paths.ExecutionLogPath(Today));

        Assert.False(string.IsNullOrWhiteSpace(code), "la corrida tiene que haber abierto su lote.");
        Assert.Contains(
            lines,
            line => line.Contains("canceló la corrida", StringComparison.Ordinal)
                    && line.Contains(code, StringComparison.Ordinal));
    }

    /// <summary>
    /// §2.29 regla 4: un archivo tomado por otro programa no se queda en un aviso de pantalla. La línea nombra
    /// el archivo y dice qué hacer, para que el analista lo encuentre al día siguiente en la bitácora.
    /// </summary>
    [Fact]
    public async Task A_file_locked_by_another_program_leaves_a_log_line_naming_the_file()
    {
        using TempDirectory files = new();
        string planilla = Path.Combine(files.Path, PlanillaFileName);

        File.WriteAllBytes(planilla, [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00]);

        using RunFixture fixture = new();
        fixture.Store[AppConfigurationKeys.PlanillaPath] = planilla;
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        using (FileStream held = new(planilla, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await fixture.Execution.StartCommand.ExecuteAsync(null);
        }

        string[] lines = ReadLines(_paths.ExecutionLogPath(Today));

        Assert.Contains(
            lines,
            line => line.Contains(PlanillaFileName, StringComparison.Ordinal)
                    && line.Contains("abierta en otro programa", StringComparison.Ordinal));
        Assert.Contains(
            lines,
            line => line.Contains(PlanillaFileName, StringComparison.Ordinal)
                    && line.Contains("no se escribió nada", StringComparison.Ordinal));
    }

    /// <summary>
    /// §2.29 regla 5: la bitácora de errores recibe la excepción de verdad, con su tipo, su mensaje y dónde
    /// ocurrió, y nombra la hoja que no apareció.
    /// </summary>
    [Fact]
    public async Task An_exception_lands_in_the_errors_log_with_its_type_and_its_origin()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Reader.Failure = new WorkbookReadException(MissingSheetMessage);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string[] errors = ReadLines(_paths.ErrorLogPath(Today));

        Assert.Contains(errors, line => line.Contains("| ERROR |", StringComparison.Ordinal));
        Assert.Contains(errors, line => line.Contains("WorkbookReadException", StringComparison.Ordinal));
        Assert.Contains(errors, line => line.Contains(MissingSheetMessage, StringComparison.Ordinal));

        // Dónde ocurrió: la traza del método que leyó el libro.
        Assert.Contains(
            errors,
            line => line.Contains("ReadSheet", StringComparison.Ordinal)
                    || line.Contains("ReadInputSheetAsync", StringComparison.Ordinal));
    }

    /// <summary>
    /// §2.29 reglas 4 y 6: un valor distinto entre la BASE y la PLANILLA deja el grupo sin tocar y sus dos
    /// importes en la bitácora de incongruencias, con el formato de dinero que lee el analista. Antes ese
    /// detalle sólo estaba en la pantalla y se va con ella.
    /// </summary>
    [Fact]
    public async Task A_conflict_lands_in_the_inconsistency_log_with_its_two_amounts()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [new PlanillaFillSkip(32, "La PLANILLA ya trae escrito otro valor en este grupo")],
            [new PlanillaFillConflict(32, "CUOTA MENSUAL", "486992", "48699.203")],
            [])
        {
            Groups = 2,
            UntouchedGroups =
                [new PlanillaFillUntouchedGroup(32, "8266638", "900001168884", 1, "La PLANILLA ya trae escrito otro valor en este grupo")],
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string[] inconsistencies = ReadLines(_paths.InconsistencyLogPath(Today));

        Assert.Contains(
            inconsistencies,
            line => line.Contains("fila 32", StringComparison.Ordinal)
                    && line.Contains("CUOTA MENSUAL", StringComparison.Ordinal)
                    && line.Contains(
                        "la PLANILLA dice 486.992,00 y la BASE dice 48.699,20",
                        StringComparison.Ordinal));
    }

    /// <summary>
    /// §2.29 reglas 4 y 6: una fila que no se pudo procesar deja su motivo en la bitácora que corresponde, con
    /// el número de fila, para que no se descarte en silencio.
    /// </summary>
    [Fact]
    public async Task A_row_that_could_not_be_processed_leaves_its_reason_in_the_inconsistency_log()
    {
        const string reason =
            "No se encontró esta fila en la hoja «AGOSTO» de la BASE (cédula 32542512, póliza 81000602371)";

        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [new PlanillaFillSkip(4, reason)],
            [],
            [])
        {
            Groups = 3,
            UntouchedGroups = [new PlanillaFillUntouchedGroup(4, "32542512", "81000602371", 1, reason)],
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string[] inconsistencies = ReadLines(_paths.InconsistencyLogPath(Today));

        Assert.Contains(
            inconsistencies,
            line => line.Contains("fila 4", StringComparison.Ordinal)
                    && line.Contains("no se completó", StringComparison.Ordinal)
                    && line.Contains("cédula 32542512", StringComparison.Ordinal));

        // Y la misma línea queda en la bitácora del día, en el orden de la corrida.
        string[] execution = ReadLines(_paths.ExecutionLogPath(Today));

        Assert.Contains(
            execution,
            line => line.Contains("fila 4", StringComparison.Ordinal)
                    && line.Contains("cédula 32542512", StringComparison.Ordinal));
    }

    /// <summary>Las líneas del archivo con el mismo lector que usa la pantalla Logs (S17).</summary>
    private static string[] ReadLines(string path) => [.. LogFileReader.ReadLastLines(path, 200)];

    /// <summary>Estado persistido con un lote reanudable y nada en ejecución.</summary>
    private sealed class ResumableOnlyQuery : IBatchStateQuery
    {
        public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(null);

        public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(null);

        public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchSummary>>([]);

        public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<RecoverableExecution?>(
                new RecoverableExecution(1, 1, "2026-11-001", 1, BatchStatus.LISTO_PARA_REANUDAR));

        public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
            int executionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PlanillaRestorePoint?>(null);
    }

    /// <summary>Servicio de recuperación que valida el lote reanudable.</summary>
    private sealed class FakeResumeService : IBatchResumeService
    {
        public Task<BatchResumeValidationResult> ValidateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new BatchResumeValidationResult(
                BatchOutcome.Succeeded,
                1,
                "2026-11-001",
                1,
                BatchStatus.LISTO_PARA_REANUDAR,
                null,
                []));
    }
}
