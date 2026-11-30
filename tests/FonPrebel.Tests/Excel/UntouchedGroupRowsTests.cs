using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using Xunit;
using static FonPrebel.Tests.Excel.PlanillaSheets;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// S57 y S55: un grupo que se deja intacto informa cuántas filas tiene, para que la bitácora de incongruencias
/// diga cuántas filas quedaron sin modificar sin que la pantalla tenga que reagrupar nada por su cuenta.
/// </summary>
public sealed class UntouchedGroupRowsTests
{
    private readonly PlanillaFillCalculator _calculator = new();

    [Fact]
    public void An_untouched_group_of_three_rows_reports_three_rows()
    {
        WorkbookSheet source = Source(Row("2774036", "23147", "1000"));

        WorkbookSheet target = Target(
            Row("2774036", "23147", "0", "0"),
            Row("2774036", "23147", "0", "0"),
            Row("2774036", "23147", "0", "0"));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        PlanillaFillUntouchedGroup untouched = Assert.Single(plan.UntouchedGroups);

        Assert.Equal(3, untouched.Rows);
        Assert.Equal(2, untouched.FirstRow);
    }

    [Fact]
    public void An_untouched_group_of_one_row_reports_one_row()
    {
        WorkbookSheet source = Source(Row("8266638", "900001168884", "48699.203"));
        WorkbookSheet target = Target(Row("8266638", "900001168884", "486992", ""));

        PlanillaFillPlan plan = _calculator.Build(source, target);

        Assert.Equal(1, Assert.Single(plan.UntouchedGroups).Rows);
    }
}
