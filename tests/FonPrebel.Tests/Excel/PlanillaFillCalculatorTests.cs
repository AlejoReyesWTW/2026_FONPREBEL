using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// Fija las reglas del Anexo H.5 con los casos que aparecen en los archivos reales: grupo de tres filas,
/// póliza de una fila, fila sin dato en el origen, colapso de dos riesgos en una fila y celda ya escrita
/// con otro valor.
/// </summary>
public sealed class PlanillaFillCalculatorTests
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

    private readonly PlanillaFillCalculator _calculator = new();

    [Fact]
    public void Fills_the_three_rows_of_a_policy_and_writes_the_total_once()
    {
        WorkbookSheet source = Source(
            Row("2774036", "23147", "1114470"),
            Row("2774036", "23147", "795060"),
            Row("2774036", "23147", "795060"));

        WorkbookSheet target = Target(
            Row("2774036", "23147", "", ""),
            Row("2774036", "23147", "", ""),
            Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal(["1114470", "795060", "795060"], plan.Values.Select(value => value.Value));
        PlanillaFillValue total = Assert.Single(plan.Totals);
        Assert.Equal("2704590", total.Value);
        Assert.Equal(2, total.RowNumber);
        PlanillaFillMerge merge = Assert.Single(plan.Merges);
        Assert.Equal((2, 4), (merge.FirstRow, merge.LastRow));
        Assert.Empty(plan.Skipped);
        Assert.Empty(plan.Conflicts);
    }

    [Fact]
    public void A_policy_with_a_single_row_gets_no_merge_and_keeps_the_exact_value()
    {
        WorkbookSheet source = Source(Row("2774036", "900001168884", "201761.12833333333"));
        WorkbookSheet target = Target(Row("2774036", "900001168884", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal("201761.12833333333", Assert.Single(plan.Values).Value);
        Assert.Equal("201761.12833333333", Assert.Single(plan.Totals).Value);
        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void Rows_that_are_not_a_policy_are_left_alone()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));
        WorkbookSheet target = Target(
            Row("2774036", "APORTES ORDINARIOS", "10505", "10505"),
            Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Single(plan.Values);
        Assert.DoesNotContain(plan.Skipped, skip => skip.RowNumber == 2);
        Assert.DoesNotContain(plan.Conflicts, conflict => conflict.RowNumber == 2);
    }

    [Fact]
    public void A_row_without_data_in_the_source_is_skipped_and_logged()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));
        WorkbookSheet target = Target(Row("9999999", "55555", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        PlanillaFillSkip skip = Assert.Single(plan.Skipped);
        Assert.Equal(2, skip.RowNumber);
        Assert.Contains("9999999", skip.Reason, StringComparison.Ordinal);
        Assert.Contains("55555", skip.Reason, StringComparison.Ordinal);
        Assert.Empty(plan.Values);
    }

    [Fact]
    public void The_source_may_have_more_policies_than_the_planilla_and_that_is_not_reported()
    {
        WorkbookSheet source = Source(
            Row("2774036", "23147", "1000"),
            Row("1111111", "22222", "2000"),
            Row("3333333", "44444", "3000"));

        WorkbookSheet target = Target(Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Single(plan.Values);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void Two_risks_collapsed_into_one_row_receive_the_sum()
    {
        WorkbookSheet source = Source(
            Row("42895311", "84001001845", "2730"),
            Row("42895311", "84001001845", "2730"));

        WorkbookSheet target = Target(Row("42895311", "84001001845", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal("5460", Assert.Single(plan.Values).Value);
        Assert.Equal("5460", Assert.Single(plan.Totals).Value);
        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void A_planilla_with_more_rows_than_the_source_is_skipped_rather_than_guessed()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));
        WorkbookSheet target = Target(
            Row("2774036", "23147", "", ""),
            Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Empty(plan.Values);
        Assert.Equal(2, plan.Skipped.Count);
    }

    [Fact]
    public void A_cell_that_already_has_a_different_value_is_reported_and_not_overwritten()
    {
        WorkbookSheet source = Source(Row("8266638", "900001168884", "48699.203"));
        WorkbookSheet target = Target(Row("8266638", "900001168884", "486992", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        PlanillaFillConflict conflict = Assert.Single(plan.Conflicts);
        Assert.Equal("486992", conflict.CurrentValue);
        Assert.Equal("48699.203", conflict.ExpectedValue);
        Assert.Empty(plan.Values);
        Assert.Empty(plan.Totals);
    }

    [Fact]
    public void A_cell_that_already_has_the_same_value_is_not_written_again()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));
        WorkbookSheet target = Target(Row("2774036", "23147", "1000", "1000"));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Empty(plan.Values);
        Assert.Empty(plan.Totals);
        Assert.Empty(plan.Conflicts);
        Assert.Empty(plan.Merges);
    }

    [Fact]
    public void The_cedula_is_carried_down_when_the_cell_comes_empty()
    {
        WorkbookSheet source = Source(
            Row("2774036", "23147", "1000"),
            Row("2774036", "23147", "2000"));

        WorkbookSheet target = Target(
            Row("2774036", "23147", "", ""),
            Row("", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal(2, plan.Values.Count);
        Assert.Single(plan.Merges);
    }

    [Fact]
    public void The_sum_uses_decimal_and_does_not_drift()
    {
        WorkbookSheet source = Source(
            Row("2774036", "23147", "0.1"),
            Row("2774036", "23147", "0.2"));

        WorkbookSheet target = Target(Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal("0.3", Assert.Single(plan.Totals).Value);
    }

    [Fact]
    public void It_blocks_when_the_planilla_does_not_have_the_required_columns()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));
        WorkbookSheet target = new("AGOSTO 2026", ["MES", "CEDULA ASOCIADO", "# PÓLIZA"], []);

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.True(plan.IsBlocked);
        Assert.Contains(plan.BlockingIssues, issue => issue.Contains("CUOTA MENSUAL", StringComparison.Ordinal));
        Assert.Contains(plan.BlockingIssues, issue => issue.Contains("TOTAL MENSUAL POLIZA", StringComparison.Ordinal));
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
