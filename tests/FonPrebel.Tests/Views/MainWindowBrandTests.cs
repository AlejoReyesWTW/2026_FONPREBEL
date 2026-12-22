using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Resources;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;
using WpfApplication = System.Windows.Application;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace FonPrebel.Tests.Views;

/// <summary>
/// S146: el icono de la aplicación es el cuadrado redondeado con la figura verde/azul, el escudo, el documento
/// y el sello (<c>iconoapp.png</c>): va en el ejecutable, en la ventana y en la barra de tareas, y como marca
/// pequeña junto al rótulo «Fon Prebel», arriba, sobre el panel lateral. El logo con texto
/// (<c>LogoFonprebel.png</c>) se queda en <c>Assets</c> como logo de la marca, pero ya no se usa en ninguna
/// parte. La marca de agua del contenido no cambia: sigue siendo <c>LogoFonprebelSinFondo.png</c> al 6 %.
/// </summary>
public sealed class MainWindowBrandTests
{
    /// <summary>Alto pedido para la marca pequeña: cabe en el aire del rótulo y se reconoce.</summary>
    private const double BrandIconHeight = 22;

    private const double AppIconSide = 1024;

    /// <summary>Lado del asset de la marca junto al rótulo: ya reducido, para que al pintarse a 22 px
    /// no haya que reducir el PNG gigante en cada pintado (menos re-muestreo y menos carga de GPU).</summary>
    private const int BrandAssetSide = 44;

    private static readonly int[] ExpectedIconSizes = { 16, 24, 32, 48, 64, 256 };

    [Fact]
    public void The_main_window_carries_the_app_icon_as_its_icon()
    {
        StaTest.Run(() =>
        {
            MainWindow window = CreateWindow();

            // El título de la ventana no cambia: sigue siendo «Fon Prebel».
            Assert.Equal("Fon Prebel", window.Title);

            BitmapFrame icon = Assert.IsAssignableFrom<BitmapFrame>(window.Icon);

            // WPF se queda con el primer cuadro del .ico —el de 16—, así que la ventana toma el cuadro de
            // 256 del mismo recurso: la barra de tareas y la vista de tareas salen nítidas.
            Assert.True(
                icon.PixelWidth == 256,
                $"El icono de la ventana salió del cuadro de {icon.PixelWidth} px; se esperaba el de 256 px.");

            // Y es el icono de la aplicación (el dibujo de FonPrebel), no el logo con texto: el fondo
            // queda transparente y el dibujo, opaco.
            byte[] pixels = ReadPixels(icon);

            Assert.True(
                pixels[3] == 0,
                $"El fondo del icono debería ser transparente: el píxel (0,0) tiene alfa {pixels[3]}.");

            Assert.True(
                OpaquePixelRatio(icon) > 0.05,
                $"El icono parece vacío: sólo el {OpaquePixelRatio(icon):P1} de los píxeles es opaco.");
        });
    }

    [Fact]
    public void The_icon_resource_in_the_assembly_is_the_app_icon_in_six_sizes()
    {
        StaTest.Run(() =>
        {
            using Stream ico = ResourceStream("/FonPrebel;component/Assets/iconoapp.ico");

            IconBitmapDecoder decoder = new(ico, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            int[] sizes = decoder.Frames
                .Select(frame => frame.PixelWidth)
                .OrderBy(width => width)
                .ToArray();

            Assert.Equal(ExpectedIconSizes, sizes);
            Assert.All(decoder.Frames, frame => Assert.Equal(frame.PixelWidth, frame.PixelHeight));

            // El PNG del icono está en el ensamblado en su tamaño original y sin deformar.
            using Stream png = ResourceStream("/FonPrebel;component/Assets/iconoapp.png");
            BitmapFrame appIcon = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            Assert.Equal(AppIconSide, appIcon.PixelWidth);
            Assert.Equal(AppIconSide, appIcon.PixelHeight);

            // El icono viene **sin fondo**: las esquinas son transparentes (para que en Windows no se vea
            // un cuadrado blanco) y el dibujo de FonPrebel queda opaco.
            byte[] pixels = ReadPixels(appIcon);
            Assert.True(
                pixels[3] == 0,
                $"Las esquinas del icono deberían ser transparentes: el píxel (0,0) tiene alfa {pixels[3]}.");

            Assert.True(
                OpaquePixelRatio(appIcon) > 0.05,
                $"El icono parece vacío: sólo el {OpaquePixelRatio(appIcon):P1} de los píxeles es opaco.");
        });
    }

    [Fact]
    public void The_project_declares_the_app_icon_and_stops_using_the_text_logo_as_icon()
    {
        string project = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "FonPrebel", "Fonprebel.csproj"));

        Assert.Contains(@"<ApplicationIcon>Assets\iconoapp.ico</ApplicationIcon>", project, StringComparison.Ordinal);
        Assert.Contains(@"<Resource Include=""Assets\iconoapp.ico"" />", project, StringComparison.Ordinal);
        Assert.Contains(@"<Resource Include=""Assets\iconoapp.png"" />", project, StringComparison.Ordinal);

        // El logo con texto deja de ser icono y deja de estar incrustado: sólo se queda el archivo en Assets.
        Assert.DoesNotContain("logoFonprebel.ico", project, StringComparison.Ordinal);
        Assert.DoesNotContain(@"Include=""Assets\LogoFonprebel.png""", project, StringComparison.Ordinal);

        // La marca de agua del contenido sigue siendo su propio recurso.
        Assert.Contains(@"<Resource Include=""Assets\LogoFonprebelSinFondo.png"" />", project, StringComparison.Ordinal);
        Assert.Contains(@"<EmbeddedResource Include=""Assets\LogoFonprebelSinFondo.png"" />", project, StringComparison.Ordinal);
    }

    [Fact]
    public void The_assets_folder_keeps_the_full_logo_but_drops_its_ico()
    {
        string assets = Path.Combine(RepositoryRoot(), "src", "FonPrebel", "Assets");

        Assert.True(File.Exists(Path.Combine(assets, "iconoapp.png")), "Falta src/FonPrebel/Assets/iconoapp.png.");
        Assert.True(
            File.Exists(Path.Combine(assets, "iconoapp-44.png")),
            "Falta src/FonPrebel/Assets/iconoapp-44.png (la marca de la barra lateral).");
        Assert.True(File.Exists(Path.Combine(assets, "iconoapp.ico")), "Falta src/FonPrebel/Assets/iconoapp.ico.");
        Assert.True(
            File.Exists(Path.Combine(assets, "LogoFonprebel.png")),
            "LogoFonprebel.png se queda en Assets como logo de la marca.");
        Assert.False(
            File.Exists(Path.Combine(assets, "logoFonprebel.ico")),
            "logoFonprebel.ico era el icono del logo con texto y ya no va.");
    }

    [Fact]
    public void The_small_logo_sits_next_to_the_Fon_Prebel_label_above_the_sidebar()
    {
        StaTest.Run(() =>
        {
            MainWindow window = CreateWindow();

            TitleBar bar = Assert.IsType<TitleBar>(window.FindName("WindowTitleBar"));

            // El rótulo es el de siempre y la barra cruza toda la fila superior, sobre el panel lateral.
            Assert.Equal("Fon Prebel", bar.Title);
            Assert.Equal(0, Grid.GetRow(bar));
            Assert.Equal(0, Grid.GetColumn(bar));
            Assert.Equal(2, Grid.GetColumnSpan(bar));

            ImageIcon brand = Assert.IsType<ImageIcon>(bar.Icon);
            BitmapFrame source = Assert.IsAssignableFrom<BitmapFrame>(brand.Source);

            // La marca de la barra es el icono de la aplicación, no el logo con texto, y viene ya
            // reducido (44 px) para pintarse nítido a 22 px sin reducir el PNG grande en cada pintado.
            Assert.Equal(BrandAssetSide, source.PixelWidth);
            Assert.Equal(BrandAssetSide, source.PixelHeight);
            Assert.Equal(BrandIconHeight, brand.Height);

            Realize(bar);

            // Se pinta con el alto pedido y sin deformarse: el icono es cuadrado, así que ancho = alto.
            Assert.True(
                Math.Abs(brand.ActualHeight - BrandIconHeight) <= 0.5,
                $"La marca se pintó con {brand.ActualWidth:0.##}x{brand.ActualHeight:0.##} px; " +
                $"se esperaba un alto de {BrandIconHeight} px.");
            Assert.True(
                Math.Abs(brand.ActualWidth - BrandIconHeight) <= 0.5,
                $"La marca se pintó con {brand.ActualWidth:0.##}x{brand.ActualHeight:0.##} px; " +
                $"el icono es cuadrado y tenía que medir {BrandIconHeight}x{BrandIconHeight} px.");

            // Va a la izquierda del rótulo, en la misma barra: «icono + Fon Prebel».
            TextBlock title = VisualTreeSearch.Find<TextBlock>(bar)
                .First(candidate => candidate.Text == "Fon Prebel");

            double brandLeft = brand.TranslatePoint(new Point(0, 0), bar).X;
            double titleLeft = title.TranslatePoint(new Point(0, 0), bar).X;
            double gap = titleLeft - (brandLeft + brand.ActualWidth);

            Assert.True(
                brandLeft < titleLeft,
                $"La marca quedó en x={brandLeft:0.##} y el rótulo en x={titleLeft:0.##}: tenía que quedar a su izquierda.");
            Assert.True(
                gap >= 0 && gap <= 24,
                $"Entre la marca y el rótulo quedó un hueco de {gap:0.##} px: tiene que quedar justo al lado.");
        });
    }

    [Fact]
    public void The_watermark_of_the_content_keeps_its_own_logo()
    {
        StaTest.Run(() =>
        {
            MainWindow window = CreateWindow();

            Assert.IsType<Grid>(window.Content);

            Image watermark = Assert.Single(LogicalChildren<Image>(window));

            Assert.Equal(0.06, watermark.Opacity);
            Assert.Equal(new Thickness(48), watermark.Margin);
            Assert.False(watermark.IsHitTestVisible);

            // Y en el XAML sigue siendo el logo grande sin fondo, no el icono de la aplicación.
            string xaml = File.ReadAllText(
                Path.Combine(RepositoryRoot(), "src", "FonPrebel", "Presentation", "Views", "MainWindow.xaml"));

            Assert.Contains("Source=\"/Assets/LogoFonprebelSinFondo.png\"", xaml, StringComparison.Ordinal);
            Assert.Contains("Opacity=\"0.06\"", xaml, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// La barra se mide como la mide WPF en pantalla, con los diccionarios de WPF-UI que carga <c>App.xaml</c>:
    /// sin ellos el control no tiene plantilla y no se puede comprobar dónde ni de qué tamaño pinta la marca.
    /// </summary>
    private static void Realize(TitleBar bar)
    {
        bar.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Light });
        bar.Resources.MergedDictionaries.Add(new ControlsDictionary());

        const double width = 1180;
        const double height = 48;

        bar.Width = width;
        bar.Height = height;
        bar.Measure(new Size(width, height));
        bar.Arrange(new Rect(0, 0, width, height));
        bar.UpdateLayout();
    }

    private static MainWindow CreateWindow()
    {
        MainWindowViewModel viewModel = new(new SectionViewModel[]
        {
            new StubSection("execution", "Ejecución"),
            new StubSection("history", "Historial y reportes"),
            new StubSection("logs", "Logs"),
            new StubSection("settings", "Configuración"),
            new StubSection("metrics", "Métricas"),
            new StubSection("connections", "Conexiones"),
        });

        return new MainWindow(viewModel);
    }

    /// <summary>
    /// Recorre lo que la ventana tiene declarado en XAML sin necesidad de mostrarla: el árbol lógico es el
    /// que conserva los hijos antes de que WPF construya el árbol visual.
    /// </summary>
    private static IEnumerable<T> LogicalChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject node)
            {
                continue;
            }

            if (node is T match)
            {
                yield return match;
            }

            foreach (T nested in LogicalChildren<T>(node))
            {
                yield return nested;
            }
        }
    }

    private static Stream ResourceStream(string uri)
    {
        StreamResourceInfo? resource = WpfApplication.GetResourceStream(new Uri(uri, UriKind.Relative));

        Assert.True(resource is not null, $"No se encontró el recurso '{uri}' en el ensamblado.");

        return resource!.Stream;
    }

    /// <summary>Primer píxel de la imagen en BGRA: el alfa dice si el fondo es transparente.</summary>
    /// <summary>Proporción de píxeles con dibujo (alfa 255) en un fotograma: un icono «vacío» sería 0.</summary>
    private static double OpaquePixelRatio(BitmapFrame frame)
    {
        FormatConvertedBitmap converted = new(frame, PixelFormats.Bgra32, null, 0);
        int width = converted.PixelWidth;
        int height = converted.PixelHeight;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];

        converted.CopyPixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);

        int opaque = 0;

        for (int index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] == 255)
            {
                opaque++;
            }
        }

        int total = width * height;

        return total == 0 ? 0 : (double)opaque / total;
    }

    private static byte[] ReadPixels(BitmapFrame frame)
    {
        FormatConvertedBitmap converted = new(frame, PixelFormats.Bgra32, null, 0);
        byte[] pixels = new byte[4];

        converted.CopyPixels(new Int32Rect(0, 0, 1, 1), pixels, 4, 0);

        return pixels;
    }

    /// <summary>
    /// Raíz del repositorio: se busca desde la carpeta de la prueba hacia arriba y, si la prueba se compiló
    /// fuera del árbol (por ejemplo con <c>--artifacts-path</c>), desde este mismo archivo fuente.
    /// </summary>
    private static string RepositoryRoot()
    {
        string? root = FindRoot(AppContext.BaseDirectory)
            ?? FindRoot(Environment.CurrentDirectory)
            ?? FindRoot(Path.GetDirectoryName(SourceFile())!);

        Assert.True(root is not null, "No se encontró la raíz del repositorio (FonPrebel.sln).");

        return root!;
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    private static string? FindRoot(string start)
    {
        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
            {
                return directory.FullName;
            }
        }

        return null;
    }

    /// <summary>Sección mínima para montar la ventana sin levantar la aplicación entera.</summary>
    private sealed class StubSection(string key, string title) : SectionViewModel(key, title, string.Empty);
}
