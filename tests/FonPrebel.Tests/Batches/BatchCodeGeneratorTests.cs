using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Batches;

/// <summary>
/// S143 (§2.8 reglas 1 a 3): el identificador de lote es el prefijo <c>LOT-</c> y el número consecutivo de tres
/// dígitos con ceros —<c>LOT-048</c>—, sin año ni mes. El formato se arma sólo en el generador, que también sabe
/// leer el número de los códigos viejos con año y mes.
/// </summary>
public sealed class BatchCodeGeneratorTests
{
    [Fact]
    public void Generate_uses_the_lot_prefix_and_three_digits_with_leading_zeros()
    {
        BatchCodeGenerator generator = new();

        Assert.Equal("LOT-001", generator.Generate(1));
        Assert.Equal("LOT-048", generator.Generate(48));
        Assert.Equal("LOT-999", generator.Generate(999));
    }

    [Fact]
    public void Generate_does_not_truncate_a_number_above_the_width()
    {
        BatchCodeGenerator generator = new();

        Assert.Equal("LOT-1000", generator.Generate(1000));
    }

    [Fact]
    public void Generate_rejects_a_sequence_below_one()
    {
        BatchCodeGenerator generator = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate(0));
    }

    [Fact]
    public void TryReadSequence_reads_the_number_of_the_new_code()
    {
        BatchCodeGenerator generator = new();

        Assert.True(generator.TryReadSequence("LOT-002", out int sequence));
        Assert.Equal(2, sequence);
    }

    [Fact]
    public void TryReadSequence_reads_the_number_of_a_legacy_code_with_year_and_month()
    {
        BatchCodeGenerator generator = new();

        Assert.True(generator.TryReadSequence("2026-11-045", out int numeric));
        Assert.Equal(45, numeric);

        Assert.True(generator.TryReadSequence("2026-NOV-047", out int letters));
        Assert.Equal(47, letters);
    }

    [Fact]
    public void TryReadSequence_rejects_a_code_without_a_number()
    {
        BatchCodeGenerator generator = new();

        Assert.False(generator.TryReadSequence("otro-formato", out _));
        Assert.False(generator.TryReadSequence("LOT-", out _));
        Assert.False(generator.TryReadSequence("   ", out _));
    }
}
