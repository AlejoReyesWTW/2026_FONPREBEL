using FonPrebel.Infrastructure.Logging;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// §2.29 (spec 0.29, regla 3): todos los pasos de la corrida quedan en <c>execution.log</c>, en orden y con su
/// hora. Una corrida se tiene que poder seguir de principio a fin leyendo ese archivo, sin saltos ni pasos que
/// falten y sin un cierre de fase antes del paso que lo produjo.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class RunTraceOrderTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task A_run_can_be_followed_from_start_to_finish_in_the_execution_log()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        string[] lines = [.. LogFileReader.ReadLastLines(fixture.Paths.ExecutionLogPath(Today), 300)];

        string[] walkthrough =
        [
            "inició el proceso",
            "BASE leída",
            "PLANILLA leída",
            "abierto con las dos huellas",
            "cruce:",
            "PLANILLA escrita",
            "Fase 2 cerrada",
            "PDFs generados",
            "Fase 3 cerrada",
        ];

        int previous = -1;

        foreach (string step in walkthrough)
        {
            int index = Array.FindIndex(lines, line => line.Contains(step, StringComparison.Ordinal));

            Assert.True(index >= 0, $"Falta el paso «{step}» en execution.log.\n{string.Join(Environment.NewLine, lines)}");
            Assert.True(
                index > previous,
                $"El paso «{step}» aparece fuera de orden en execution.log.\n{string.Join(Environment.NewLine, lines)}");

            previous = index;
        }

        // Todos los pasos llevan fecha y hora, para poder seguir la corrida en el tiempo.
        Assert.All(
            lines.Where(line => walkthrough.Any(step => line.Contains(step, StringComparison.Ordinal))),
            line => Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \| ", line));
    }
}
