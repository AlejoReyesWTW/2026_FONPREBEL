using System.Windows;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.25.2 y §2.25.3: las cuentas del anillo segmentado, sin interfaz gráfica, para poder probarlas sin hilo
/// de interfaz. Una parte por subproceso, todas del mismo tamaño, con una separación visible entre ellas.
/// </summary>
internal static class SegmentedRingGeometry
{
    /// <summary>§2.25.2: el diámetro exterior del anillo de referencia, el mismo de las cinco fases.</summary>
    internal const double ReferenceDiameter = 56d;

    /// <summary>Arco visible mínimo por parte cuando el anillo ya no cabe en el diámetro fijo (§2.25.2).</summary>
    internal const double MinimumArcLength = 4d;

    /// <summary>
    /// Ancho visible mínimo de la separación, en píxeles (§2.25.2): por debajo de eso dos partes contiguas se
    /// leen como una sola y el anillo parece continuo.
    /// </summary>
    internal const double MinimumGapLength = 4d;

    /// <summary>Hasta esta cantidad de partes el diámetro exterior no cambia (§2.25.2).</summary>
    internal const int FixedDiameterSegmentLimit = 10;

    /// <summary>La separación es un sexto del arco de la parte: lo que deja contar las partes de un vistazo.</summary>
    internal const double GapFractionOfSweep = 1d / 4d;

    /// <summary>El trazo es un noveno del diámetro: el anillo se lee sólido a cualquier tamaño (§2.25.2).</summary>
    internal const double StrokeThicknessFraction = 1d / 9d;

    /// <summary>Arco de una parte completo, en grados.</summary>
    internal static double SweepDegrees(int segmentCount) => segmentCount <= 0 ? 0d : 360d / segmentCount;

    /// <summary>Arco de una parte completo, en radianes.</summary>
    internal static double SweepRadians(int segmentCount) => SweepDegrees(segmentCount) * Math.PI / 180d;

    /// <summary>Arco de una parte completo, separación incluida, en píxeles.</summary>
    internal static double ArcLength(int segmentCount, double radius) => SweepRadians(segmentCount) * radius;

    /// <summary>Separación entre dos partes contiguas, en píxeles: un sexto del arco, nunca menos de 3 px.</summary>
    internal static double GapLength(int segmentCount, double radius) =>
        Math.Max(ArcLength(segmentCount, radius) * GapFractionOfSweep, MinimumGapLength);

    /// <summary>Separación entre dos partes contiguas, en grados, ya con el piso de píxeles aplicado.</summary>
    internal static double GapDegrees(int segmentCount, double radius) =>
        radius <= 0d ? 0d : GapLength(segmentCount, radius) / radius * 180d / Math.PI;

    /// <summary>Lo que de verdad se dibuja de una parte, ya descontada la separación, en grados.</summary>
    internal static double VisibleSweepDegrees(int segmentCount, double radius) =>
        SweepDegrees(segmentCount) - GapDegrees(segmentCount, radius);

    /// <summary>Largo del arco visible de una parte, en píxeles.</summary>
    internal static double VisibleArcLength(int segmentCount, double radius) =>
        Math.Max(0d, ArcLength(segmentCount, radius) - GapLength(segmentCount, radius));

    /// <summary>Grosor del trazo del anillo, en píxeles: proporcional al diámetro y nunca por debajo de un noveno.</summary>
    internal static double StrokeThicknessFor(double diameter) => diameter * StrokeThicknessFraction;

    /// <summary>
    /// El radio que se dibuja: el disponible mientras haya diez partes o menos —así el diámetro de la fila no
    /// salta al cambiar de fase— y, arriba de diez, el mínimo que deja al menos <see cref="MinimumArcLength"/>
    /// píxeles de arco visible por parte.
    /// </summary>
    internal static double RadiusFor(int segmentCount, double availableRadius)
    {
        if (segmentCount <= 0 || segmentCount <= FixedDiameterSegmentLimit)
        {
            return availableRadius;
        }

        // Arriba de diez partes la separación ya se quedó en su piso de píxeles, así que el arco completo de la
        // parte tiene que cubrir el piso visible más ese piso de separación.
        double smallestRadius = (MinimumArcLength + MinimumGapLength) / SweepRadians(segmentCount);

        return Math.Max(availableRadius, smallestRadius);
    }

    /// <summary>El punto del círculo para un ángulo medido desde las doce en punto y en sentido horario.</summary>
    internal static Point PointAt(double centerX, double centerY, double radius, double degrees)
    {
        double radians = (degrees - 90d) * Math.PI / 180d;

        return new Point(centerX + (radius * Math.Cos(radians)), centerY + (radius * Math.Sin(radians)));
    }
}
