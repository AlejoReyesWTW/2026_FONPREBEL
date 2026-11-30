using System.Windows.Media.Animation;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// §2.25.5: el tiempo compartido del llenado del anillo y del giro de la ruleta de pasos. Los dos son un solo
/// movimiento —arrancan juntos, duran lo mismo y usan la misma curva—, así que los números viven acá y no
/// repartidos por los controles. A76 reúsa este mismo lugar en lugar de escribir su propia duración.
/// </summary>
internal static class SharedAnimationTiming
{
    /// <summary>Lo que dura el llenado de una parte: 500 ms, dentro de los 400 a 700 del §2.25.5.</summary>
    internal static TimeSpan Duration { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Acelera y desacelera de forma gradual, sin rebotes ni saltos: un ease in out cúbico.</summary>
    internal static CubicEase Easing { get; } = CreateEasing();

    /// <summary>Congelada para que todos los controles compartan la misma instancia sin pelearse por ella.</summary>
    private static CubicEase CreateEasing()
    {
        CubicEase easing = new() { EasingMode = EasingMode.EaseInOut };
        easing.Freeze();

        return easing;
    }
}
