using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using Xunit;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;
using UiButton = Wpf.Ui.Controls.Button;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A95: el color del único botón es parte del estado, no decoración. Cuatro estados con su color resuelto:
/// verde vivo cuando se puede dar play, verde opaco cuando falta la configuración mínima, amarillo cuando la
/// corrida quedó en pausa y se puede continuar —con el ícono de play— y verde vivo con pausa mientras corre.
/// </summary>
/// <remarks>
/// El color se mide sobre la superficie ya resuelta del botón, no sobre una propiedad del ViewModel: así la
/// prueba cubre el estilo y no sólo el dato que lo alimenta.
/// </remarks>
public sealed class ExecutionPrimaryActionColorTests
{
    private static readonly Color VividGreen = Color.FromRgb(0x10, 0x7C, 0x10);
    private static readonly Color MutedGreen = Color.FromRgb(0xA9, 0xC3, 0xA9);
    private static readonly Color PausedYellow = Color.FromRgb(0xFF, 0xB9, 0x00);

    [Fact]
    public void With_the_minimum_configuration_complete_the_button_is_vivid_green_with_play()
    {
        StaTest.Run(() =>
        {
            ConfigurationReadinessGate gate = new();
            gate.Report(true);
            using ExecutionViewModel execution = new(gate);
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            UiButton button = ButtonOf(view);

            Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, execution.ActionState);
            Assert.Equal(VividGreen, SurfaceColor(button));
            Assert.Equal(SymbolRegular.Play24, IconOf(button).Symbol);
            Assert.True(button.IsEnabled);
        });
    }

    [Fact]
    public void Without_the_minimum_configuration_the_button_is_muted_green_and_disabled()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel execution = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            UiButton button = ButtonOf(view);

            Assert.Equal(ExecutionViewModel.PrimaryActionState.NotConfigured, execution.ActionState);
            Assert.Equal(MutedGreen, SurfaceColor(button));
            Assert.NotEqual(VividGreen, SurfaceColor(button));
            Assert.Equal(SymbolRegular.Play24, IconOf(button).Symbol);

            // S49: no se puede iniciar, así que el botón está deshabilitado.
            Assert.False(button.IsEnabled);

            // La forma no cambia por estar deshabilitado.
            Assert.Equal(72d, button.Width);
            Assert.Equal(72d, button.Height);
        });
    }

    /// <summary>
    /// A98: un lote que se puede reanudar y quedó cargado de la base no es una pausa pedida por el analista, así
    /// que el botón se queda en verde vivo y conserva el play: apretarlo arranca una corrida nueva.
    /// </summary>
    [Fact]
    public void A_loaded_batch_that_can_be_resumed_keeps_the_button_green()
    {
        StaTest.Run(() =>
        {
            ConfigurationReadinessGate gate = new();
            gate.Report(true);
            using ExecutionViewModel execution = new(gate);
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            execution.IsResumeAvailable = true;
            view.UpdateLayout();

            UiButton button = ButtonOf(view);

            Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, execution.ActionState);
            Assert.Equal(VividGreen, SurfaceColor(button));
            Assert.NotEqual(PausedYellow, SurfaceColor(button));
            Assert.Equal(SymbolRegular.Play24, IconOf(button).Symbol);
            Assert.True(button.IsEnabled, "con lote cargado y nada corriendo se puede dar play.");
        });
    }

    /// <summary>
    /// «cuando se ponga en pausa, el botón cambie a color amarillo»: la pausa que pinta el amarillo es la que el
    /// analista pidió en esta sesión, no un lote a medias leído de la base.
    /// </summary>
    [Fact]
    public void Only_a_pause_requested_by_the_analyst_turns_the_button_yellow()
    {
        StaTest.Run(() =>
        {
            ConfigurationReadinessGate gate = new();
            gate.Report(true);
            using ExecutionViewModel execution = new(gate);
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            execution.IsPausedByAnalyst = true;
            view.UpdateLayout();

            UiButton button = ButtonOf(view);

            Assert.Equal(ExecutionViewModel.PrimaryActionState.Paused, execution.ActionState);
            Assert.Equal(PausedYellow, SurfaceColor(button));
            Assert.Equal(SymbolRegular.Play24, IconOf(button).Symbol);
            Assert.NotEqual(SymbolRegular.Pause24, IconOf(button).Symbol);
            Assert.True(button.IsEnabled, "quedó en pausa: apretarlo es actuar, así que se puede pulsar.");
        });
    }

    [Fact]
    public void While_the_run_is_going_the_button_keeps_the_vivid_green_and_shows_pause()
    {
        StaTest.Run(() =>
        {
            ConfigurationReadinessGate gate = new();
            gate.Report(true);
            using ExecutionViewModel execution = new(gate);
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            execution.IsRunning = true;
            view.UpdateLayout();

            UiButton button = ButtonOf(view);

            Assert.Equal(ExecutionViewModel.PrimaryActionState.Running, execution.ActionState);
            Assert.Equal(SymbolRegular.Pause24, IconOf(button).Symbol);

            // Ni amarillo (que significa «quedaste detenido») ni el verde opaco (que significa «no puedes»).
            Assert.NotEqual(PausedYellow, SurfaceColor(button));
            Assert.NotEqual(MutedGreen, SurfaceColor(button));
        });
    }

    /// <summary>El tooltip sigue la misma matriz: iniciar, reanudar o pedir la pausa, según el estado.</summary>
    [Fact]
    public void The_tooltip_of_the_single_button_follows_the_same_state()
    {
        ConfigurationReadinessGate gate = new();
        gate.Report(true);
        using ExecutionViewModel execution = new(gate);

        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, execution.ActionState);
        Assert.Equal(execution.StartToolTip, execution.PrimaryActionToolTip);
        Assert.Equal("Iniciar el proceso", execution.PrimaryActionAutomationName);

        execution.IsResumeAvailable = true;

        // A98: un lote cargado no cambia el estado ni el tooltip del botón.
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, execution.ActionState);
        Assert.Equal(execution.StartToolTip, execution.PrimaryActionToolTip);

        execution.IsPausedByAnalyst = true;

        Assert.Equal(ExecutionViewModel.PrimaryActionState.Paused, execution.ActionState);
        Assert.Equal(execution.PrimaryIdleToolTip, execution.PrimaryActionToolTip);
        Assert.Contains("bloque B", execution.PrimaryActionToolTip, StringComparison.Ordinal);
        Assert.Equal("Iniciar el proceso", execution.PrimaryActionAutomationName);

        execution.IsRunning = true;

        Assert.Equal(ExecutionViewModel.PrimaryActionState.Running, execution.ActionState);
        Assert.Equal(execution.PauseToolTip, execution.PrimaryActionToolTip);
        Assert.Equal("Pedir que el proceso se detenga", execution.PrimaryActionAutomationName);
    }

    private static UiButton ButtonOf(ExecutionView view) =>
        Assert.IsType<UiButton>(view.FindName("StartButton"));

    private static SymbolIcon IconOf(UiButton button) => Assert.IsType<SymbolIcon>(button.Content);

    /// <summary>El color resuelto de la superficie del botón, ya con los disparadores del estilo aplicados.</summary>
    private static Color SurfaceColor(UiButton button)
    {
        Border surface = Assert.IsType<Border>(button.Template.FindName("Surface", button));

        return Assert.IsType<SolidColorBrush>(surface.Background).Color;
    }
}
