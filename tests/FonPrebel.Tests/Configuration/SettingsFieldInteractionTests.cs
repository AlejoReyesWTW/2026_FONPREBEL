using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S30 (§2.9.2 r19): la edición de un campo no atrapa el foco. Estas comprobaciones son estructurales
/// sobre el árbol visual de la vista —lo único observable sin mover el mouse de la máquina— y fijan las
/// tres condiciones que la regla necesita: el campo acepta el clic aun en sólo lectura, nada que el
/// analista pueda estar pulsando desaparece del árbol al entrar en edición y el indicador de progreso no
/// se superpone al área de texto del campo.
/// </summary>
public sealed class SettingsFieldInteractionTests
{
    /// <summary>Renglón de etiqueta y campo: 240 fijos y el resto para el campo.</summary>
    private const string EditToolTip = "Editar este campo";

    [Fact]
    public async Task Every_field_accepts_a_click_while_it_is_read_only()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);
            // Sólo los campos del formulario: las contraseñas usan PasswordBox, que no son éstos.
            List<TextBox> fields = FindVisualChildren<TextBox>(view)
                .Where(textBox => textBox.DataContext is ValidatedFieldViewModel)
                .ToList();

            // S172: el interruptor «Verificar la conexión automáticamente» es un switch, no una caja de
            // texto, así que su campo de seguimiento no se muestra como TextBox del formulario.
            List<ValidatedFieldViewModel> renderedFields = context.Settings.AllFields
                .Where(field => !ReferenceEquals(field, context.Settings.Intervals.AutoCheckEnabled))
                .ToList();

            Assert.Equal(renderedFields.Count, fields.Count);
            Assert.All(fields, field => Assert.True(field.IsReadOnly, "Al abrir la sección los campos están en sólo lectura."));

            // §2.9.2 r19: en sólo lectura el campo sigue recibiendo el clic, así el cursor sale del campo
            // anterior con el mouse; no está deshabilitado ni fuera del alcance del puntero.
            Assert.All(fields, field => Assert.True(field.IsHitTestVisible, "El campo tiene que aceptar el clic."));
            Assert.All(fields, field => Assert.True(field.Focusable, "El campo tiene que poder recibir el foco."));
            Assert.All(fields, field => Assert.True(field.IsTabStop));
        });
    }

    [Fact]
    public async Task The_edit_action_does_not_leave_the_tree_when_the_field_enters_edit_mode()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel basePath = context.Settings.Fill.ConsolidadoFile;

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);
            Button pencil = FindEditButton(view, basePath);

            Assert.Equal(Visibility.Visible, pencil.Visibility);

            basePath.BeginEditCommand.Execute(null);
            view.UpdateLayout();

            Assert.True(basePath.IsEditing);
            Assert.NotEqual(Visibility.Collapsed, pencil.Visibility);
            Assert.False(pencil.IsEnabled);
        });
    }

    [Fact]
    public async Task The_progress_indicator_does_not_overlap_the_text_of_the_field()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);
            // El indicador del campo es una plantilla propia (ProgressRingStyles.xaml), no el ProgressRing
            // de WPF-UI: ése no dibujaba el arco. Se localiza por su nombre de accesibilidad.
            List<FrameworkElement> rings = FindVisualChildren<FrameworkElement>(view)
                .Where(element => AutomationProperties.GetName(element) == "Validando la ruta")
                .ToList();

            // S172: el interruptor «Verificar la conexión automáticamente» no muestra caja de texto ni
            // indicador de comprobación: su campo de seguimiento queda fuera de las cajas del formulario.
            List<ValidatedFieldViewModel> renderedFields = context.Settings.AllFields
                .Where(field => !ReferenceEquals(field, context.Settings.Intervals.AutoCheckEnabled))
                .ToList();

            Assert.Equal(renderedFields.Count, rings.Count);
            Assert.All(rings, ring =>
            {
                Assert.True(VisualTreeHelper.GetParent(ring) is Grid);
                Grid container = (Grid)VisualTreeHelper.GetParent(ring);

                Assert.True(container.ColumnDefinitions.Count >= 2);
                Assert.True(Grid.GetColumn(ring) > 0);
            });
        });
    }

    /// <summary>
    /// La queja concreta del analista: escribía una ruta y no veía ningún indicador.
    ///
    /// Se comprueba la plantilla de forma determinista y no esperando a que el campo esté validando: esa
    /// espera era una carrera —la comprobación de una ruta termina en microsegundos y el estado ya volvió—
    /// y dejaba pasar plantillas que no dibujan nada. Aquí se instancia el indicador con su plantilla real
    /// y se exige que pinte píxeles.
    /// </summary>
    [Fact]
    public void The_spinner_template_paints_pixels()
    {
        RunOnUiThread(() =>
        {
            SettingsView view = new();

            ControlTemplate template = (ControlTemplate)view.FindResource("SpinnerTemplate");
            Control indicator = new()
            {
                Width = 16,
                Height = 16,
                Template = template,
            };

            Grid host = new() { Width = 16, Height = 16 };
            host.Children.Add(indicator);
            host.Measure(new Size(16, 16));
            host.Arrange(new Rect(0, 0, 16, 16));
            host.UpdateLayout();

            Assert.True(indicator.ActualWidth > 0 && indicator.ActualHeight > 0, "el indicador no se midió.");

            RenderTargetBitmap bitmap = new(16, 16, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);

            byte[] pixels = new byte[16 * 16 * 4];
            bitmap.CopyPixels(pixels, 16 * 4, 0);

            int painted = 0;
            for (int index = 3; index < pixels.Length; index += 4)
            {
                if (pixels[index] > 0)
                {
                    painted++;
                }
            }

            Assert.True(painted > 0, "la plantilla del indicador no dibuja ningún píxel.");
        });
    }

    /// <summary>
    /// S36 (A43) y S39 (A47): la hoja va al frente de su ruta y las dos comparten una grilla explícita —la
    /// etiqueta de la hoja con la de la ruta en la fila 0, el desplegable con el campo en la fila 1 y el
    /// mensaje sólo en la columna del campo, fila 2—, así ninguna pantalla corre el desplegable de su lugar.
    /// </summary>
    [Fact]
    public async Task Each_sheet_selector_is_aligned_with_its_path_in_an_explicit_shared_grid()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);

            AssertAlignedWithItsSheet(view, context.Settings.Fill.ConsolidadoFile, "Hoja de la BASE");
            AssertAlignedWithItsSheet(view, context.Settings.Fill.PlanillaFile, "Hoja de la PLANILLA");
        });
    }

    private static void AssertAlignedWithItsSheet(DependencyObject root, ValidatedFieldViewModel field, string sheetLabel)
    {
        TextBlock pathLabel = FindVisualChildren<TextBlock>(root).Single(label => label.Text == field.Label);
        TextBlock sheetHeader = FindVisualChildren<TextBlock>(root).Single(label => label.Text == sheetLabel);

        // Fila 0: las dos etiquetas en la misma fila, con la misma tipografía y el mismo renglón.
        Grid row = AssertGridParent(pathLabel);
        Assert.Same(row, VisualTreeHelper.GetParent(sheetHeader));
        Assert.Equal(Grid.GetRow(pathLabel), Grid.GetRow(sheetHeader));
        Assert.Equal(pathLabel.FontSize, sheetHeader.FontSize);
        Assert.Equal(pathLabel.FontWeight, sheetHeader.FontWeight);
        Assert.Equal(pathLabel.VerticalAlignment, sheetHeader.VerticalAlignment);
        Assert.True(
            Grid.GetColumn(sheetHeader) > Grid.GetColumn(pathLabel),
            "la hoja va al frente de su ruta, en la misma fila.");

        // Columnas fijas y elásticas —nunca porcentajes—: el campo toma el resto y la hoja mide 296.
        Assert.Contains(row.ColumnDefinitions, column => column.Width.IsStar);
        Assert.Contains(row.ColumnDefinitions, column => column.Width.IsAbsolute);
        Assert.Equal(296d, row.ColumnDefinitions.Max(column => column.Width.Value));

        // Fila 1: el campo y su desplegable en la misma fila, alineados arriba.
        List<ContentControl> hosts = FindVisualChildren<ContentControl>(row)
            .Where(host => ReferenceEquals(host.Content, field))
            .ToList();

        ContentControl input = Assert.Single(hosts, host => CellOf(host, row) == (1, 0));
        Assert.Equal(VerticalAlignment.Top, input.VerticalAlignment);

        ComboBox selector = Assert.Single(FindVisualChildren<ComboBox>(row));
        Assert.Equal(1, CellOf(selector, row).Row);
        Assert.True(CellOf(selector, row).Column > CellOf(input, row).Column);
        Assert.Equal(280d, selector.Width);
        Assert.Equal(VerticalAlignment.Top, selector.VerticalAlignment);

        // Fila 2: el mensaje en la columna del campo, así nunca empuja al desplegable hacia abajo.
        Assert.Single(hosts, host => CellOf(host, row) == (2, 0));
    }

    /// <summary>Fila y columna que ocupa un elemento dentro de la grilla de la fila del campo.</summary>
    private static (int Row, int Column) CellOf(DependencyObject element, Grid row)
    {
        DependencyObject child = element;

        while (VisualTreeHelper.GetParent(child) is DependencyObject parent && !ReferenceEquals(parent, row))
        {
            child = parent;
        }

        Assert.Same(row, VisualTreeHelper.GetParent(child));

        return (Grid.GetRow((UIElement)child), Grid.GetColumn((UIElement)child));
    }

    private static Grid AssertGridParent(DependencyObject element)
    {
        DependencyObject parent = VisualTreeHelper.GetParent(element);

        Assert.IsType<Grid>(parent);

        return (Grid)parent;
    }

    private static SettingsView CreateView(ConfigurationTestContext context)
    {
        // A46: las tarjetas arrancan plegadas salvo la de lectura y completado; la prueba las despliega
        // para poder ver todos los campos de la pantalla.
        foreach (SettingsSectionViewModel card in context.Settings.Cards)
        {
            card.IsExpanded = true;
        }

        SettingsView view = new() { DataContext = context.Settings, Width = 1180, Height = 760 };
        view.Measure(new Size(1180, 760));
        view.Arrange(new Rect(0, 0, 1180, 760));
        view.UpdateLayout();

        return view;
    }

    private static Button FindEditButton(DependencyObject root, ValidatedFieldViewModel field) =>
        FindVisualChildren<Button>(root)
            .Single(button => button.ToolTip as string == EditToolTip && ReferenceEquals(button.DataContext, field));

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>Ejecuta el cuerpo en un hilo STA, como hace WPF al mostrar la sección.</summary>
    private static void RunOnUiThread(Action body) => FonPrebel.Tests.Presentation.StaTest.Run(body);
}
