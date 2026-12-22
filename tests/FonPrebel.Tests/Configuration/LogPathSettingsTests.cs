using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S162 (spec 0.57, §2.29 «La carpeta de la bitácora y su ruta a la vista»): la tarjeta «Carpetas de PDFs y
/// Reportes de salida» muestra la <b>ruta de la bitácora</b> como un dato de sólo lectura que se puede copiar
/// pero no escribir ni cambiar: la app la crea y la mantiene, y su valor sale del punto único de la regla
/// (<see cref="ILogPathProvider.LogsDirectory"/>), la misma ruta que usa la bitácora de verdad.
/// </summary>
public sealed class LogPathSettingsTests
{
    /// <summary>S162: etiqueta exacta del campo de la bitácora.</summary>
    private const string LogsLabel = "Carpeta de la bitácora (logs)";

    [Fact]
    public async Task The_output_card_shows_the_log_folder_route_that_the_app_really_uses()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        // Sin carpeta de salida configurada: la ruta es la salida local de la aplicación, y es la misma
        // que la que la bitácora usa de verdad (AppPaths.LogsDirectory, cableado como en producción).
        Assert.Equal(LogsLabel, context.Settings.Output.LogsFolderLabel);
        Assert.Equal(context.Database.Paths.LogsDirectory, context.Settings.Output.LogsFolderPath);
        Assert.EndsWith("\\Logs", context.Settings.Output.LogsFolderPath, StringComparison.Ordinal);

        // Con una carpeta de salida configurada, la ruta mostrada sigue siendo la que la bitácora usa:
        // la subcarpeta «Logs» de la raíz de salida (la misma regla del punto único).
        context.Settings.Output.Folder.Value = context.OutputFolder;
        await context.Settings.Output.Folder.PendingValidation;
        await context.Settings.SaveAsync();
        await context.LoadAsync();

        Assert.Equal(
            Path.Combine(context.OutputFolder, "Logs"),
            context.Settings.Output.LogsFolderPath);
        Assert.Equal(context.Database.Paths.LogsDirectory, context.Settings.Output.LogsFolderPath);
    }

    [Fact]
    public async Task The_log_folder_route_follows_the_single_source_and_never_a_second_rule()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        // El proveedor entregado a la pantalla es el mismo cableado de producción: lee la carpeta
        // configurada del almacén, así que la pantalla nunca recalcula la regla por su cuenta.
        ILogPathProvider expected = context.LogPaths;

        Assert.Equal(expected.LogsDirectory, context.Settings.Output.LogsFolderPath);
    }

    [Fact]
    public async Task The_log_folder_is_shown_in_a_read_only_box_that_can_be_copied()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        // La tarjeta de salida arranca plegada (A46): el campo de la bitácora vive dentro, así que hay
        // que desplegarla para que el árbol visual lo materialice.
        context.Settings.Output.IsExpanded = true;

        FonPrebel.Tests.Presentation.StaTest.Run(() =>
        {
            SettingsView view = new() { DataContext = context.Settings };
            view.Measure(new Size(1280, 900));
            view.Arrange(new Rect(0, 0, 1280, 900));
            view.UpdateLayout();

            TextBox box = FindVisualChildren<TextBox>(view)
                .Single(FindsLogFolderRoute);

            // Sólo lectura: no se puede escribir ni cambiar, pero sí enfocar, seleccionar y copiar.
            Assert.True(box.IsReadOnly, "el campo de la bitácora tiene que ser de sólo lectura.");
            Assert.True(box.Focusable, "el campo se tiene que poder enfocar para seleccionar y copiar.");
            Assert.Equal(context.Settings.Output.LogsFolderPath, box.Text);

            // No es un campo validado: no tiene lápiz, no entra en la lista de campos de la tarjeta
            // y ninguna regla de validación habla de él.
            Assert.DoesNotContain(context.Settings.Output.Fields, field => field.Label == LogsLabel);
        });
    }

    [Fact]
    public async Task The_log_folder_field_never_touches_the_saved_configuration()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();
        int writes = context.WriteCount;

        // Guardar de nuevo sin tocar nada no escribe una segunda vez (§2.9.2 r11) y el campo de la
        // bitácora no puede entrar al seguimiento de cambios ni al guardado.
        Assert.False(await context.Settings.SaveAsync());
        Assert.Equal(writes, context.WriteCount);

        // La ruta de la bitácora no es un parámetro configurado: no hay clave que la guarde, no entra en el
        // seguimiento de cambios y no toca lo que el analista ya guardó.
        Assert.DoesNotContain(
            AppConfigurationKeys.Registered,
            key => key.Contains("Log", StringComparison.OrdinalIgnoreCase) ||
                   key.Contains("Bitacora", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_output_folder_hint_says_it_is_the_root_and_names_the_four_subfolders()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string hint = context.Settings.Output.Folder.Hint;

        // La carpeta configurada es la raíz: dentro la app crea las cuatro subcarpetas.
        Assert.Contains("carpeta raíz", hint, StringComparison.Ordinal);
        Assert.Contains("PDFs", hint, StringComparison.Ordinal);
        Assert.Contains("Respaldo", hint, StringComparison.Ordinal);
        Assert.Contains("Reportes", hint, StringComparison.Ordinal);
        Assert.Contains("Logs", hint, StringComparison.Ordinal);

        // Y avisa el caso real del analista: una ruta vieja terminada en «\PDFs» conviene subirla un nivel.
        Assert.Contains("\u00ab\\PDFs\u00bb", hint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_folder_ending_in_pdfs_gets_the_amber_warning_that_names_the_containing_folder()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        OutputSettingsViewModel output = context.Settings.Output;
        string pdfsFolder = Path.Combine(context.OutputFolder, "PDFs");
        Directory.CreateDirectory(pdfsFolder);

        Assert.False(output.ShowsPdfRootWarning);

        foreach (string name in new[] { "PDFs", "pdfs", "Pdfs" })
        {
            output.Folder.Value = Path.Combine(context.OutputFolder, name);
            await output.Folder.PendingValidation;

            Assert.True(output.ShowsPdfRootWarning, $"la carpeta «{name}» debería encender el aviso.");
        }

        Assert.Equal(OutputSettingsViewModel.PdfRootWarningText, output.PdfRootWarning);

        // Con la ruta correcta el aviso se apaga.
        output.Folder.Value = context.OutputFolder;
        await output.Folder.PendingValidation;

        Assert.False(output.ShowsPdfRootWarning);
    }

    [Fact]
    public async Task The_pdfs_warning_is_a_recommendation_and_never_blocks_the_save()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        OutputSettingsViewModel output = context.Settings.Output;
        string pdfsFolder = Path.Combine(context.OutputFolder, "PDFs");
        Directory.CreateDirectory(pdfsFolder);

        output.Folder.Value = pdfsFolder;
        await output.Folder.PendingValidation;

        Assert.True(output.ShowsPdfRootWarning);

        // La ruta existe y se puede escribir: el guardado pasa y el valor queda en la base.
        Assert.True(await context.Settings.SaveAsync(), $"estado: {context.Settings.StatusMessage}");
        Assert.Equal(
            pdfsFolder,
            (await context.ConfigurationStore.ReadTextAsync(AppConfigurationKeys.OutputFolder)).Value);

        // Y el campo quedó válido: el aviso es una recomendación y no una marca de error.
        Assert.False(output.Folder.ShowsError);
    }

    /// <summary>Verdadero cuando la caja es la enlazada a la ruta de la bitácora de la tarjeta de salida.</summary>
    private static bool FindsLogFolderRoute(TextBox box)
    {
        BindingExpression? binding = box.GetBindingExpression(TextBox.TextProperty);

        return binding is not null &&
               binding.ParentBinding.Path.Path == "Output.LogsFolderPath";
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        ArgumentNullException.ThrowIfNull(root);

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
}
