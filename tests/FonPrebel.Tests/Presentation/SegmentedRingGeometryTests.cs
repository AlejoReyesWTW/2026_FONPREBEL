using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.25.2 y §2.25.3: una parte por subproceso, todas iguales, con una separación visible, y arriba de diez
/// partes el anillo crece hasta que cada parte conserva al menos 4 px de arco para que se sigan contando.
/// </summary>
public sealed class SegmentedRingGeometryTests
{
    /// <summary>Radio interior del indicador de 44 px con un trazo de 5 px.</summary>
    private const double RingRadius = 19.5;

    [Fact]
    public void Five_parts_are_seventy_two_degrees_each()
    {
        Assert.Equal(72d, SegmentedRingGeometry.SweepDegrees(5), 6);
    }

    [Fact]
    public void Eight_parts_are_forty_five_degrees_each()
    {
        Assert.Equal(45d, SegmentedRingGeometry.SweepDegrees(8), 6);
    }

    [Fact]
    public void Every_part_has_a_gap_and_a_visible_sweep_that_add_up_to_the_whole_part()
    {
        foreach (int parts in new[] { 3, 4, 5, 8, 10 })
        {
            double sweep = SegmentedRingGeometry.SweepDegrees(parts);
            double gap = SegmentedRingGeometry.GapDegrees(parts);
            double visible = SegmentedRingGeometry.VisibleSweepDegrees(parts);

            Assert.True(gap > 0);
            Assert.Equal(sweep, gap + visible, 6);
            Assert.Equal(sweep / 12, gap, 6);
        }
    }

    [Fact]
    public void Up_to_ten_parts_the_diameter_does_not_change()
    {
        foreach (int parts in new[] { 1, 3, 5, 8, 10 })
        {
            Assert.Equal(RingRadius, SegmentedRingGeometry.RadiusFor(parts, RingRadius), 6);
        }
    }

    [Fact]
    public void Above_ten_parts_the_ring_grows_until_every_part_keeps_four_pixels_of_arc()
    {
        for (int parts = 11; parts <= 60; parts++)
        {
            double radius = SegmentedRingGeometry.RadiusFor(parts, RingRadius);

            Assert.True(radius >= RingRadius);
            Assert.True(
                SegmentedRingGeometry.VisibleArcLength(parts, radius) >= SegmentedRingGeometry.MinimumArcLength - 1e-9,
                $"Con {parts} partes el arco visible quedó por debajo del piso.");
        }
    }

    [Fact]
    public void The_gap_never_leaves_a_part_below_the_four_pixel_floor()
    {
        for (int parts = 1; parts <= 60; parts++)
        {
            double radius = SegmentedRingGeometry.RadiusFor(parts, RingRadius);
            double whole = SegmentedRingGeometry.SweepDegrees(parts) * Math.PI / 180 * radius;
            double visible = SegmentedRingGeometry.VisibleArcLength(parts, radius);

            Assert.True(visible < whole);
            Assert.True(
                parts <= 10 || visible >= SegmentedRingGeometry.MinimumArcLength - 1e-9,
                $"Con {parts} partes la separación se comió el piso de 4 px.");
        }
    }
}
