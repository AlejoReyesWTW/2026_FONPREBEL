using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using Xunit;
using static FonPrebel.Tests.Excel.PlanillaSheets;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// S151: la cuota que se escribe en una fila de póliza no sale de la PLANILLA —que llega vacía, como debe— sino
/// de la celda <c>CUOTA MENSUAL</c> de la BASE (Anexo H.4). Cuando la BASE no trae ese valor el grupo se deja
/// intacto, que es lo que manda la spec (S55 y Anexo H.5.6), pero el motivo tiene que decir qué pasó de verdad:
/// la hoja de la BASE que se leyó, la columna, la póliza y la cédula. Decir «no son números» cuando la celda
/// está vacía deja al analista sin saber qué corregir.
/// </summary>
public sealed class BaseQuotaValueTests
{
    private readonly PlanillaFillCalculator _calculator = new();

    /// <summary>
    /// El caso que se completa: la PLANILLA trae la fila de la póliza vacía y la BASE trae su cuota. La cuota se
    /// escribe y el total del grupo sale calculado.
    /// </summary>
    [Fact]
    public void S151_a_group_whose_base_has_the_quota_completes_and_writes_its_total()
    {
        WorkbookSheet source = Source(Row("71643991", "900001168884", "215490.25749999998"));
        WorkbookSheet target = Target(Row("71643991", "900001168884", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        PlanillaFillValue cuota = Assert.Single(plan.Values);
        Assert.Equal((2, "CUOTA MENSUAL", "215490.25749999998"), (cuota.RowNumber, cuota.Header, cuota.Value));
        Assert.Equal("215490.25749999998", Assert.Single(plan.Totals).Value);
        Assert.Empty(plan.UntouchedGroups);
        Assert.Empty(plan.Skipped);
        Assert.True(plan.HasWork);
        Assert.Equal(1, plan.CompletedGroups);
    }

    /// <summary>
    /// El caso que falló: la BASE no trae <c>CUOTA MENSUAL</c> para esa póliza. El grupo queda intacto —no se
    /// inventa un valor ni se escribe un cero— y el motivo nombra la hoja de la BASE y la columna que falta, en
    /// vez de decir que unos valores que no existen «no son números».
    /// </summary>
    [Fact]
    public void S151_a_group_whose_base_cuota_is_empty_names_the_base_and_leaves_the_block_intact()
    {
        WorkbookSheet source = Source(Row("71643991", "900001168884", ""));
        WorkbookSheet target = Target(Row("71643991", "900001168884", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.False(plan.HasWork);
        Assert.Empty(plan.Values);
        Assert.Empty(plan.Totals);
        Assert.Empty(plan.Merges);

        PlanillaFillUntouchedGroup untouched = Assert.Single(plan.UntouchedGroups);
        Assert.Equal((2, "71643991", "900001168884", 1), (untouched.FirstRow, untouched.Cedula, untouched.Poliza, untouched.Rows));
        Assert.Contains("CUOTA MENSUAL", untouched.Reason, StringComparison.Ordinal);
        Assert.Contains("BASE", untouched.Reason, StringComparison.Ordinal);
        Assert.Contains("AGOSTO", untouched.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("no son números", untouched.Reason, StringComparison.Ordinal);

        // La bitácora de inconsistencias registra la fila con el mismo motivo (S57).
        Assert.Equal(untouched.Reason, Assert.Single(plan.Skipped).Reason);
    }

    /// <summary>
    /// Un grupo de varias filas donde la BASE trae una cuota y le falta otra: el grupo entero queda intacto, con
    /// su cuota escrita y su combinación sin tocar, y el motivo nombra la BASE igual que en el caso de una fila.
    /// </summary>
    [Fact]
    public void S151_an_empty_base_cuota_among_several_rows_leaves_the_whole_group_intact()
    {
        WorkbookSheet source = Source(
            Row("2774036", "23147", "1000"),
            Row("2774036", "23147", ""));

        WorkbookSheet target = Target(
            Row("2774036", "23147", "", ""),
            Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Empty(plan.Values);
        Assert.Empty(plan.Totals);
        Assert.Empty(plan.Merges);

        PlanillaFillUntouchedGroup untouched = Assert.Single(plan.UntouchedGroups);
        Assert.Equal((2, "2774036", "23147", 2), (untouched.FirstRow, untouched.Cedula, untouched.Poliza, untouched.Rows));
        Assert.Contains("CUOTA MENSUAL", untouched.Reason, StringComparison.Ordinal);
        Assert.Contains("BASE", untouched.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("no son números", untouched.Reason, StringComparison.Ordinal);
        Assert.Equal(2, plan.Skipped.Count);
    }

    /// <summary>
    /// Se conserva lo de siempre: cuando la BASE trae un texto que de verdad no es un importe —el guion del caso
    /// real de la póliza 91000110359— el motivo lo sigue diciendo, ahora nombrando la BASE de donde salió.
    /// </summary>
    [Fact]
    public void S151_a_non_numeric_cuota_in_the_base_is_still_reported_as_not_a_number()
    {
        WorkbookSheet source = Source(Row("15441564", "91000110359", "-"));
        WorkbookSheet target = Target(Row("15441564", "91000110359", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.False(plan.HasWork);

        PlanillaFillUntouchedGroup untouched = Assert.Single(plan.UntouchedGroups);
        Assert.Contains("no son números", untouched.Reason, StringComparison.Ordinal);
        Assert.Contains("BASE", untouched.Reason, StringComparison.Ordinal);
        Assert.Contains("91000110359", untouched.Reason, StringComparison.Ordinal);
        Assert.Contains("15441564", untouched.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// S55: el grupo al que la BASE no le trae el valor no detiene la corrida. El grupo que sí tiene su dato se
    /// completa y se escribe, y sólo el otro queda informado como intacto.
    /// </summary>
    [Fact]
    public void S151_the_run_continues_and_writes_the_groups_whose_base_has_the_value()
    {
        WorkbookSheet source = Source(
            Row("71643991", "900001168884", "1000"),
            Row("2774036", "23147", ""));

        WorkbookSheet target = Target(
            Row("71643991", "900001168884", "", ""),
            Row("2774036", "23147", "", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal(2, plan.Groups);
        Assert.Equal(1, plan.CompletedGroups);
        Assert.Equal("1000", Assert.Single(plan.Values).Value);
        Assert.Equal("1000", Assert.Single(plan.Totals).Value);
        Assert.Equal("23147", Assert.Single(plan.UntouchedGroups).Poliza);
        Assert.True(plan.HasWork);
    }
}
