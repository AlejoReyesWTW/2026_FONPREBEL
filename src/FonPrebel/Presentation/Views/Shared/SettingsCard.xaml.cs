using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// A99-A101: la tarjeta colapsable de Configuración. Compone la cabecera con su plegado (S38), la marca roja de
/// las tarjetas obligatorias para el funcionamiento mínimo (A100) y el borde verde tenue de las que quedaron
/// completas por dentro (A101); el cuerpo lo escribe la pantalla.
/// </summary>
/// <remarks>
/// No decide nada: la obligatoriedad sale de la misma declaración que lee la compuerta de INICIAR y la
/// completitud de lo que la tarjeta pide, y las dos las responde el ViewModel. Acá sólo se pintan.
/// </remarks>
[ContentProperty(nameof(Body))]
public partial class SettingsCard : UserControl
{
    /// <summary>
    /// A101 r11: verde cálido del borde completo. Es más claro y más amarillo que el verde vivo del avance
    /// (<c>#107C10</c>) y que el del inicio deshabilitado (<c>#A9C3A9</c>), así que se lee como «esto quedó
    /// listo» y no como el estado de una corrida.
    /// </summary>
    public static readonly Color CompletedGlowColor = Color.FromRgb(0x4F, 0xB4, 0x77);

    /// <summary>
    /// A101 r11: opacidad del brillo. Es tenue a propósito: por debajo de la mitad del color se ve un halo y no
    /// un borde sólido, y queda lejos del amarillo de la pausa y del ámbar de la alerta, que sí avisan.
    /// </summary>
    public const double CompletedGlowOpacity = 0.45;

    /// <summary>A101 r12: difuminado amplio y sin desplazamiento; el halo acompaña el borde sin competir con él.</summary>
    public const double CompletedGlowBlurRadius = 16;

    public static readonly DependencyProperty SectionProperty = DependencyProperty.Register(
        nameof(Section),
        typeof(SettingsSectionViewModel),
        typeof(SettingsCard),
        new PropertyMetadata(null));

    public static readonly DependencyProperty BodyProperty = DependencyProperty.Register(
        nameof(Body),
        typeof(object),
        typeof(SettingsCard),
        new PropertyMetadata(null));

    public static readonly DependencyProperty IsMandatoryProperty = DependencyProperty.Register(
        nameof(IsMandatory),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false));

    public static readonly DependencyProperty IsCompleteProperty = DependencyProperty.Register(
        nameof(IsComplete),
        typeof(bool),
        typeof(SettingsCard),
        new PropertyMetadata(false, OnIsCompleteChanged));

    public SettingsCard()
    {
        InitializeComponent();

        ApplyGlow(IsComplete);
    }

    /// <summary>Sección que da el título, el plegado y —por el ViewModel— la marca de obligatoria.</summary>
    public SettingsSectionViewModel? Section
    {
        get => (SettingsSectionViewModel?)GetValue(SectionProperty);
        set => SetValue(SectionProperty, value);
    }

    /// <summary>Contenido de la tarjeta, que la pantalla escribe con los campos de la sección.</summary>
    public object? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    /// <summary>A100: verdadero cuando la tarjeta es obligatoria para poder iniciar el proceso.</summary>
    public bool IsMandatory
    {
        get => (bool)GetValue(IsMandatoryProperty);
        set => SetValue(IsMandatoryProperty, value);
    }

    /// <summary>A101: verdadero cuando la tarjeta quedó completa por dentro.</summary>
    public bool IsComplete
    {
        get => (bool)GetValue(IsCompleteProperty);
        set => SetValue(IsCompleteProperty, value);
    }

    private static void OnIsCompleteChanged(DependencyObject sender, DependencyPropertyChangedEventArgs eventArgs) =>
        ((SettingsCard)sender).ApplyGlow((bool)eventArgs.NewValue);

    /// <summary>
    /// A101 r9 y r12: la tarjeta completa lleva el halo y las demás no llevan nada. Un solo efecto —ni borde
    /// sólido ni sombra— para no pelearse con las marcas de validación que viven dentro de la tarjeta.
    /// </summary>
    private void ApplyGlow(bool isComplete) =>
        Card.Effect = isComplete
            ? new DropShadowEffect
            {
                Color = CompletedGlowColor,
                Opacity = CompletedGlowOpacity,
                BlurRadius = CompletedGlowBlurRadius,
                ShadowDepth = 0,
                RenderingBias = RenderingBias.Quality,
            }
            : null;
}
