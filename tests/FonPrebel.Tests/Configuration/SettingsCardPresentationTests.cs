using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S37-S41 (A45, A46, A48 y A49): la tarjeta «Proxy» desaparece y sus campos viven al final de «Correo y
/// credenciales» (S37 y §2.9.3); cada tarjeta expone su propio plegado y sólo la de lectura y completado
/// arranca desplegada (S38);
/// las leyendas se escriben en español llano, cortas, sin nombrar mecanismos internos (S40); y la tarjeta de
/// salida se llama por los PDF y dice para qué sirven (S41).
/// </summary>
public sealed class SettingsCardPresentationTests
{
    /// <summary>Las tarjetas de la pantalla, en el orden en que se muestran (A45 y A49).</summary>
    private static readonly string[] CardTitles =
    [
        "Correo y credenciales",
        "SharePoint",
        "Lectura de la BASE y completado de la PLANILLA DE COBROS",
        "Carpeta de PDFs de salida",
        "Intervalos y concurrencia",
    ];

    /// <summary>A48/S40: palabras y frases prohibidas en toda leyenda de la pantalla.</summary>
    private static readonly string[] BannedLegends =
    [
        "chulo",
        "se comprueba sola",
        "se habilita el desplegable",
        "consolidado 2",
        "insumo",
    ];

    /// <summary>A48: el paso a paso de la tarjeta de lectura y completado, que ahora manda a Ejecución.</summary>
    private static readonly string[] NumberedSteps =
    [
        "1. Pega la ruta del Excel de la BASE y elige su hoja.",
        "2. Haz lo mismo con la PLANILLA.",
        "3. Guarda y ve a Ejecución: ahí se inicia la lectura y el completado.",
    ];

    private const string OutputCardSentence = "Acá se guardan los PDF que se generan para cada jubilado.";

    [Fact]
    public async Task Every_card_exposes_its_own_collapse_state()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.Equal(CardTitles, context.Settings.Cards.Select(card => card.Title).ToArray());
        Assert.DoesNotContain(context.Settings.Cards, card => card.Title == "Proxy");

        foreach (SettingsSectionViewModel card in context.Settings.Cards)
        {
            Assert.Equal(ReferenceEquals(card, context.Settings.Fill), card.IsExpanded);
        }
    }

    [Fact]
    public async Task Toggling_a_card_changes_only_its_own_state()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        SettingsSectionViewModel email = context.Settings.Email;

        email.ToggleExpandedCommand.Execute(null);

        Assert.True(email.IsExpanded);
        Assert.All(
            context.Settings.Cards.Where(card => !ReferenceEquals(card, email)),
            card => Assert.Equal(ReferenceEquals(card, context.Settings.Fill), card.IsExpanded));

        context.Settings.Fill.ToggleExpandedCommand.Execute(null);

        Assert.False(context.Settings.Fill.IsExpanded);
        Assert.True(email.IsExpanded);
    }

    [Fact]
    public async Task The_proxy_fields_live_inside_the_email_card_and_no_proxy_card_is_shown()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);
            List<FrameworkElement> elements = FindVisualChildren<FrameworkElement>(view).ToList();

            // La cabecera de cada tarjeta es el título de su sección: no hay ninguna que diga «Proxy».
            List<TextBlock> headers = elements
                .OfType<TextBlock>()
                .Where(label => label.DataContext is SettingsSectionViewModel)
                .ToList();

            Assert.DoesNotContain(headers, header => header.Text == "Proxy");
            Assert.Equal(CardTitles, headers.Select(header => header.Text).ToArray());

            int emailHeader = IndexOfHeader(elements, context.Settings.Email);
            int sharePointHeader = IndexOfHeader(elements, context.Settings.SharePoint);
            int proxyText = elements.FindIndex(
                element => element is TextBox textBox && ReferenceEquals(textBox.DataContext, context.Settings.Proxy.ProxyText));

            Assert.True(emailHeader >= 0 && sharePointHeader > emailHeader);
            Assert.True(
                proxyText > emailHeader && proxyText < sharePointHeader,
                "los campos del proxy van dentro de la tarjeta Correo y credenciales, después de sus campos (S37).");
        });
    }

    [Fact]
    public async Task The_output_card_is_named_by_its_pdfs_and_explains_them()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string[] texts = VisibleTexts(context);

        Assert.Contains("Carpeta de PDFs de salida", texts);
        Assert.DoesNotContain("Salida", texts);
        Assert.Contains(OutputCardSentence, texts);
    }

    [Fact]
    public async Task Every_legend_is_plain_short_and_without_internal_words()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string[] texts = VisibleTexts(context);

        foreach (string banned in BannedLegends)
        {
            Assert.DoesNotContain(texts, text => text.Contains(banned, StringComparison.OrdinalIgnoreCase));
        }

        foreach (string step in NumberedSteps)
        {
            Assert.Contains(texts, text => text.Contains(step, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// S50 (A58): la tarjeta de lectura y completado no tiene ninguna acción propia. Configurar y pulsar
    /// Guardar es todo: el proceso que lee, completa y escribe corre desde Ejecución (S51).
    /// </summary>
    [Fact]
    public async Task The_fill_card_has_no_action_of_its_own()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);
            List<FrameworkElement> elements = FindVisualChildren<FrameworkElement>(view).ToList();

            FrameworkElement header = elements
                .OfType<TextBlock>()
                .First(label => ReferenceEquals(label.DataContext, context.Settings.Fill));

            List<Button> buttons = FindVisualChildren<Button>(CardOf(header)).ToList();
            string[] labels = buttons
                .Select(button => button.Content as string)
                .Where(text => !string.IsNullOrEmpty(text))
                .ToArray()!;

            // Los únicos botones de un campo son el lápiz y su «Cancelar»; el de la cabecera sólo pliega la
            // tarjeta. Ninguno es una acción de la sección: la tarjeta no revisa ni escribe nada.
            Assert.DoesNotContain(
                buttons,
                button => ReferenceEquals(button.DataContext, context.Settings.Fill) && button.Content is string);
            Assert.DoesNotContain("Revisar y completar", labels);
            Assert.DoesNotContain("Revisar", labels);
            Assert.DoesNotContain("Escribir", labels);
        });
    }

    /// <summary>Todos los textos que la pantalla muestra, incluidos los de las tarjetas plegadas.</summary>
    private static string[] VisibleTexts(ConfigurationTestContext context)
    {
        string[] captured = [];

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);

            captured = FindVisualChildren<TextBlock>(view)
                .Select(label => label.Text)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .ToArray();
        });

        return captured;
    }

    /// <summary>La tarjeta que contiene la cabecera de una sección, sin depender de su posición.</summary>
    private static DependencyObject CardOf(DependencyObject child)
    {
        DependencyObject? current = child;

        while (current is not null && current is not Wpf.Ui.Controls.Card)
        {
            current = VisualTreeHelper.GetParent(current);
        }

        Assert.NotNull(current);

        return current!;
    }

    private static int IndexOfHeader(List<FrameworkElement> elements, SettingsSectionViewModel section) =>
        elements.FindIndex(
            element => element is TextBlock label
                && label.DataContext is SettingsSectionViewModel owner
                && ReferenceEquals(owner, section));

    private static SettingsView CreateView(ConfigurationTestContext context)
    {
        // A46: las tarjetas arrancan plegadas; la prueba las despliega para ver todos sus controles.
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
    private static void RunOnUiThread(Action body)
    {
        Exception? failure = null;

        Thread thread = new(() =>
        {
            try
            {
                body();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "El hilo de interfaz no terminó a tiempo.");

        if (failure is not null)
        {
            throw failure;
        }
    }
}
