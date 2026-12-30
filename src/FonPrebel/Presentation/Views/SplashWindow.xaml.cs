using System.Media;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Resources;

namespace FonPrebel.Presentation.Views;

/// <summary>
/// S184 (T132): pantalla de bienvenida del arranque. Ventana blanca sin marco con el logo de Fon Prebel en el
/// centro, que aparece de lo desenfocado a lo definido y avisa —una sola vez— cuando la animación terminó,
/// para que la aplicación muestre la ventana principal. Al mostrarse intenta un saludo sonoro corto.
/// </summary>
public partial class SplashWindow : Window
{
    /// <summary>WAV del saludo de arranque, dentro del ensamblado (<c>Assets\arranque.wav</c>).</summary>
    internal const string SoundUri = "/Assets/arranque.wav";

    /// <summary>Clave del guion de la animación de aparición, en los recursos de la ventana.</summary>
    internal const string IntroStoryboardKey = "IntroStoryboard";

    /// <summary>
    /// Interruptor del sonido de arranque: se pone en <c>false</c> para abrir la aplicación en silencio.
    /// </summary>
    internal static bool StartupSoundEnabled { get; set; } = true;

    /// <summary>Se conserva el reproductor para que el sonido no se corte mientras suena.</summary>
    private static SoundPlayer? _startupSound;

    public SplashWindow()
    {
        InitializeComponent();

        Loaded += OnLoaded;
    }

    /// <summary>Se avisa cuando la animación de aparición terminó; es la señal para mostrar la ventana principal.</summary>
    internal event EventHandler? AnimationCompleted;

    /// <summary>Verdadero desde que arrancó la animación de aparición.</summary>
    internal bool IsIntroStarted { get; private set; }

    /// <summary>Verdadero cuando la animación ya terminó y se avisó.</summary>
    internal bool IsIntroComplete { get; private set; }

    /// <summary>Arranca la animación de aparición del logo: opacidad, desenfoque y escala.</summary>
    internal void StartIntroAnimation()
    {
        if (IsIntroStarted)
        {
            return;
        }

        IsIntroStarted = true;

        Storyboard intro = (Storyboard)FindResource(IntroStoryboardKey);

        if (intro.IsFrozen)
        {
            intro = intro.Clone();
        }

        intro.Completed += OnIntroCompleted;
        intro.Begin(this);
    }

    /// <summary>
    /// Da por terminada la animación de aparición y lo avisa una sola vez. La llama el guion de la animación
    /// cuando termina; volver a llamarla no repite el aviso.
    /// </summary>
    internal void FinishIntroAnimation()
    {
        if (IsIntroComplete)
        {
            return;
        }

        IsIntroComplete = true;
        AnimationCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Intenta el saludo sonoro del arranque. Es de mejor esfuerzo: sin tarjeta de audio, sin dispositivo o sin
    /// archivo se ignora en silencio y el arranque sigue igual, sin retrasar la animación.
    /// </summary>
    internal static void TryPlayStartupSound()
    {
        if (!StartupSoundEnabled)
        {
            return;
        }

        TryStart(() =>
        {
            StreamResourceInfo? resource = System.Windows.Application.GetResourceStream(
                new Uri(SoundUri, UriKind.Relative));

            if (resource is null)
            {
                return;
            }

            _startupSound = new SoundPlayer(resource.Stream);

            // Play() es asíncrono: no bloquea la animación ni la aparición de la ventana.
            _startupSound.Play();
        });
    }

    /// <summary>Corre <paramref name="play"/> y se come cualquier fallo: el sonido nunca rompe el arranque.</summary>
    internal static void TryStart(Action play)
    {
        try
        {
            play();
        }
        catch (Exception)
        {
            // Best-effort (S184): el arranque no depende del sonido.
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Primero el sonido y enseguida la animación: pase lo que pase con el audio, el logo aparece igual.
        TryPlayStartupSound();
        StartIntroAnimation();
    }

    private void OnIntroCompleted(object? sender, EventArgs e) => FinishIntroAnimation();
}
