using FonPrebel.Presentation.ViewModels.Execution;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.3: el porcentaje del centro va en español, con coma decimal y sin el símbolo. El número del centro
/// sube con el llenado, así que el formateador recibe la fracción animada y no sólo las partes cerradas.
/// </summary>
public sealed class PercentTextTests
{
    [Fact]
    public void A_phase_that_has_not_started_reads_zero()
    {
        Assert.Equal("0", ExecutionLabels.PercentText(0d));
    }

    [Fact]
    public void Eighths_read_with_a_comma_decimal()
    {
        Assert.Equal("12,5", ExecutionLabels.PercentText(0.125d));
        Assert.Equal("37,5", ExecutionLabels.PercentText(0.375d));
    }

    [Fact]
    public void Thirds_read_rounded_to_one_decimal()
    {
        Assert.Equal("33,3", ExecutionLabels.PercentText(1d / 3d));
    }

    [Fact]
    public void A_closed_phase_reads_one_hundred_without_a_decimal()
    {
        Assert.Equal("100", ExecutionLabels.PercentText(1d));
    }

    [Fact]
    public void The_symbol_is_never_written()
    {
        string text = ExecutionLabels.PercentText(0.5d);

        Assert.DoesNotContain("%", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".", text, StringComparison.Ordinal);
    }
}
