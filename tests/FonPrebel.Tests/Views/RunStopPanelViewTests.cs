using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Views;

/// <summary>
/// T15 / S67 (§2.27 «Las dos paradas»): la pantalla de Ejecución ofrece los dos botones distintos —«Cancelar y
/// deshacer» y «Detener aquí»—, cada uno con su comando y sus etiquetas, y cada modal tiene las etiquetas claras
/// que dicen qué confirma cada botón.
/// </summary>
public sealed class RunStopPanelViewTests
{
    [Fact]
    public void The_execution_view_carries_the_two_stop_buttons_wired_to_their_commands()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Assert.NotNull(VisualTreeSearch.Find<RunStopPanel>(view).SingleOrDefault());

            RunStopPanel panel = new() { DataContext = viewModel };

            panel.Measure(new Size(960, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, 960, panel.DesiredSize.Height));
            panel.UpdateLayout();

            Wpf.Ui.Controls.Button cancel = Assert.IsType<Wpf.Ui.Controls.Button>(
                panel.FindName("CancelButton"));
            Wpf.Ui.Controls.Button stopHere = Assert.IsType<Wpf.Ui.Controls.Button>(
                panel.FindName("StopHereButton"));

            Assert.Equal(
                nameof(ExecutionViewModel.CancelCommand),
                BindingOperations.GetBinding(cancel, ButtonBase.CommandProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.CanCancel),
                BindingOperations.GetBinding(cancel, UIElement.IsEnabledProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.ShowsCancelAction),
                BindingOperations.GetBinding(cancel, UIElement.VisibilityProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.CancelActionText),
                BindingOperations.GetBinding(cancel, ContentControl.ContentProperty)?.Path.Path);

            Assert.Equal(
                nameof(ExecutionViewModel.StopHereCommand),
                BindingOperations.GetBinding(stopHere, ButtonBase.CommandProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.CanStopHere),
                BindingOperations.GetBinding(stopHere, UIElement.IsEnabledProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.ShowsStopHereAction),
                BindingOperations.GetBinding(stopHere, UIElement.VisibilityProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.StopHereActionText),
                BindingOperations.GetBinding(stopHere, ContentControl.ContentProperty)?.Path.Path);

            // Los dos nombres son distintos y cada uno dice qué hace.
            Assert.Equal("Cancelar y deshacer", viewModel.CancelActionText);
            Assert.Equal("Detener aquí", viewModel.StopHereActionText);
            Assert.NotEqual(viewModel.CancelActionText, viewModel.StopHereActionText);
        });
    }

    [Fact]
    public void Each_stop_modal_has_its_own_labels_and_says_what_it_keeps_or_undoes()
    {
        Assert.Equal("Cancelar y deshacer", ExecutionViewModel.CancelConfirmationTitle);
        Assert.Equal("Sí, cancelar y deshacer", ExecutionViewModel.CancelConfirmLabel);
        Assert.Equal("No, seguir", ExecutionViewModel.CancelDeclineLabel);
        Assert.Contains("no se pueden desenviar", ExecutionViewModel.CancelConfirmationMessage, StringComparison.Ordinal);

        Assert.Equal("Detener aquí", ExecutionViewModel.StopHereConfirmationTitle);
        Assert.Equal("Sí, detener aquí", ExecutionViewModel.StopHereConfirmLabel);
        Assert.Equal("No, seguir", ExecutionViewModel.StopHereDeclineLabel);
        Assert.Contains("No se borra ni se mueve nada", ExecutionViewModel.StopHereConfirmationMessage, StringComparison.Ordinal);
        Assert.Contains("TERMINADO_POR_ANALISTA", ExecutionViewModel.StopHereConfirmationMessage, StringComparison.Ordinal);
        Assert.Contains("Terminado por el analista", ExecutionViewModel.StopHereConfirmationMessage, StringComparison.Ordinal);
    }
}
