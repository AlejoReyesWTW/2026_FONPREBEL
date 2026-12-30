using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace FonPrebel.Tests.Views;

/// <summary>
/// S184 (T132): la pantalla de bienvenida es una ventana blanca sin marco con el logo de Fon Prebel centrado
/// —<c>LogoFonprebelSinFondo.png</c>— que aparece de lo desenfocado a lo definido: opacidad de 0 a 1, desenfoque
/// de 18 a 0 y una escala leve de 0,94 a 1,0.
/// </summary>
public sealed class SplashWindowBrandTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private const string ViewPath = "src/Fonprebel/Presentation/Views/SplashWindow.xaml";

    /// <summary>El logo con letras y sin fondo, tal como lo declara <c>Fonprebel.csproj</c>.</summary>
    private const string LogoUri = "/FonPrebel;component/Assets/LogoFonprebelSinFondo.png";

    /// <summary>Ancho del logo en la pantalla de bienvenida: grande, sin comerse la ventana.</summary>
    private const double MinimumLogoWidth = 340;
    private const double MaximumLogoWidth = 400;

    private const double TotalMinimumSeconds = 1.6;
    private const double TotalMaximumSeconds = 1.8;

    [Fact]
    public void The_splash_is_a_borderless_white_window_centered_on_screen()
    {
        XElement window = LoadWindow();

        Assert.Equal("None", Attribute(window, "WindowStyle"));
        Assert.Equal("NoResize", Attribute(window, "ResizeMode"));
        Assert.Equal("False", Attribute(window, "ShowInTaskbar"));
        Assert.Equal("False", Attribute(window, "Topmost"));
        Assert.Equal("CenterScreen", Attribute(window, "WindowStartupLocation"));
        Assert.Equal("#FFFFFF", Attribute(window, "Background"));

        // Tamaño moderado: ni una franja ni una pantalla completa.
        Assert.InRange(Number(window, "Width"), 400, 760);
        Assert.InRange(Number(window, "Height"), 240, 520);
    }

    [Fact]
    public void The_logo_sits_in_the_center_and_starts_undrawn_blurred_and_slightly_smaller()
    {
        XElement window = LoadWindow();
        XElement image = LogoOf(window);

        Assert.Equal(LogoUri, Attribute(image, "Source"));
        Assert.Equal("Center", Attribute(image, "HorizontalAlignment"));
        Assert.Equal("Center", Attribute(image, "VerticalAlignment"));
        Assert.InRange(Number(image, "Width"), MinimumLogoWidth, MaximumLogoWidth);

        // Arranca invisible, desenfocado y encogido: eso es lo que la animación lleva hasta lo definido.
        Assert.Equal(0d, Number(image, "Opacity"));

        XElement blur = image.Element(Presentation + "Image.Effect")?.Element(Presentation + "BlurEffect")
            ?? throw new InvalidOperationException("El logo del splash no lleva BlurEffect.");

        Assert.Equal(18d, Number(blur, "Radius"));

        XElement scale = image
            .Element(Presentation + "Image.RenderTransform")?
            .Element(Presentation + "ScaleTransform")
            ?? throw new InvalidOperationException("El logo del splash no lleva ScaleTransform.");

        Assert.Equal(0.94d, Number(scale, "ScaleX"), 3);
        Assert.Equal(0.94d, Number(scale, "ScaleY"), 3);
        Assert.Equal("0.5,0.5", Attribute(image, "RenderTransformOrigin"));
    }

    [Fact]
    public void The_intro_animation_fades_the_logo_in_and_clears_the_blur_and_the_scale()
    {
        XElement window = LoadWindow();

        List<XElement> animations = window
            .Descendants(Presentation + "DoubleAnimation")
            .ToList();

        XElement fade = Single(animations, "Opacity");
        Assert.Equal(0d, Number(fade, "From"));
        Assert.Equal(1d, Number(fade, "To"));
        Assert.InRange(Seconds(fade), 1.2, 1.4);
        Assert.Equal("EaseOut", EasingMode(fade));

        XElement blur = Single(animations, "BlurEffect.Radius");
        Assert.Equal(18d, Number(blur, "From"));
        Assert.Equal(0d, Number(blur, "To"));
        Assert.Equal("EaseOut", EasingMode(blur));

        foreach (string property in new[] { "ScaleX", "ScaleY" })
        {
            XElement scale = Single(animations, property);
            Assert.Equal(0.94d, Number(scale, "From"), 3);
            Assert.Equal(1d, Number(scale, "To"), 3);
            Assert.Equal("EaseOut", EasingMode(scale));
        }

        // La animación completa dura entre 1,6 y 1,8 segundos.
        double total = animations.Max(Seconds);
        Assert.InRange(total, TotalMinimumSeconds, TotalMaximumSeconds);
    }

    private static XElement LogoOf(XElement window)
    {
        List<XElement> images = window.Descendants(Presentation + "Image").ToList();

        Assert.Single(images);

        return images[0];
    }

    private static XElement Single(List<XElement> animations, string property)
    {
        return Assert.Single(
            animations,
            animation => (Attribute(animation, "Storyboard.TargetProperty") ?? string.Empty)
                .Contains(property, StringComparison.Ordinal));
    }

    private static string? EasingMode(XElement animation)
    {
        XElement holder = animation.Elements().FirstOrDefault(element =>
            element.Name.LocalName.EndsWith("EasingFunction", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("La animación no declara su curva de easing.");

        XElement easing = holder.Elements().FirstOrDefault()
            ?? throw new InvalidOperationException("La animación no declara su curva de easing.");

        return Attribute(easing, "EasingMode");
    }

    private static double Seconds(XElement animation) =>
        TimeSpan.Parse(Attribute(animation, "Duration")!, CultureInfo.InvariantCulture).TotalSeconds;

    private static double Number(XElement element, string name) =>
        double.Parse(Attribute(element, name)!, CultureInfo.InvariantCulture);

    private static double Number(XElement element, string name, int decimals) =>
        Math.Round(Number(element, name), decimals);

    private static string? Attribute(XElement element, string name) => element.Attribute(name)?.Value;

    private static XElement LoadWindow()
    {
        string path = Path.Combine(Root(), ViewPath);

        Assert.True(File.Exists(path), $"Falta la ventana de bienvenida: {ViewPath}.");

        return XDocument.Load(path).Root!;
    }

    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }
}
