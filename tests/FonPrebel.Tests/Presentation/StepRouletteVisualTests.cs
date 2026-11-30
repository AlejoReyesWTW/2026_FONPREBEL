using FonPrebel.Presentation.Views.Shared;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.5: la opacidad, el tamaño y el desenfoque de un paso de la ruleta salen de un solo lugar, para que se
/// puedan fijar acá en números y no cazando píxeles en una captura.
/// </summary>
public sealed class StepRouletteVisualTests
{
    [Fact]
    public void The_step_in_the_centre_is_crisp_full_sized_and_opaque()
    {
        StepRouletteVisual centre = StepRouletteVisual.For(0);

        Assert.Equal(1d, centre.Opacity);
        Assert.Equal(1d, centre.Scale);
        Assert.Equal(0d, centre.BlurRadius);
    }

    [Fact]
    public void The_neighbours_are_dimmer_smaller_and_blurred_but_still_readable()
    {
        StepRouletteVisual centre = StepRouletteVisual.For(0);
        StepRouletteVisual neighbour = StepRouletteVisual.For(1);

        Assert.True(neighbour.Opacity < centre.Opacity);
        Assert.InRange(neighbour.Opacity, 0.25d, centre.Opacity);

        Assert.True(neighbour.Scale < centre.Scale);
        Assert.InRange(neighbour.Scale, 0.75d, centre.Scale);

        Assert.True(neighbour.BlurRadius > 0d);
    }

    [Fact]
    public void The_step_above_and_the_step_below_look_the_same()
    {
        Assert.Equal(StepRouletteVisual.For(-1), StepRouletteVisual.For(1));
    }

    [Fact]
    public void A_distance_past_the_three_visible_positions_falls_back_to_the_neighbour()
    {
        Assert.Equal(StepRouletteVisual.For(1), StepRouletteVisual.For(int.MaxValue));
        Assert.Equal(StepRouletteVisual.For(-1), StepRouletteVisual.For(int.MinValue));
    }
}
