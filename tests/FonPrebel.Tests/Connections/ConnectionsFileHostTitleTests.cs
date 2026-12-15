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
/// S52 (A63) y S68: la tarjeta de archivos de Conexiones dice que los archivos están en local —con su ícono
/// de carpeta— y la expresión «Servidor de archivos» no queda en ningún texto visible. En la 1.0.0 las rutas
/// son locales: aunque una base vieja conserve filas de SharePoint, la sonda y la tarjeta informan local.
/// </summary>
public sealed class ConnectionsFileHostTitleTests
{
    private const string RetiredLabel = "Servidor de archivos";

    [Fact]
    public async Task Without_old_rows_the_file_card_says_the_files_are_local()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = FileCardOf(viewModel);

        Assert.Equal("Archivos alojados en: local", card.Title);
        Assert.True(card.IsLocalHosted);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        Assert.Equal("Archivos alojados en: local", card.Title);
        Assert.True(card.IsLocalHosted);
    }

    [Fact]
    public async Task With_old_sharepoint_rows_the_probe_and_the_file_card_stay_local()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));
        await SetOldSharePointRowsAsync(context);

        ConnectionProbeResult probe = await context.CreateFileProbe().ProbeAsync();

        Assert.Equal(ConnectionHosting.Local, probe.Hosting);

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = FileCardOf(viewModel);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        Assert.Equal("Archivos alojados en: local", card.Title);
        Assert.True(card.IsLocalHosted);
    }

    [Fact]
    public async Task The_host_icon_is_a_folder_for_local_files_even_with_old_sharepoint_rows()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));
        await SetOldSharePointRowsAsync(context);

        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);

        await monitor.CheckNowAsync(FileServerConnectionProbe.Key).ConfigureAwait(true);

        Assert.Equal("\uE8B7", VisibleHostIcon(viewModel));
    }

    [Fact]
    public void The_cloud_icon_is_gone_from_the_file_card()
    {
        using ConnectionProbeTestContext context = new();
        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(context, delay);
        using ConnectionsViewModel viewModel = new(monitor);

        IReadOnlyList<string?> tooltips = StaTest.Run(() =>
        {
            ConnectionsView view = CreateView(viewModel);

            return HostIconGlyphs(view)
                .Select(icon => icon.ToolTip as string)
                .ToArray();
        });

        Assert.DoesNotContain("Archivos en SharePoint", tooltips);
        Assert.Contains("Archivos en el equipo", tooltips);
    }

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
        Assert.False(card.IsLocalHosted);
    }

    [Fact]
    public async Task No_visible_text_in_the_connections_screen_mentions_sharepoint_or_servidor_de_archivos()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetRouteAsync(AppConfigurationKeys.ConsolidadoPath, context.CreateFile("base.xlsx"));
        await SetOldSharePointRowsAsync(context);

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
            ConnectionsView view = CreateView(viewModel);

            visible.AddRange(RenderedTexts(view));
        });

        Assert.All(
            visible,
            text => Assert.DoesNotContain(RetiredLabel, text, StringComparison.OrdinalIgnoreCase));
        Assert.All(
            visible,
            text => Assert.DoesNotContain("SharePoint", text, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task SetOldSharePointRowsAsync(ConnectionProbeTestContext context)
    {
        await context.SetLegacyRowAsync("SharePoint.TenantId", "tenant-viejo");
        await context.SetLegacyRowAsync("SharePoint.ClientId", "client-viejo");
    }

    private static ConnectionTargetViewModel FileCardOf(ConnectionsViewModel viewModel) =>
        Assert.Single(viewModel.Targets, target => target.TargetKey == FileServerConnectionProbe.Key);

    private static ConnectionsView CreateView(ConnectionsViewModel viewModel)
    {
        ConnectionsView view = new() { DataContext = viewModel };

        view.Measure(new Size(1180, 760));
        view.Arrange(new Rect(0, 0, 1180, 760));
        view.UpdateLayout();

        return view;
    }

    /// <summary>
    /// Ícono de alojamiento que la vista deja a la vista: se reconoce por su descripción, porque el control
    /// copiable trae su propio ícono.
    /// </summary>
    private static string VisibleHostIcon(ConnectionsViewModel viewModel) =>
        StaTest.Run(() =>
        {
            ConnectionsView view = CreateView(viewModel);

            // El glifo va en un TextBlock con la fuente de íconos de Windows (S52).
            List<TextBlock> hostIcons = HostIconGlyphs(view)
                .Where(icon => icon.ToolTip as string == "Archivos en el equipo")
                .ToList();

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
