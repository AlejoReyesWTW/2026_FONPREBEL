using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Views;

/// <summary>
/// S103: la pantalla de Ejecución ya no muestra la sección, el contador ni el listado «Envío de correos»; el
/// seguimiento de cada envío queda en Historial. Se conservan el play único, su leyenda y el aviso del doble
/// factor, que no son parte del listado retirado.
/// </summary>
public sealed class EmailProgressPanelViewTests
{
    [Fact]
    public void The_execution_view_has_no_email_send_list_counter_or_panel()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Assert.DoesNotContain(
                VisualTreeSearch.Find<TextBlock>(view),
                text => text.Text == "Envío de correos");

            Assert.DoesNotContain(
                VisualTreeSearch.Find<TextBlock>(view),
                text => BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path.Path
                    == "EmailCounterText");

            Assert.DoesNotContain(
                VisualTreeSearch.Find<ItemsControl>(view),
                list => BindingOperations.GetBinding(list, ItemsControl.ItemsSourceProperty)?.Path.Path
                    == "EmailProgressRows");

            Assert.Null(view.FindName("EmailProgressCard"));
            Assert.Null(view.FindName("EmailCounterText"));
            Assert.Null(view.FindName("EmailProgressList"));
        });
    }

    [Fact]
    public void The_email_progress_panel_type_and_the_list_properties_are_gone()
    {
        Assert.Null(
            typeof(ExecutionView).Assembly.GetType("FonPrebel.Presentation.Views.Shared.EmailProgressPanel"));

        foreach (string removed in new[]
        {
            "EmailProgressRows",
            "HasEmailRoster",
            "EmailCounterText",
            "EmailSentCount",
            "EmailPendingCount",
        })
        {
            Assert.Null(typeof(ExecutionViewModel).GetProperty(removed, BindingFlags.Public | BindingFlags.Instance));
        }
    }

    [Fact]
    public void The_execution_view_keeps_the_single_play_legend_and_the_two_factor_notice()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            // §2.28 r2: no hay un botón de acción aparte para enviar correos.
            Assert.DoesNotContain(
                VisualTreeSearch.Find<Button>(view),
                candidate => candidate.Content as string == "Enviar correos");

            Assert.DoesNotContain(
                VisualTreeSearch.Find<Button>(view),
                candidate => BindingOperations.GetBinding(candidate, Button.CommandProperty)?.Path.Path
                    == "SendEmailsCommand");

            // §2.28: el play único lleva su leyenda de una línea y su nombre accesible. Con la Fase 5
            // disponible, la leyenda y el nombre accesible los publica `PlayLegend`/`PlayAutomationName`,
            // que eligen entre el informe de notificaciones y la leyenda de siempre.
            Assert.Contains(
                VisualTreeSearch.Find<TextBlock>(view),
                text => BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path.Path
                    == nameof(ExecutionViewModel.PlayLegend));

            Button start = Assert.IsAssignableFrom<Button>(view.FindName("StartButton"));

            Assert.Equal(
                nameof(ExecutionViewModel.PrimaryActionCommand),
                BindingOperations.GetBinding(start, Button.CommandProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.PlayAutomationName),
                BindingOperations.GetBinding(
                    start,
                    System.Windows.Automation.AutomationProperties.NameProperty)?.Path.Path);

            // §2.30 r4: el aviso del doble factor sigue en pantalla aunque el listado se haya retirado.
            TextBlock? notice = VisualTreeSearch.Find<TextBlock>(view)
                .FirstOrDefault(text => text.Text == OutlookSessionService.TwoFactorNotice);

            Assert.NotNull(notice);
            Assert.Equal(
                nameof(ExecutionViewModel.ShowsTwoFactorNotice),
                BindingOperations.GetBinding(notice!, TextBlock.VisibilityProperty)?.Path.Path);

            FrameworkElement? noticeBar = view.FindName("TwoFactorNoticeBar") as FrameworkElement;

            Assert.NotNull(noticeBar);
            Assert.Equal(
                nameof(ExecutionViewModel.ShowsTwoFactorNotice),
                BindingOperations.GetBinding(noticeBar!, UIElement.VisibilityProperty)?.Path.Path);
        });

        // §2.9.3 r2: la leyenda literal de «sin correo» sigue saliendo en la leyenda del play.
        using ExecutionViewModel screen = new(new ConfigurationReadinessGate());
        Assert.True(screen.ShowsMissingEmailLegend);
        Assert.Equal(EmailSettingsViewModel.MissingEmailLegend, screen.MissingEmailLegendText);
    }
}
