using System.Windows.Media.Animation;
using FonPrebel.Presentation.Views.Shared;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.5: el anillo y la ruleta arrancan juntos, duran lo mismo y usan la misma curva. El tiempo vive en un
/// solo lugar para que A76 lo reúse en vez de repetir números.
/// </summary>
public sealed class SharedAnimationTimingTests
{
    [Fact]
    public void The_transition_lasts_between_four_hundred_and_seven_hundred_milliseconds()
    {
        Assert.InRange(SharedAnimationTiming.Duration.TotalMilliseconds, 400, 700);
    }

    [Fact]
    public void The_curve_is_a_cubic_ease_in_out_without_bounce()
    {
        CubicEase easing = Assert.IsType<CubicEase>(SharedAnimationTiming.Easing);

        Assert.Equal(EasingMode.EaseInOut, easing.EasingMode);
        Assert.Equal(0d, easing.Ease(0d), 6);
        Assert.Equal(1d, easing.Ease(1d), 6);
        Assert.Equal(0.5d, easing.Ease(0.5d), 6);
        Assert.True(easing.Ease(0.25d) < 0.25d);
        Assert.True(easing.Ease(0.75d) > 0.75d);
    }

    [Fact]
    public void The_shared_curve_is_frozen_so_every_control_can_reuse_the_same_instance()
    {
        Assert.True(SharedAnimationTiming.Easing.IsFrozen);
    }
}
