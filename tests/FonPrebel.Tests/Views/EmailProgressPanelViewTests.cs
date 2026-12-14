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
/// T14 (§2.30 r10, r13 y §2.28 r3-r4): la vista de Ejecución muestra el panel del envío, con el botón
/// «Enviar correos», la leyenda literal de «sin correo», el aviso del doble factor, la lista de jubilados y el
/// contador, todos cableados al ViewModel.
/// </summary>
public sealed class EmailProgressPanelViewTests
{
    [Fact]
    public void The_execution_view_carries_the_send_button_the_legend_and_the_progress_panel()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Assert.NotNull(VisualTreeSearch.Find<EmailProgressPanel>(view).SingleOrDefault());

            Button? button = VisualTreeSearch.Find<Button>(view)
                .FirstOrDefault(candidate => candidate.Content as string == "Enviar correos");

            Assert.NotNull(button);
            Assert.NotNull(button!.Command);
            Assert.Equal(
                nameof(ExecutionViewModel.CanSendEmails),
                BindingOperations.GetBinding(button, Button.IsEnabledProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.SendEmailsCommand),
                BindingOperations.GetBinding(button, Button.CommandProperty)?.Path.Path);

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
