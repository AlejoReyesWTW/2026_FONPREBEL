using System.Windows.Media;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.25.6: el anillo recorre una sola rampa de color de gris a verde oscuro. Los topes son la muestra
/// aprobada por el analista y son el criterio de aceptación: si el código no coincide con la muestra, gana
/// la muestra.
/// </summary>
public sealed class ProgressColorRampTests
{
    /// <summary>La muestra aprobada, como avance de la fase y color.</summary>
    private static readonly (double Stop, Color Color)[] Sample =
    [
        (0.0, Color.FromRgb(0xD9, 0xD9, 0xD9)),
        (0.1, Color.FromRgb(0xA6, 0x1E, 0x24)),
        (0.2, Color.FromRgb(0xC1, 0x27, 0x2D)),
        (0.3, Color.FromRgb(0xD1, 0x46, 0x2B)),
        (0.4, Color.FromRgb(0xE8, 0x7A, 0x30)),
        (0.5, Color.FromRgb(0xEF, 0xC2, 0x4E)),
        (0.6, Color.FromRgb(0xC7, 0xD6, 0x4B)),
        (0.7, Color.FromRgb(0x8F, 0xC6, 0x3F)),
        (0.8, Color.FromRgb(0x45, 0xA6, 0x49)),
        (0.9, Color.FromRgb(0x1C, 0x7A, 0x3D)),
        (1.0, Color.FromRgb(0x0E, 0x5A, 0x32)),
    ];

    [Fact]
    public void A_phase_that_has_not_started_is_the_neutral_gray()
    {
        Assert.Equal(Gray(), ExecutionLabels.ProgressColor(0d));
    }

    [Fact]
    public void A_phase_that_closed_every_part_is_the_dark_green()
    {
        Assert.Equal(Sample[^1].Color, ExecutionLabels.ProgressColor(1d));
    }

    [Fact]
    public void Half_way_is_the_amber_stop()
    {
        Assert.Equal(Sample[5].Color, ExecutionLabels.ProgressColor(0.5d));
    }

    [Fact]
    public void Every_sample_stop_is_returned_exactly()
    {
        foreach ((double stop, Color expected) in Sample)
        {
            Assert.Equal(expected, ExecutionLabels.ProgressColor(stop));
        }
    }

    [Fact]
    public void No_value_returns_the_gray_instead_of_throwing()
    {
        Assert.Equal(Gray(), ExecutionLabels.ProgressColor(null));
        Assert.Equal(Gray(), ExecutionLabels.ProgressColor(double.NaN));
        Assert.Equal(Gray(), ExecutionLabels.ProgressColor(double.PositiveInfinity));
    }

    [Fact]
    public void Below_the_first_red_it_walks_from_gray_and_above_the_last_it_walks_to_dark_green()
    {
        Color below = ExecutionLabels.ProgressColor(0.05d);
        Color above = ExecutionLabels.ProgressColor(0.95d);

        AssertColorBetween(Sample[0].Color, Sample[1].Color, below);
        AssertColorBetween(Sample[^2].Color, Sample[^1].Color, above);
        Assert.NotEqual(Sample[0].Color, below);
        Assert.NotEqual(Sample[^1].Color, above);
    }

    [Fact]
    public void No_channel_jumps_backwards_between_two_neighbouring_stops()
    {
        for (int index = 0; index < Sample.Length - 1; index++)
        {
            Color from = Sample[index].Color;
            Color to = Sample[index + 1].Color;

            for (int step = 1; step < 100; step++)
            {
                double fraction = Sample[index].Stop + ((Sample[index + 1].Stop - Sample[index].Stop) * step / 100);

                AssertColorBetween(from, to, ExecutionLabels.ProgressColor(fraction));
            }
        }
    }

    [Fact]
    public void A_fraction_outside_the_range_is_read_as_its_edge()
    {
        Assert.Equal(Gray(), ExecutionLabels.ProgressColor(-0.4d));
        Assert.Equal(Sample[^1].Color, ExecutionLabels.ProgressColor(3d));
    }

    private static Color Gray() => Sample[0].Color;

    private static void AssertColorBetween(Color from, Color to, Color actual)
    {
        Assert.InRange(actual.R, Math.Min(from.R, to.R), Math.Max(from.R, to.R));
        Assert.InRange(actual.G, Math.Min(from.G, to.G), Math.Max(from.G, to.G));
        Assert.InRange(actual.B, Math.Min(from.B, to.B), Math.Max(from.B, to.B));
    }
}
