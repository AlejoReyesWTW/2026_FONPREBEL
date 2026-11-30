using FonPrebel.Application.Services;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// A73: un importe guardado como texto se lee como número. El caso real es la BASE con «48.699,20» en una
/// celda de texto; la comparación invariante anterior lo tomaba por «no es un número» y dejaba la fila sin
/// completar. También fija que una fórmula guardada como texto no se evalúa nunca.
/// </summary>
public sealed class AmountTextTests
{
    [Theory]
    [InlineData("48.699,20", "48699.20")]
    [InlineData("48699.20", "48699.20")]
    [InlineData("$ 48.699,20", "48699.20")]
    [InlineData(" 48.699,20 ", "48699.20")]
    [InlineData("48 699,20", "48699.20")]
    [InlineData("1.234.567,89", "1234567.89")]
    [InlineData("1,234.56", "1234.56")]
    [InlineData("48699", "48699")]
    [InlineData("0", "0")]
    [InlineData("0,00", "0.00")]
    [InlineData("1476794.55", "1476794.55")]
    [InlineData("-1.500,50", "-1500.50")]
    public void Reads_every_amount_format_the_base_writes(string text, string expected)
    {
        Assert.True(AmountText.TryParse(text, out decimal amount), $"No se leyó como número: «{text}»");
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), amount);
    }

    /// <summary>
    /// El texto de una celda numérica real de Excel va primero: «1.234» es mil doscientos treinta y cuatro con
    /// fracción, no mil doscientos treinta y cuatro, y una diferencia de mil en un importe no se admite.
    /// </summary>
    [Fact]
    public void A_number_that_excel_stored_with_a_decimal_point_keeps_its_value()
    {
        Assert.True(AmountText.TryParse("1.234", out decimal amount));
        Assert.Equal(1.234m, amount);
    }

    /// <summary>Un texto que no es un número no se inventa: se informa como lo que es.</summary>
    [Theory]
    [InlineData("CUOTA FALLECIMIENTO")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void A_text_that_is_not_an_amount_is_not_a_number(string? text)
    {
        Assert.False(AmountText.TryParse(text, out decimal amount));
        Assert.Equal(0m, amount);
    }

    /// <summary>
    /// La fórmula guardada como texto se reconoce como tal y no se interpreta ni se evalúa.
    /// </summary>
    [Fact]
    public void A_formula_stored_as_text_is_detected_and_never_read_as_a_number()
    {
        Assert.True(AmountText.IsTextFormula("=27711*2"));
        Assert.True(AmountText.IsTextFormula("  =27711*2"));
        Assert.False(AmountText.TryParse("=27711*2", out _));

        Assert.False(AmountText.IsTextFormula("48699.20"));
        Assert.False(AmountText.IsTextFormula(null));
    }

    /// <summary>La comparación es la misma que usa la calculadora: importes iguales o diferencia mínima.</summary>
    [Fact]
    public void Two_texts_of_the_same_amount_are_the_same_amount()
    {
        Assert.True(AmountText.SameAmount("48.699,20", "48699.20"));
        Assert.True(AmountText.SameAmount("2704590.0000000005", "2704590"));
        Assert.False(AmountText.SameAmount("48699,20", "48699,21"));
        Assert.True(AmountText.SameAmount("CUOTA", "CUOTA"));
        Assert.False(AmountText.SameAmount("CUOTA", "OTRA"));
    }
}
