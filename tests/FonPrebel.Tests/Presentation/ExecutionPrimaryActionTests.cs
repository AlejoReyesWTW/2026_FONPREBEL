using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views;
using Xunit;
using Card = Wpf.Ui.Controls.Card;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;
using UiButton = Wpf.Ui.Controls.Button;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A95: la pantalla Ejecución tiene **un solo** botón de acción principal, redondo, arriba en el contenido y
/// no en el pie. Con el proceso detenido muestra el play y sirve para iniciar o reanudar —el mismo ícono,
/// distinto tooltip— y mientras corre se convierte en pausa, que sólo pide detenerse en el próximo punto de
/// control. El pie anclado no tiene ningún botón.
/// </summary>
/// <remarks>
/// La pausa nunca interrumpe la escritura: la marca se consulta antes del respaldo y después del reemplazo
/// atómico. Las pruebas de la corrida lo demuestran con los dobles de <see cref="RunFixture"/>.
/// </remarks>
public sealed class ExecutionPrimaryActionTests
{
    /// <summary>
    /// «abajo no quiero botones de nada»: el pie anclado se queda con sus textos y notas, sin una sola acción.
    /// </summary>
    [Fact]
    public void The_anchored_footer_has_no_buttons_at_all()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel execution = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            Border footer = Assert.IsType<Border>(view.FindName("FooterActions"));

            Assert.Empty(VisualTreeSearch.Find<UiButton>(footer));

            // Tampoco un botón de WPF escondido en el pie: no hay acción que la vista pueda pulsar ahí.
            Assert.Empty(VisualTreeSearch.Find<Button>(footer));
        });
    }

    /// <summary>
    /// El botón que el analista describe: redondo, del mismo tamaño que el de antes, sólo el ícono y centrado
    /// arriba del contenido. Ninguna vista decide su forma: la trae del estilo.
    /// </summary>
    [Fact]
    public void The_only_action_of_the_screen_is_one_round_icon_button_centred_on_top()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel execution = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            UiButton button = Assert.IsType<UiButton>(view.FindName("StartButton"));
            Style style = Assert.IsType<Style>(view.FindResource("StartActionButton"));
            ScrollViewer content = Assert.IsType<ScrollViewer>(view.FindName("ContentScroller"));
            Border footer = Assert.IsType<Border>(view.FindName("FooterActions"));

            // Uno solo en toda la pantalla, y es el de la acción principal.
            Assert.Single(VisualTreeSearch.Find<UiButton>(view), candidate => ReferenceEquals(candidate.Style, style));

            // Misma forma que el botón de antes: 72x72, sin relleno, con el ícono centrado.
            Assert.Same(style, button.Style);
            Assert.Equal(72d, button.Width);
            Assert.Equal(72d, button.Height);
            Assert.Equal(new Thickness(0), button.Padding);
            Assert.Equal(HorizontalAlignment.Center, button.HorizontalAlignment);
            Assert.Equal(Visibility.Visible, button.Visibility);
            Assert.Null(BindingOperations.GetBinding(button, UIElement.VisibilityProperty));

            // Ni etiqueta ni píldora: su contenido es sólo el ícono.
            SymbolIcon icon = Assert.IsType<SymbolIcon>(button.Content);
            Assert.Single(VisualTreeSearch.Find<SymbolIcon>(button));
            Assert.Same(icon, Assert.Single(VisualTreeSearch.Find<SymbolIcon>(button)));

            // Arriba: dentro del contenido y fuera del pie anclado.
            Assert.True(VisualTreeSearch.IsInside(button, content), "la acción principal vive en el contenido.");
            Assert.False(VisualTreeSearch.IsInside(button, footer), "la acción principal ya no vive en el pie.");

            // Centrado en su contenedor, no pegado a un borde.
            FrameworkElement parent = Assert.IsAssignableFrom<FrameworkElement>(VisualTreeHelper.GetParent(button));
            double centre = button.TranslatePoint(new Point(button.ActualWidth / 2, 0), parent).X;

            Assert.Equal(parent.ActualWidth / 2, centre, 1);
        });
    }

    /// <summary>
    /// «debe estar en la posición que estaba antes, es decir arriba»: la acción no cuelga de la tarjeta del
    /// estado vacío, así que sigue a la vista cuando la corrida abre su lote.
    /// </summary>
    [Fact]
    public void The_action_does_not_live_inside_the_empty_state_card_and_is_not_hidden_without_a_batch()
    {
        StaTest.Run(() =>
        {
            ConfigurationReadinessGate gate = new();
            gate.Report(true);
            using ExecutionViewModel execution = new(gate);
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            UiButton button = Assert.IsType<UiButton>(view.FindName("StartButton"));
            Card emptyState = Assert.IsType<Card>(view.FindName("EmptyStateCard"));

            Assert.False(VisualTreeSearch.IsInside(button, emptyState), "la acción no puede desaparecer con el lote.");
            Assert.Equal(Visibility.Visible, button.Visibility);
            Assert.True(button.IsEnabled);
        });
    }

    /// <summary>Sin lote que reanudar la única acción inicia la corrida y su tooltip dice qué hace al pulsarla.</summary>
    [Fact]
    public async Task Without_something_to_resume_the_single_play_button_starts_the_run()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);

        Assert.False(fixture.Execution.IsResumeAvailable);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);
        Assert.Equal(SymbolRegular.Play24, fixture.Execution.PrimaryActionSymbol);
        Assert.Equal(fixture.Execution.StartToolTip, fixture.Execution.PrimaryActionToolTip);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        // La misma acción corrió las fases 1 y 2: leyó los dos insumos.
        Assert.Equal(2, fixture.Reader.ReadCalls);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);
    }

    /// <summary>
    /// A98: un lote a medias cargado de la base no es una pausa. El botón queda verde, con el play y habilitado;
    /// la prueba siguiente demuestra que al pulsarlo arranca una corrida nueva y no promete una continuación.
    /// </summary>
    [Fact]
    public async Task With_a_loaded_resumable_batch_and_nothing_running_the_button_is_green_and_enabled()
    {
        using RunFixture fixture = new(stateQuery: new ResumableOnlyQuery());
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.IsResumeAvailable);
        Assert.False(fixture.Execution.IsPausedByAnalyst);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);
        Assert.Equal(SymbolRegular.Play24, fixture.Execution.PrimaryActionSymbol);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.Equal(fixture.Execution.StartToolTip, fixture.Execution.PrimaryActionToolTip);
        Assert.DoesNotContain("reanudar", fixture.Execution.PrimaryActionToolTip, StringComparison.OrdinalIgnoreCase);

        // El lote viejo sigue dicho como texto al lado del estado, no como una promesa del botón.
        Assert.Contains("2026-11-001", fixture.Execution.ResumeTargetText, StringComparison.Ordinal);

        StaTest.Run(() =>
        {
            ExecutionView view = new() { DataContext = fixture.Execution };
            VisualTreeSearch.Realize(view);

            UiButton button = Assert.IsType<UiButton>(view.FindName("StartButton"));

            Assert.True(button.IsEnabled, "con lote reanudable y nada corriendo el botón tiene que estar habilitado.");
            Assert.Equal(SymbolRegular.Play24, Assert.IsType<SymbolIcon>(button.Content).Symbol);
            Assert.Null(BindingOperations.GetBinding(button, UIElement.VisibilityProperty));
        });
    }

    /// <summary>
    /// A98: con un lote listo para reanudar la acción principal no valida la recuperación. La recuperación sigue
    /// disponible en su propio comando, pero el botón redondo no la promete: arranca una corrida nueva.
    /// </summary>
    [Fact]
    public async Task The_play_button_starts_a_new_run_instead_of_pretending_to_resume()
    {
        FakeResumeService resume = new();
        using RunFixture fixture = new(stateQuery: new ResumableOnlyQuery(), resumeService: resume);
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(0, resume.Calls);
        Assert.Equal(2, fixture.Reader.ReadCalls);
    }

    /// <summary>
    /// A98: el amarillo queda reservado para una pausa pedida por el analista en esta sesión. Sin pedirla, el
    /// botón nunca está en pausa; después de pedirla y detenerse en el punto de control, sí.
    /// </summary>
    [Fact]
    public async Task The_paused_state_appears_only_after_the_analyst_asks_to_stop_at_a_checkpoint()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);

        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);
        Assert.False(fixture.Execution.IsPausedByAnalyst);

        fixture.Reader.WhileReading = () => fixture.Execution.PrimaryActionCommand.Execute(null);
        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.IsStopRequested);
        Assert.True(fixture.Execution.IsPausedByAnalyst);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Paused, fixture.Execution.ActionState);
        Assert.Equal(SymbolRegular.Play24, fixture.Execution.PrimaryActionSymbol);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.Equal(fixture.Execution.PrimaryIdleToolTip, fixture.Execution.PrimaryActionToolTip);
    }

    /// <summary>Con el proceso en marcha el ícono es pausa; al pedirla, el botón queda a la espera.</summary>
    [Fact]
    public void While_running_the_single_action_shows_pause_and_asks_to_stop_at_the_next_checkpoint()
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

            UiButton button = Assert.IsType<UiButton>(view.FindName("StartButton"));

            Assert.Equal(ExecutionViewModel.PrimaryActionState.Running, execution.ActionState);
            Assert.Equal(SymbolRegular.Pause24, Assert.IsType<SymbolIcon>(button.Content).Symbol);
            Assert.True(button.IsEnabled, "mientras corre el botón pide la pausa: tiene que poder pulsarse.");
            Assert.Contains("detenga", Assert.IsType<string>(button.ToolTip), StringComparison.OrdinalIgnoreCase);

            button.Command.Execute(null);

            Assert.True(execution.IsStopRequested);
            Assert.False(button.IsEnabled, "ya se pidió la pausa: el botón no se vuelve a pulsar.");
            Assert.Contains("ya pediste", Assert.IsType<string>(button.ToolTip), StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>
    /// Mientras corre, la acción principal es pausa y pulsarla sólo deja la marca: no cancela la lectura ni
    /// escribe nada. La corrida se detiene antes del respaldo, en el punto de control.
    /// </summary>
    [Fact]
    public async Task Pressing_pause_while_reading_only_sets_the_stop_request_and_nothing_is_written()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();
        bool requestedWhileReading = false;

        fixture.Reader.WhileReading = () =>
        {
            Assert.True(fixture.Execution.IsRunning);
            fixture.Execution.PrimaryActionCommand.Execute(null);
            requestedWhileReading = fixture.Execution.IsStopRequested;
        };

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.True(requestedWhileReading, "la marca se pudo pedir mientras la lectura corría.");
        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(0, fixture.Dialog.RequestCount);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Equal(RunPhaseItem.PendingState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("no se escribió nada", fixture.Execution.RunResultText, StringComparison.OrdinalIgnoreCase);
        Assert.False(fixture.Execution.IsRunning);
    }

    /// <summary>
    /// El punto que el encargo pide explícitamente: si la pausa se pide en medio de la escritura, la escritura
    /// no se interrumpe ni se consulta la marca adentro; termina y recién después se atiende el pedido.
    /// </summary>
    [Fact]
    public async Task Pressing_pause_during_the_write_only_sets_the_flag_and_the_write_completes()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();
        bool requestedInsideTheWrite = false;

        fixture.Writer.WhileWriting = () =>
        {
            fixture.Execution.PrimaryActionCommand.Execute(null);
            requestedInsideTheWrite = fixture.Execution.IsStopRequested;

            // La escritura no recibe la marca ni un token: sigue con el plan completo.
            Assert.Equal(1, fixture.Writer.ApplyCalls);
        };

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.True(requestedInsideTheWrite);
        Assert.Equal(1, fixture.Writer.ApplyCalls);
        Assert.Equal(RunFixture.PlanillaPath, fixture.Writer.LastPath);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("quedó completa", fixture.Execution.RunResultText, StringComparison.Ordinal);
        Assert.Contains("después de reemplazar", fixture.Execution.RunResultText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>El habilitado del botón sigue al mismo estado que el ícono: una sola fuente, no dos enlaces.</summary>
    [Fact]
    public void The_enabled_state_of_the_button_hangs_from_the_single_action_state()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel execution = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = execution };
            VisualTreeSearch.Realize(view);

            UiButton button = Assert.IsType<UiButton>(view.FindName("StartButton"));

            Assert.Equal(
                nameof(ExecutionViewModel.PrimaryActionIsEnabled),
                BindingOperations.GetBinding(button, UIElement.IsEnabledProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.PrimaryActionToolTip),
                BindingOperations.GetBinding(button, FrameworkElement.ToolTipProperty)?.Path.Path);
        });
    }

    private static PlanillaFillPlan PlanWithOneCuota() =>
        new([new PlanillaFillValue(3, "CUOTA MENSUAL", "10")], [], [], [], [], []);

    /// <summary>Estado persistido con un lote reanudable y nada en ejecución.</summary>
    private sealed class ResumableOnlyQuery : IBatchStateQuery
    {
        public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(null);

        public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(null);

        public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchSummary>>([]);

        public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<RecoverableExecution?>(
                new RecoverableExecution(1, 1, "2026-11-001", 1, BatchStatus.LISTO_PARA_REANUDAR));

        public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
            int executionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PlanillaRestorePoint?>(null);
    }

    /// <summary>Servicio de recuperación que sólo cuenta cuántas veces se le pidió validar el lote.</summary>
    private sealed class FakeResumeService : IBatchResumeService
    {
        internal int Calls { get; private set; }

        public Task<BatchResumeValidationResult> ValidateAsync(CancellationToken cancellationToken = default)
        {
            Calls++;

            return Task.FromResult(new BatchResumeValidationResult(
                BatchOutcome.Succeeded,
                1,
                "2026-11-001",
                1,
                BatchStatus.LISTO_PARA_REANUDAR,
                null,
                []));
        }
    }
}
