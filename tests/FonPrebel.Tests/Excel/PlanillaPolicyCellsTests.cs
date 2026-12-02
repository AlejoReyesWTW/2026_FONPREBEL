using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// §2.24 (spec 0.25) «La PLANILLA tiene que llegar vacía en las dos columnas que se llenan»: la hoja se cuenta con
/// las reglas del Anexo H.5 —fila de póliza es la que trae número en <c># PÓLIZA</c>, la cédula se arrastra cuando
/// la celda viene vacía y un cero en una póliza cuenta como vacío (S56)— y sin adivinar si el valor que ya está es
/// el correcto: si hay algo escrito, se cuenta.
/// </summary>
public sealed class PlanillaPolicyCellsTests
{
    private static readonly string[] Headers = WorkbookFile.Headers;

    [Fact]
    public void A_policy_row_with_an_amount_in_the_quota_is_counted()
    {
        WorkbookSheet sheet = Sheet(
            Row(2, cedula: "10203040", poliza: "81000602371", cuota: "48699,20"),
            Row(3, cedula: null, poliza: "81000602372", cuota: string.Empty));

        Assert.Equal(1, PlanillaPolicyCells.CountFilled(sheet));
    }

    [Fact]
    public void An_amount_in_the_group_total_is_counted_too()
    {
        WorkbookSheet sheet = Sheet(
            Row(2, cedula: "10203040", poliza: "81000602371", cuota: string.Empty, total: "48699.2"));

        Assert.Equal(1, PlanillaPolicyCells.CountFilled(sheet));
    }

    [Fact]
    public void A_zero_in_a_policy_row_counts_as_empty_because_the_system_does_replace_it()
    {
        WorkbookSheet sheet = Sheet(Row(2, cedula: "10203040", poliza: "81000602371", cuota: "0,00"));

        Assert.Equal(0, PlanillaPolicyCells.CountFilled(sheet));
    }

    [Fact]
    public void Money_in_a_concept_row_is_not_counted_because_that_row_is_not_filled()
    {
        WorkbookSheet sheet = Sheet(
            Row(2, cedula: "10203040", poliza: "81000602371", cuota: string.Empty),
            Row(3, cedula: null, poliza: "CUOTA DE ADMINISTRACION", cuota: "5000"));

        Assert.Equal(0, PlanillaPolicyCells.CountFilled(sheet));
    }

    [Fact]
    public void A_sheet_without_the_two_columns_reports_nothing_here()
    {
        WorkbookSheet sheet = new("AGOSTO", ["RAMO", "CEDULA ASOCIADO"], []);

        Assert.Equal(0, PlanillaPolicyCells.CountFilled(sheet));
    }

    private static WorkbookSheet Sheet(params WorkbookRow[] rows) => new("AGOSTO", Headers, rows);

    /// <summary>Una fila con la cédula, la póliza y el importe que interesa; el resto de columnas queda vacío.</summary>
    private static WorkbookRow Row(
        int number,
        string? cedula,
        string poliza,
        string cuota,
        string total = "")
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal)
        {
            ["# PÓLIZA"] = poliza,
            ["CUOTA MENSUAL"] = cuota,
        };

        if (cedula is not null)
        {
            values["CEDULA ASOCIADO"] = cedula;
        }

        if (total.Length > 0)
        {
            values["TOTAL MENSUAL POLIZA"] = total;
        }

        return new WorkbookRow(number, values);
    }
}
