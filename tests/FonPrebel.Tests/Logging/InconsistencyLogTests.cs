using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Tests.Presentation;
using Serilog;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// S57 (A67): la tercera bitácora es la que se revisa para decidir qué corregir. Recibe una línea por cada
/// grupo que quedó sin tocar —archivo, hoja, fila, cédula, póliza, cantidad de filas y motivo—, esa misma
/// línea queda en <c>ejecucion.log</c> como aviso para no perder el orden del día, y <c>errores.log</c> sigue
/// reservado a las fallas de la aplicación.
/// </summary>
/// <remarks>
/// La corrida escribe por la bitácora global de la aplicación, así que la prueba la redirige a su carpeta
/// temporal mientras dura y vive en una colección sin paralelismo para no pisar a las demás. Ningún libro real
/// se abre: el lector, la calculadora y el escritor son dobles.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class InconsistencyLogTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    private readonly ILogger _previous;

    public InconsistencyLogTests()
    {
        _paths = new AppPaths(_temp.Path);
        _previous = Log.Logger;
        Log.Logger = FonPrebelLogging.CreateConfiguration(_paths).CreateLogger();
    }

    public void Dispose()
    {
        Log.CloseAndFlush();
        Log.Logger = _previous;
        _temp.Dispose();
    }

    /// <summary>
    /// S57: cada grupo sin tocar llega a <c>inconsistencias.log</c> con su archivo, su hoja, su fila, su cédula,
    /// su póliza, su cantidad de filas y su motivo, en el orden de la PLANILLA, y <c>errores.log</c> no recibe
    /// nada porque la aplicación no falló.
    /// </summary>
    [Fact]
    public async Task A_group_left_untouched_lands_in_inconsistencias_log_and_errors_log_stays_empty()
    {
        using RunFixture fixture = RunWithUntouchedGroups();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string[] inconsistencies = ReadLines(_paths.InconsistencyLogPath(_today));

        // La línea del archivo lleva fecha, hora y nivel delante del texto que lee el analista.
        Assert.Equal(2, inconsistencies.Length);
        Assert.All(inconsistencies, line => Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \| AVISO \| ", line));
        Assert.Equal(
            "PLANILLA «AGOSTO» fila 8 (cédula 15376284, póliza 23148, 2 filas): no se completó — la PLANILLA ya " +
            "trae escrito otro valor en este grupo. Se dejó el bloque sin modificar.",
            MessageOf(inconsistencies[0]));
        Assert.Equal(
            "PLANILLA «AGOSTO» fila 12 (cédula 87654321, póliza 777, 1 fila): no se completó — no se encontró la " +
            "póliza en la BASE «AGOSTO». Se dejó el bloque sin modificar.",
            MessageOf(inconsistencies[1]));

        // La aplicación no falló: la bitácora de fallas del día queda vacía.
        Assert.Empty(ReadLines(_paths.ErrorLogPath(_today)));

        // La bitácora de incongruencias no lleva el resto del recorrido: sólo las incongruencias.
        Assert.DoesNotContain(
            inconsistencies,
            line => line.Contains("PLANILLA completada", StringComparison.Ordinal));
    }

    /// <summary>
    /// S57: las mismas líneas están en <c>ejecucion.log</c> como avisos, en el mismo orden, para que el recorrido
    /// completo se lea de corrido.
    /// </summary>
    [Fact]
    public async Task The_same_inconsistencies_are_warnings_in_execution_log_in_order()
    {
        using RunFixture fixture = RunWithUntouchedGroups();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string[] inconsistencies = ReadLines(_paths.InconsistencyLogPath(_today)).Select(MessageOf).ToArray();
        string[] warnings = ReadLines(_paths.ExecutionLogPath(_today))
            .Where(line => line.Contains("| AVISO |", StringComparison.Ordinal))
            .Select(MessageOf)
            .ToArray();
        int previous = -1;

        foreach (string line in inconsistencies)
        {
            int position = Array.IndexOf(warnings, line);

            Assert.True(position >= 0, $"La incongruencia no está en execution.log como aviso: {line}");
            Assert.True(position > previous, "Las incongruencias deben conservar el orden de la corrida.");
            previous = position;
        }

        Assert.NotEqual(-1, previous);
    }

    /// <summary>La corrida que deja todos los grupos completos no escribe una incongruencia que no existe.</summary>
    [Fact]
    public async Task A_run_with_every_group_complete_leaves_the_inconsistencias_log_empty()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            [])
        {
            Groups = 4,
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Empty(ReadLines(_paths.InconsistencyLogPath(_today)));
    }

    /// <summary>
    /// Las líneas del archivo con el mismo lector que usa la pantalla Logs: la bitácora la tiene abierta la
    /// aplicación, así que se lee compartida y no con una apertura exclusiva.
    /// </summary>
    private static string[] ReadLines(string path) => [.. LogFileReader.ReadLastLines(path, 50)];

    /// <summary>Texto del mensaje: lo que va después de la fecha, la hora y el nivel de la línea.</summary>
    private static string MessageOf(string line)
    {
        int separator = line.IndexOf(" | AVISO | ", StringComparison.Ordinal);

        return separator < 0 ? line : line[(separator + " | AVISO | ".Length)..];
    }

    private static RunFixture RunWithUntouchedGroups()
    {
        RunFixture fixture = new();

        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            [])
        {
            Groups = 5,
            UntouchedGroups =
            [
                new PlanillaFillUntouchedGroup(
                    8,
                    "15376284",
                    "23148",
                    2,
                    "La PLANILLA ya trae escrito otro valor en este grupo"),
                new PlanillaFillUntouchedGroup(
                    12,
                    "87654321",
                    "777",
                    1,
                    "No se encontró la póliza en la BASE «AGOSTO»"),
            ],
        };

        return fixture;
    }
}
