namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S184 (T132): la ventana principal se muestra cuando se cumplen las dos condiciones del arranque —la
/// animación del splash terminó y la inicialización está lista—, nunca antes; si la inicialización falla no
/// se muestra, y el splash se cierra igual para que la aplicación no quede colgada.
/// </summary>
public sealed class SplashStartupGateTests
{
    [Fact]
    public void The_main_window_does_not_open_until_the_animation_ends()
    {
        int shown = 0;
        SplashStartupGate gate = new(() => shown++);

        gate.InitializationCompleted(true);
        Assert.Equal(0, shown);

        gate.AnimationCompleted();
        Assert.Equal(1, shown);

        // Llamar de nuevo no vuelve a mostrar la ventana principal.
        gate.AnimationCompleted();
        gate.InitializationCompleted(true);
        Assert.Equal(1, shown);
    }

    [Fact]
    public void The_main_window_does_not_open_until_the_initialization_ends()
    {
        int shown = 0;
        SplashStartupGate gate = new(() => shown++);

        gate.AnimationCompleted();
        Assert.Equal(0, shown);

        gate.InitializationCompleted(true);
        Assert.Equal(1, shown);
    }

    [Fact]
    public void A_failed_initialization_never_shows_the_main_window()
    {
        int shown = 0;
        SplashStartupGate gate = new(() => shown++);

        gate.AnimationCompleted();
        gate.InitializationCompleted(false);
        Assert.Equal(0, shown);

        gate.AnimationCompleted();
        Assert.Equal(0, shown);
    }
}
