using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using Xunit;
using static FonPrebel.Tests.Excel.PlanillaSheets;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// S56 (A66) y los conteos por grupo de S55 (A65): en una fila de póliza el cero cuenta como vacío y se completa
/// con la BASE si el grupo tiene la misma cantidad de filas en los dos archivos; en una fila de concepto el cero
/// queda intacto y no se informa; un cero en la BASE es un valor; y el plan dice cuántos grupos completó.
/// </summary>
public sealed class PlanillaZeroAndGroupTests
{
    private readonly PlanillaFillCalculator _calculator = new();

    /// <summary>
    /// A66: una cuota en cero y un total en cero se completan desde la BASE cuando el grupo tiene dos filas en los
    /// dos archivos, y el total se calcula y se escribe en la celda ancla del grupo.
    /// </summary>
    [Fact]
    public void A_zero_in_a_policy_row_counts_as_empty_and_the_group_is_filled()
    {
        WorkbookSheet source = Source(
            Row("2774036", "23147", "1000"),
            Row("2774036", "23147", "2000"));

        WorkbookSheet target = Target(
            Row("2774036", "23147", "0", "0"),
            Row("2774036", "23147", "0", "0"));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal(["1000", "2000"], plan.Values.Select(value => value.Value));
        Assert.Equal("3000", Assert.Single(plan.Totals).Value);
        Assert.Equal(2, Assert.Single(plan.Merges).FirstRow);
        Assert.Empty(plan.Conflicts);
        Assert.Empty(plan.UntouchedGroups);
    }

    /// <summary>
    /// A66: el cero sólo se reemplaza cuando el grupo tiene la misma cantidad de filas en los dos archivos. Con
    /// cantidades distintas no se sabe qué valor corresponde a cada fila, así que el grupo queda sin tocar.
    /// </summary>
    [Fact]
    public void A_group_with_different_row_counts_is_not_filled_even_with_zeros()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));

        WorkbookSheet target = Target(
            Row("2774036", "23147", "0", "0"),
            Row("2774036", "23147", "0", "0"));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Empty(plan.Values);
        Assert.Empty(plan.Totals);
        Assert.Empty(plan.Merges);
        Assert.Equal(2, plan.Skipped.Count);

        PlanillaFillUntouchedGroup untouched = Assert.Single(plan.UntouchedGroups);
        Assert.Equal((2, "2774036", "23147"), (untouched.FirstRow, untouched.Cedula, untouched.Poliza));
    }

    /// <summary>A66: el cero de una fila de concepto queda intacto y no se informa como nada.</summary>
    [Fact]
    public void A_zero_in_a_concept_row_is_left_alone_and_not_reported()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));

        WorkbookSheet target = Target(
            Row("2774036", "APORTES ORDINARIOS", "0", "0"),
            Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal(3, Assert.Single(plan.Values).RowNumber);
        Assert.Empty(plan.Skipped);
        Assert.Empty(plan.Conflicts);
        Assert.Empty(plan.UntouchedGroups);
    }

    /// <summary>A66: un cero en la BASE es un valor y se escribe en la celda vacía de la PLANILLA.</summary>
    [Fact]
    public void A_zero_in_the_base_is_a_value_and_fills_an_empty_cell()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "0"));
        WorkbookSheet target = Target(Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal("0", Assert.Single(plan.Values).Value);
        Assert.Equal("0", Assert.Single(plan.Totals).Value);
    }

    /// <summary>
    /// S55: un grupo con un valor distinto es un grupo intacto, y el plan lo informa con su fila, su cédula, su
    /// póliza y su motivo, para que el analista sepa qué revisar sin abrir el libro.
    /// </summary>
    [Fact]
    public void A_group_with_a_conflict_is_reported_untouched_with_its_row_cedula_and_policy()
    {
        WorkbookSheet source = Source(Row("8266638", "900001168884", "48699.203"));
        WorkbookSheet target = Target(Row("8266638", "900001168884", "486992", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        PlanillaFillUntouchedGroup untouched = Assert.Single(plan.UntouchedGroups);
        Assert.Equal((2, "8266638", "900001168884"), (untouched.FirstRow, untouched.Cedula, untouched.Poliza));
        Assert.Contains("otro valor", untouched.Reason, StringComparison.Ordinal);
        Assert.Equal(1, plan.Groups);
        Assert.Equal(0, plan.CompletedGroups);
    }

    /// <summary>
    /// S55: con todos los grupos sanos no hay ninguno intacto y todos cuentan como completos. Es el
    /// comportamiento de siempre, expresado en los conteos nuevos.
    /// </summary>
    [Fact]
    public void A_plan_with_every_group_healthy_counts_them_all_as_completed()
    {
        WorkbookSheet source = Source(
            Row("2774036", "23147", "1000"),
            Row("1111111", "22222", "2000"));

        WorkbookSheet target = Target(
            Row("2774036", "23147", "", ""),
            Row("1111111", "22222", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal(2, plan.Groups);
        Assert.Equal(2, plan.CompletedGroups);
        Assert.Empty(plan.UntouchedGroups);
        Assert.Empty(plan.Conflicts);
    }
}
