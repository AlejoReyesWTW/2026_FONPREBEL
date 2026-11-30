using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// S52 (A63): la tarjeta de archivos de Conexiones dice dónde están alojados —«Archivos alojados en:
/// local» o «Archivos alojados en: SharePoint»— y la expresión «Servidor de archivos» no queda en ningún
/// texto visible de la pantalla. El modo lo decide el dato cargado: con tenant ID y client ID de
/// SharePoint el destino es SharePoint; sin ellos es local.
/// </summary>
public sealed class ConnectionsFileHostTitleTests
{
    private const string RetiredLabel = "Servidor de archivos";

    /// <summary>Sin datos de SharePoint cargados el destino es local, y el archivo no se llama «servidor».</summary>
    [Fact]
    public async Task Without_sharepoint_data_the_file_card_says_the_files_are_local()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = FileCardOf(viewModel);

        Assert.Equal("Archivos alojados en: local", card.Title);
        Assert.True(card.IsLocalHosted);
        Assert.False(card.IsSharePointHosted);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        Assert.Equal("Archivos alojados en: local", card.Title);
        Assert.True(card.IsLocalHosted);
        Assert.False(card.IsSharePointHosted);
    }

    /// <summary>
    /// Con tenant ID y client ID cargados el destino es SharePoint, y el rótulo sigue a la configuración
    /// guardada en el mismo ciclo del rechequeo, sin reiniciar.
    /// </summary>
    [Fact]
    public async Task With_tenant_and_client_the_file_card_says_the_files_are_in_sharepoint()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = FileCardOf(viewModel);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);
        Assert.Equal("Archivos alojados en: local", card.Title);

        await context.SetRouteAsync(AppConfigurationKeys.SharePointTenantId, "tenant-de-prueba");
        await context.SetRouteAsync(AppConfigurationKeys.SharePointClientId, "client-de-prueba");

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        Assert.Equal("Archivos alojados en: SharePoint", card.Title);
        Assert.True(card.IsSharePointHosted);
        Assert.False(card.IsLocalHosted);
    }

    /// <summary>Sólo los dos datos juntos cambian el modo: con uno solo el destino sigue siendo local.</summary>
    [Fact]
    public async Task A_single_sharepoint_datum_keeps_the_files_local()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));
        await context.SetRouteAsync(AppConfigurationKeys.SharePointTenantId, "tenant-de-prueba");

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        Assert.Equal("Archivos alojados en: local", FileCardOf(viewModel).Title);
    }

    /// <summary>El ícono del alojamiento es una carpeta para local y una nube para SharePoint (S52).</summary>
    [Fact]
    public async Task The_host_icon_is_a_folder_for_local_files_and_a_cloud_for_sharepoint()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);
        Assert.Equal("\uE8B7", VisibleHostIcon(viewModel));

        await context.SetRouteAsync(AppConfigurationKeys.SharePointTenantId, "tenant-de-prueba");
        await context.SetRouteAsync(AppConfigurationKeys.SharePointClientId, "client-de-prueba");
        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        Assert.Equal("\uE753", VisibleHostIcon(viewModel));
    }

    /// <summary>La tarjeta de correo conserva su rótulo de siempre: el cambio es sólo del destino de archivos.</summary>
    [Fact]
    public void The_email_card_keeps_its_name_and_has_no_host_icon()
    {
        using ConnectionProbeTestContext context = new();
        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);

        ConnectionTargetViewModel card = Assert.Single(viewModel.Targets, target => target.TargetKey == "email");

        Assert.Equal("Correo", card.TargetName);
        Assert.Equal("Correo", card.Title);
        Assert.False(card.IsSharePointHosted);
        Assert.False(card.IsLocalHosted);
    }

    [Fact]
    public async Task No_visible_text_in_the_connections_screen_says_servidor_de_archivos()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        List<string> visible = new()
        {
            viewModel.Title,
            viewModel.Description,
            viewModel.AutoCheckText,
            viewModel.LastReviewText,
        };

        foreach (ConnectionTargetViewModel card in viewModel.Targets)
        {
            visible.Add(card.Title);
            visible.Add(card.TargetName);
            visible.Add(card.StatusText);
            visible.Add(card.LastAttemptText);
            visible.Add(card.ReasonText);
            visible.Add(card.MiniLogText);
            visible.Add(card.EmptyLogText);

            Assert.NotEqual(RetiredLabel, card.TargetName);
        }

        StaTest.Run(() =>
        {
            ConnectionsView view = new() { DataContext = viewModel };

            view.Measure(new Size(1180, 760));
            view.Arrange(new Rect(0, 0, 1180, 760));
            view.UpdateLayout();

            visible.AddRange(RenderedTexts(view));
        });

        Assert.All(
            visible,
            text => Assert.DoesNotContain(RetiredLabel, text, StringComparison.OrdinalIgnoreCase));
    }

    private static ConnectionTargetViewModel FileCardOf(ConnectionsViewModel viewModel) =>
        Assert.Single(viewModel.Targets, target => target.TargetKey == FileServerConnectionProbe.Key);

    /// <summary>
    /// Ícono de alojamiento que la vista deja a la vista: uno por tarjeta de archivos y nunca los dos a la
    /// vez. Se reconocen por su descripción, porque el control copiable trae su propio ícono.
    /// </summary>
    private static string VisibleHostIcon(ConnectionsViewModel viewModel) =>
        StaTest.Run(() =>
        {
            ConnectionsView view = new() { DataContext = viewModel };

            view.Measure(new Size(1180, 760));
            view.Arrange(new Rect(0, 0, 1180, 760));
            view.UpdateLayout();

            // El glifo va en un TextBlock con la fuente de íconos de Windows: la fuente de WPF-UI no
            // trae carpeta ni nube y dejaba el lugar vacío sin error (S52).
            List<TextBlock> hostIcons = HostIconGlyphs(view)
                .Where(icon => icon.ToolTip is "Archivos en el equipo" or "Archivos en SharePoint")
                .ToList();

            // Cada tarjeta instancia los dos íconos y los deja colapsados: a la vista queda uno solo.
            TextBlock visible = Assert.Single(hostIcons, icon => icon.Visibility == Visibility.Visible);

            return visible.Text;
        });

    private static IEnumerable<TextBlock> HostIconGlyphs(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is TextBlock text && text.FontFamily.Source.Contains("Segoe", StringComparison.Ordinal))
            {
                yield return text;
            }

            foreach (TextBlock descendant in HostIconGlyphs(child))
            {
                yield return descendant;
            }
        }
    }


    /// <summary>Monitor real con las dos sondas, sobre la base temporal de la prueba.</summary>
    private static ConnectionMonitor CreateMonitor(ConnectionProbeTestContext context, StepConnectionMonitorDelay delay) =>
        new(
            [new FileServerConnectionProbe(context.ConfigurationStore), context.CreateEmailProbe()],
            context.ConfigurationStore,
            delay,
            NullLogger<ConnectionMonitor>.Instance);


    /// <summary>Todo el texto visible de la pantalla, para comprobar que un rótulo retirado no quedó en ningún lado.</summary>
    private static IReadOnlyList<string> RenderedTexts(DependencyObject root)
    {
        List<string> texts = [];

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is TextBlock block &&
                block.Visibility == Visibility.Visible &&
                !string.IsNullOrWhiteSpace(block.Text))
            {
                texts.Add(block.Text);
            }

            texts.AddRange(RenderedTexts(child));
        }

        return texts;
    }

}
