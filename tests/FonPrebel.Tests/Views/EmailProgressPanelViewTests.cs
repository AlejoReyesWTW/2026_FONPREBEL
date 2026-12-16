using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Views;

/// <summary>
/// T14 y S84 (§2.30 r10, r13 y §2.28 r2-r4): la vista de Ejecución muestra el panel del envío con la leyenda
/// literal de «sin correo», el aviso del doble factor, la lista de jubilados y el contador, sin un botón
/// «Enviar correos» aparte: el play único es el que envía y su leyenda de una línea dice qué autoriza.
/// </summary>
public sealed class EmailProgressPanelViewTests
{
    [Fact]
    public void The_execution_view_carries_the_progress_panel_and_no_separate_send_button()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Assert.NotNull(VisualTreeSearch.Find<EmailProgressPanel>(view).SingleOrDefault());

            // §2.28 r2: no hay un botón de acción aparte para enviar correos.
            Assert.DoesNotContain(
                VisualTreeSearch.Find<Button>(view),
                candidate => candidate.Content as string == "Enviar correos");

            Assert.DoesNotContain(
                VisualTreeSearch.Find<Button>(view),
                candidate => BindingOperations.GetBinding(candidate, Button.CommandProperty)?.Path.Path
                    == "SendEmailsCommand");

            // §2.28: el play único lleva su leyenda de una línea y su nombre accesible.
            Assert.Contains(
                VisualTreeSearch.Find<TextBlock>(view),
                text => BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path.Path
                    == nameof(ExecutionViewModel.PrimaryActionLegend));

            Button start = Assert.IsAssignableFrom<Button>(view.FindName("StartButton"));

            Assert.Equal(
                nameof(ExecutionViewModel.PrimaryActionCommand),
                BindingOperations.GetBinding(start, Button.CommandProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.PrimaryActionAutomationName),
                BindingOperations.GetBinding(
                    start,
                    System.Windows.Automation.AutomationProperties.NameProperty)?.Path.Path);

            TextBlock? legend = VisualTreeSearch.Find<TextBlock>(view)
                .FirstOrDefault(text => text.Text == EmailSettingsViewModel.MissingEmailLegend);

            Assert.NotNull(legend);
            Assert.Equal(Visibility.Visible, legend!.Visibility);
            Assert.Equal(
                nameof(ExecutionViewModel.ShowsMissingEmailLegend),
                BindingOperations.GetBinding(legend, TextBlock.VisibilityProperty)?.Path.Path);

            TextBlock? notice = VisualTreeSearch.Find<TextBlock>(view)
                .FirstOrDefault(text => text.Text == OutlookSessionService.TwoFactorNotice);

            Assert.NotNull(notice);
            Assert.Equal(
                nameof(ExecutionViewModel.ShowsTwoFactorNotice),
                BindingOperations.GetBinding(notice!, TextBlock.VisibilityProperty)?.Path.Path);

            Assert.Contains(
                VisualTreeSearch.Find<TextBlock>(view),
                text => BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path.Path
                    == nameof(ExecutionViewModel.EmailCounterText));

            Assert.Contains(
                VisualTreeSearch.Find<ItemsControl>(view),
                list => BindingOperations.GetBinding(list, ItemsControl.ItemsSourceProperty)?.Path.Path
                    == nameof(ExecutionViewModel.EmailProgressRows));
        });
    }
}
