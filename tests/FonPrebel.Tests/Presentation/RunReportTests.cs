using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S54 (A64) y §2.29 reglas 4 y 6: el detalle de la corrida se lee como lo lee un analista. Los importes van con
/// dos decimales y separador de miles —«48.699,20», no «48699.203000000001»—, las filas sin completar nombran la
/// BASE y no «el Consolidado 1», y ninguna frase termina con dos puntos seguidos.
/// </summary>
/// <remarks>
/// El formato es sólo de presentación: el plan que se compara y que se escribe no cambia. Las pruebas del cálculo
/// fijan esa parte en <see cref="Excel.PlanillaFillCalculatorTests"/>. Desde la spec 0.26 este detalle ya no vive
/// en una caja de la pantalla Ejecución: va a <c>inconsistencias.log</c> y a <c>ejecucion.log</c> con estas mismas
/// líneas, así que lo que se comprueba acá es el texto que el analista lee en Logs.
/// </remarks>
public sealed class RunReportTests
{
    private const string PlanillaSheet = "AGOSTO 2026";

    private static readonly string[] SourceHeaders =
    [
        "RAMO", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
        "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL",
    ];

    private static readonly string[] TargetHeaders =
    [
        "MES", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
        "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL", "TOTAL MENSUAL POLIZA",
    ];

    /// <summary>
    /// La fila sin completar nombra la BASE y no repite el punto final: la línea lo agrega, así que el motivo no
    /// lo trae. El número de fila, la cédula y la póliza se conservan para que el analista la encuentre.
    /// </summary>
    [Fact]
    public void The_skipped_row_line_names_the_row_the_base_and_does_not_end_with_two_points()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));
        WorkbookSheet target = Target(Row("32542512", "81000602371", "", ""));
        PlanillaFillPlan plan = new PlanillaFillCalculator().Build(source, target);

        string[] lines = [.. InconsistencyLines.From(PlanillaSheet, plan)];

        Assert.Contains(
            lines,
            line => line.Contains(
                "fila 2: no se completó — no se encontró esta fila en la hoja «AGOSTO» de la BASE " +
                "(cédula 32542512, póliza 81000602371).",
                StringComparison.Ordinal));
        Assert.All(lines, line => Assert.DoesNotContain("..", line, StringComparison.Ordinal));
        Assert.All(lines, line => Assert.DoesNotContain("Consolidado", line, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// El valor distinto deja el grupo sin tocar y la línea muestra los dos importes como dinero: dos decimales y
    /// separador de miles (S54).
    /// </summary>
    [Fact]
    public void The_conflict_line_shows_money_with_two_decimals_and_thousands_separator()
    {
        WorkbookSheet source = Source(Row("8266638", "900001168884", "48699.203"));
        WorkbookSheet target = Target(Row("8266638", "900001168884", "486992", ""));
        PlanillaFillPlan plan = new PlanillaFillCalculator().Build(source, target);

        string[] lines = [.. InconsistencyLines.From(PlanillaSheet, plan)];

        Assert.Contains(
            lines,
            line => line.Contains(
                "la PLANILLA dice 486.992,00 y la BASE dice 48.699,20.",
                StringComparison.Ordinal));
    }

    /// <summary>
    /// El valor que el libro guarda con la aritmética de coma flotante de Excel se muestra como dinero —no con
    /// quince decimales— y el conflicto sigue siendo conflicto: el formato no cambia el plan.
    /// </summary>
    [Fact]
    public void The_conflict_line_never_shows_the_raw_float_noise_of_the_book()
    {
        PlanillaFillPlan plan = new(
            [new PlanillaFillValue(50, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [
                new PlanillaFillConflict(32, "CUOTA MENSUAL", "486992", "48699.203000000001"),
                new PlanillaFillConflict(42, "CUOTA MENSUAL", "3304850.1499999994", "275404.17916666664"),
            ],
            []);

        string[] lines = [.. InconsistencyLines.From(PlanillaSheet, plan)];

        Assert.Contains(
            lines,
            line => line.Contains(
                "fila 32 · CUOTA MENSUAL: la PLANILLA dice 486.992,00 y la BASE dice 48.699,20.",
                StringComparison.Ordinal));
        Assert.Contains(
            lines,
            line => line.Contains(
                "fila 42 · CUOTA MENSUAL: la PLANILLA dice 3.304.850,15 y la BASE dice 275.404,18.",
                StringComparison.Ordinal));
        Assert.Equal(2, plan.Conflicts.Count);
    }

    private static WorkbookSheet Source(params Dictionary<string, string>[] rows) =>
        new("AGOSTO", SourceHeaders, Rows(rows));

    private static WorkbookSheet Target(params Dictionary<string, string>[] rows) =>
        new(PlanillaSheet, TargetHeaders, Rows(rows));

    private static List<WorkbookRow> Rows(IReadOnlyList<Dictionary<string, string>> rows)
    {
        List<WorkbookRow> result = [];

        for (int index = 0; index < rows.Count; index++)
        {
            result.Add(new WorkbookRow(index + 2, rows[index]));
        }

        return result;
    }

    private static Dictionary<string, string> Row(string cedula, string poliza, string cuota, string? total = null)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal)
        {
            ["CEDULA ASOCIADO"] = cedula,
            ["# PÓLIZA"] = poliza,
        };

        if (cuota.Length > 0)
        {
            values["CUOTA MENSUAL"] = cuota;
        }

        if (!string.IsNullOrEmpty(total))
        {
            values["TOTAL MENSUAL POLIZA"] = total;
        }

        return values;
    }
}
