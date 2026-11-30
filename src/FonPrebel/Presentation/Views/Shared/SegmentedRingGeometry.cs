using System.Windows;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.25.2 y §2.25.3: las cuentas del anillo segmentado, sin interfaz gráfica, para poder probarlas sin hilo
/// de interfaz. Una parte por subproceso, todas del mismo tamaño, con una separación visible entre ellas.
/// </summary>
internal static class SegmentedRingGeometry
{
    /// <summary>Arco visible mínimo por parte cuando el anillo ya no cabe en el diámetro fijo (§2.25.2).</summary>
    internal const double MinimumArcLength = 4d;

    /// <summary>Hasta esta cantidad de partes el diámetro exterior no cambia (§2.25.2).</summary>
    internal const int FixedDiameterSegmentLimit = 10;

    /// <summary>La separación es un doceavo del arco de la parte, para que las partes no se lean como una sola.</summary>
    internal const double GapFractionOfSweep = 1d / 12d;

    /// <summary>Arco de una parte completo, en grados.</summary>
    internal static double SweepDegrees(int segmentCount) => segmentCount <= 0 ? 0d : 360d / segmentCount;

    /// <summary>Separación entre dos partes contiguas, en grados.</summary>
    internal static double GapDegrees(int segmentCount) => SweepDegrees(segmentCount) * GapFractionOfSweep;

    /// <summary>Lo que de verdad se dibuja de una parte, ya descontada la separación, en grados.</summary>
    internal static double VisibleSweepDegrees(int segmentCount) => SweepDegrees(segmentCount) - GapDegrees(segmentCount);

    /// <summary>Largo del arco visible de una parte, en píxeles.</summary>
    internal static double VisibleArcLength(int segmentCount, double radius) =>
        VisibleSweepDegrees(segmentCount) * Math.PI / 180d * radius;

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

        double smallestRadius = MinimumArcLength / (VisibleSweepDegrees(segmentCount) * Math.PI / 180d);

        return Math.Max(availableRadius, smallestRadius);
    }

    /// <summary>El punto del círculo para un ángulo medido desde las doce en punto y en sentido horario.</summary>
    internal static Point PointAt(double centerX, double centerY, double radius, double degrees)
    {
        double radians = (degrees - 90d) * Math.PI / 180d;

        return new Point(centerX + (radius * Math.Cos(radians)), centerY + (radius * Math.Sin(radians)));
    }
}
