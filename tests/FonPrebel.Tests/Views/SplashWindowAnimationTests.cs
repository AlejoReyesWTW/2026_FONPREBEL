using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Views;

/// <summary>
/// S184 (T132): la ventana de bienvenida, ya construida, es la del diseño —sin marco, blanca, centrada, con el
/// logo de Fon Prebel en el centro— y avisa una sola vez cuando la animación de aparición terminó. El sonido
/// de arranque es de mejor esfuerzo: si falla, el arranque sigue igual.
/// </summary>
public sealed class SplashWindowAnimationTests
{
    /// <summary>Lado del PNG <c>LogoFonprebelSinFondo.png</c> en el ensamblado.</summary>
    private const int LogoPixelWidth = 3172;
    private const int LogoPixelHeight = 1638;

    private const double LogoWidth = 360;
    private const double StartingOpacity = 0;
    private const double StartingBlurRadius = 18;
    private const double StartingScale = 0.94;

    [Fact]
    public void The_splash_window_is_borderless_white_and_starts_with_the_logo_undrawn_blurred_and_smaller()
    {
        StaTest.Run(() =>
        {
            SplashWindow window = new();

            Assert.Equal(WindowStyle.None, window.WindowStyle);
            Assert.Equal(ResizeMode.NoResize, window.ResizeMode);
            Assert.False(window.ShowInTaskbar);
            Assert.False(window.Topmost);
            Assert.Equal(WindowStartupLocation.CenterScreen, window.WindowStartupLocation);
            Assert.Equal(Colors.White, Assert.IsType<SolidColorBrush>(window.Background).Color);

            Image logo = Assert.IsType<Image>(window.FindName("LogoImage"));
            BitmapFrame source = Assert.IsAssignableFrom<BitmapFrame>(logo.Source);

            // Es el logo con letras y sin fondo, no el icono cuadrado de la aplicación.
            Assert.Equal(LogoPixelWidth, source.PixelWidth);
            Assert.Equal(LogoPixelHeight, source.PixelHeight);

            Assert.Equal(LogoWidth, logo.Width);
            Assert.Equal(HorizontalAlignment.Center, logo.HorizontalAlignment);
            Assert.Equal(VerticalAlignment.Center, logo.VerticalAlignment);
            Assert.Equal(StartingOpacity, logo.Opacity);
            Assert.Equal(new Point(0.5, 0.5), logo.RenderTransformOrigin);

            BlurEffect blur = Assert.IsType<BlurEffect>(logo.Effect);
            Assert.Equal(StartingBlurRadius, blur.Radius);

            ScaleTransform scale = Assert.IsType<ScaleTransform>(logo.RenderTransform);
            Assert.Equal(StartingScale, Math.Round(scale.ScaleX, 3));
            Assert.Equal(StartingScale, Math.Round(scale.ScaleY, 3));
        });
    }

    [Fact]
    public void The_splash_announces_the_end_of_its_animation_only_once()
    {
        StaTest.Run(() =>
        {
            SplashWindow window = new();
            int announcements = 0;

            window.AnimationCompleted += (_, _) => announcements++;
            Assert.False(window.IsIntroComplete);

            window.FinishIntroAnimation();
            window.FinishIntroAnimation();

            Assert.True(window.IsIntroComplete);
            Assert.Equal(1, announcements);
        });
    }

    [Fact]
    public void The_splash_starts_its_intro_when_it_loads_and_the_sound_can_be_silenced()
    {
        StaTest.Run(() =>
        {
            bool soundWasEnabled = SplashWindow.StartupSoundEnabled;

            // Silenciado a propósito: en la prueba no se reproduce nada.
            SplashWindow.StartupSoundEnabled = false;

            try
            {
                SplashWindow window = new();

                Assert.False(window.IsIntroStarted);

                window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

                Assert.True(window.IsIntroStarted, "el splash arranca su animación al cargarse.");
                Assert.False(SplashWindow.StartupSoundEnabled);
            }
            finally
            {
                SplashWindow.StartupSoundEnabled = soundWasEnabled;
            }
        });
    }

    [Fact]
    public void A_sound_failure_never_breaks_the_startup()
    {
        Assert.True(SplashWindow.StartupSoundEnabled, "el sonido de arranque viene encendido y se silencia a mano.");

        // Un reproductor que revienta no sale de TryStart: se ignora en silencio y el arranque sigue.
        SplashWindow.TryStart(() => throw new InvalidOperationException("sin dispositivo de audio"));
    }
}
