using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S54 (A64): el informe de la corrida se lee como lo lee un analista. Los importes van con dos decimales y
/// separador de miles —«48.699,20», no «48699.203000000001»—, las filas sin dato nombran la BASE y no «el
/// Consolidado 1», y ninguna frase termina con dos puntos seguidos.
/// </summary>
/// <remarks>
/// El formato es sólo de presentación: el plan que se compara y que se escribe no cambia. Las pruebas del
/// cálculo fijan esa parte en <see cref="Excel.PlanillaFillCalculatorTests"/>.
/// </remarks>
public sealed class RunReportTests
{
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
    /// La fila sin dato nombra la BASE y no repite el punto final: el informe agrega el punto, así que el
    /// motivo no lo trae. La cédula y la póliza se conservan para que el analista encuentre la fila.
    /// </summary>
    [Fact]
    public void The_skip_line_names_the_base_and_does_not_end_with_two_points()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));
        WorkbookSheet target = Target(Row("32542512", "81000602371", "", ""));

        string report = RunReport.Build(source, target, new PlanillaFillCalculator().Build(source, target));

        Assert.Contains(
            "Fila 2 sin dato: No se encontró esta fila en la hoja «AGOSTO» de la BASE (cédula 32542512, póliza 81000602371).",
            report,
            StringComparison.Ordinal);
        Assert.DoesNotContain("..", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Consolidado", report, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>El conflicto muestra los dos importes como dinero: dos decimales y separador de miles.</summary>
    [Fact]
    public void The_conflict_line_shows_money_with_two_decimals_and_thousands_separator()
    {
        WorkbookSheet source = Source(Row("8266638", "900001168884", "48699.203"));
        WorkbookSheet target = Target(Row("8266638", "900001168884", "486992", ""));

        string report = RunReport.Build(source, target, new PlanillaFillCalculator().Build(source, target));

        Assert.Contains(
            "la PLANILLA dice 486.992,00 y la BASE dice 48.699,20.",
            report,
            StringComparison.Ordinal);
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

        string report = RunReport.Build(Source(), Target(), plan);

        Assert.Contains(
            "Fila 32 · CUOTA MENSUAL: la PLANILLA dice 486.992,00 y la BASE dice 48.699,20.",
            report,
            StringComparison.Ordinal);
        Assert.Contains(
            "Fila 42 · CUOTA MENSUAL: la PLANILLA dice 3.304.850,15 y la BASE dice 275.404,18.",
            report,
            StringComparison.Ordinal);
        Assert.Equal(2, plan.Conflicts.Count);
    }

    private static WorkbookSheet Source(params Dictionary<string, string>[] rows) =>
        new("AGOSTO", SourceHeaders, Rows(rows));

    private static WorkbookSheet Target(params Dictionary<string, string>[] rows) =>
        new("AGOSTO 2026", TargetHeaders, Rows(rows));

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
