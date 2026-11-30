using FonPrebel.Presentation.Views.Shared;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.2 y §2.25.3: una parte por subproceso, todas iguales, con una separación visible —un sexto del arco y
/// nunca menos de 3 px de ancho—, un trazo proporcional al diámetro y, arriba de diez partes, el anillo crece
/// hasta que cada parte conserva al menos 4 px de arco para que se sigan contando.
/// </summary>
public sealed class SegmentedRingGeometryTests
{
    /// <summary>Los conteos que de verdad usan las fases del catálogo del §2.25.1.</summary>
    private static readonly int[] PhasePartCounts = [3, 4, 5, 8];

    /// <summary>El radio que se dibuja a 56 px de diámetro exterior, ya descontado el trazo.</summary>
    private static double ReferenceRadius =>
        (SegmentedRingGeometry.ReferenceDiameter - SegmentedRingGeometry.StrokeThicknessFor(SegmentedRingGeometry.ReferenceDiameter)) / 2d;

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
    public void The_reference_diameter_is_fifty_six_pixels_so_the_parts_can_be_counted()
    {
        Assert.Equal(56d, SegmentedRingGeometry.ReferenceDiameter, 6);
    }

    [Fact]
    public void Every_part_has_a_gap_and_a_visible_sweep_that_add_up_to_the_whole_part()
    {
        foreach (int parts in new[] { 3, 4, 5, 8, 10 })
        {
            double sweep = SegmentedRingGeometry.SweepDegrees(parts);
            double gap = SegmentedRingGeometry.GapDegrees(parts, ReferenceRadius);
            double visible = SegmentedRingGeometry.VisibleSweepDegrees(parts, ReferenceRadius);

            Assert.True(gap > 0);
            Assert.Equal(sweep, gap + visible, 6);
        }
    }

    [Fact]
    public void The_gap_is_a_sixth_of_the_part_arc_never_a_twelfth()
    {
        foreach (int parts in PhasePartCounts)
        {
            double whole = SegmentedRingGeometry.ArcLength(parts, ReferenceRadius);
            double gap = SegmentedRingGeometry.GapLength(parts, ReferenceRadius);

            Assert.Equal(Math.Max(whole / 6d, SegmentedRingGeometry.MinimumGapLength), gap, 6);
        }
    }

    [Fact]
    public void With_many_parts_the_three_pixel_floor_keeps_the_gap_countable()
    {
        double gap = SegmentedRingGeometry.GapLength(30, ReferenceRadius);

        Assert.Equal(3d, gap, 6);
        Assert.Equal(SegmentedRingGeometry.MinimumGapLength, gap, 6);
    }

    [Fact]
    public void At_the_reference_diameter_the_gap_is_wide_and_the_part_arc_still_long()
    {
        foreach (int parts in PhasePartCounts)
        {
            double gap = SegmentedRingGeometry.GapLength(parts, ReferenceRadius);
            double visible = SegmentedRingGeometry.VisibleArcLength(parts, ReferenceRadius);

            Assert.True(
                gap >= 3d - 1e-9,
                $"Con {parts} partes a {SegmentedRingGeometry.ReferenceDiameter} px la separación mide {gap:0.00} px y no puede bajar de 3 px.");

            Assert.True(
                visible >= 14d - 1e-9,
                $"Con {parts} partes a {SegmentedRingGeometry.ReferenceDiameter} px el arco visible mide {visible:0.00} px y no puede bajar de 14 px.");
        }
    }

    [Fact]
    public void With_three_four_five_and_eight_parts_the_diameter_stays_at_fifty_six()
    {
        foreach (int parts in PhasePartCounts)
        {
            double radius = SegmentedRingGeometry.RadiusFor(parts, ReferenceRadius);
            double diameter = (2d * radius) + SegmentedRingGeometry.StrokeThicknessFor(SegmentedRingGeometry.ReferenceDiameter);

            Assert.True(
                radius.Equals(ReferenceRadius),
                $"Con {parts} partes el radio se movió a {radius:0.00} px: el diámetro debe quedarse en 56 px.");
            Assert.Equal(56d, diameter, 6);
        }
    }

    [Fact]
    public void Above_ten_parts_the_ring_grows_until_every_part_keeps_four_pixels_of_arc()
    {
        for (int parts = 11; parts <= 60; parts++)
        {
            double radius = SegmentedRingGeometry.RadiusFor(parts, ReferenceRadius);
            double visible = SegmentedRingGeometry.VisibleArcLength(parts, radius);

            Assert.True(radius >= ReferenceRadius, $"Con {parts} partes el radio se encogió a {radius:0.00} px.");
            Assert.True(
                visible >= SegmentedRingGeometry.MinimumArcLength - 1e-9,
                $"Con {parts} partes el arco visible mide {visible:0.00} px sobre un radio de {radius:0.00} px y no puede bajar de {SegmentedRingGeometry.MinimumArcLength} px.");
        }
    }

    [Fact]
    public void The_gap_never_leaves_a_part_below_the_four_pixel_floor()
    {
        for (int parts = 1; parts <= 60; parts++)
        {
            double radius = SegmentedRingGeometry.RadiusFor(parts, ReferenceRadius);
            double whole = SegmentedRingGeometry.ArcLength(parts, radius);
            double visible = SegmentedRingGeometry.VisibleArcLength(parts, radius);

            Assert.True(visible < whole);
            Assert.True(
                parts <= SegmentedRingGeometry.FixedDiameterSegmentLimit || visible >= SegmentedRingGeometry.MinimumArcLength - 1e-9,
                $"Con {parts} partes la separación se comió el piso de 4 px: quedaron {visible:0.00} px de arco.");
        }
    }

    [Fact]
    public void The_stroke_keeps_the_ring_solid_at_every_diameter_the_ring_can_take()
    {
        foreach (double diameter in DiametersTheRingCanTake())
        {
            double stroke = SegmentedRingGeometry.StrokeThicknessFor(diameter);

            Assert.True(
                stroke >= (diameter / 9d) - 1e-9,
                $"Con {diameter:0.00} px de diámetro el trazo mide {stroke:0.00} px y no puede bajar de un noveno del diámetro.");
            Assert.True(
                stroke <= diameter / 4d,
                $"Con {diameter:0.00} px de diámetro el trazo mide {stroke:0.00} px y se come el centro del anillo.");
        }
    }

    /// <summary>Los diámetros que el anillo puede llegar a tener: el de referencia y los que crecen por partes.</summary>
    private static IEnumerable<double> DiametersTheRingCanTake()
    {
        yield return SegmentedRingGeometry.ReferenceDiameter;

        for (int parts = SegmentedRingGeometry.FixedDiameterSegmentLimit + 1; parts <= 60; parts++)
        {
            yield return 2d * SegmentedRingGeometry.RadiusFor(parts, ReferenceRadius);
        }
    }
}
