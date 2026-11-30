using System.Windows;
using System.Windows.Controls;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A95: la pantalla Ejecución tiene una sola acción principal, anclada en el pie. Con el proceso detenido
/// muestra el play y sirve para iniciar o reanudar —el mismo ícono, distinto rótulo y tooltip— y mientras
/// corre se convierte en pausa, que sólo pide detenerse en el próximo punto de control. No hay cuadrado de
/// detener porque cancelar el lote no está implementado (B7).
/// </summary>
/// <remarks>
/// La pausa nunca interrumpe la escritura: la marca se consulta antes del respaldo y después del reemplazo
/// atómico. Las pruebas de la corrida lo demuestran con los dobles de <see cref="RunFixture"/>.
/// </remarks>
public sealed class ExecutionPrimaryActionTests
{
    /// <summary>
    /// El caso que el analista perdió: con un lote reanudable y nada corriendo, el botón del pie está
    /// habilitado, muestra el play y su tooltip habla de reanudar. No hay un segundo botón para lo mismo ni un
    /// INICIAR dentro del contenido.
    /// </summary>
    [Fact]
    public async Task With_a_resumable_batch_and_nothing_running_the_single_footer_button_is_ready_to_resume()
    {
        using RunFixture fixture = new(stateQuery: new ResumableOnlyQuery());
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.IsResumeAvailable);

        StaTest.Run(() =>
        {
            ExecutionView view = new() { DataContext = fixture.Execution };
            VisualTreeSearch.Realize(view);

            Button start = Assert.IsAssignableFrom<Button>(view.FindName("StartButton"));
            Border footer = Assert.IsType<Border>(view.FindName("FooterActions"));
            ScrollViewer content = Assert.IsType<ScrollViewer>(view.FindName("ContentScroller"));

            Assert.True(VisualTreeSearch.IsInside(start, footer), "la acción principal vive en el pie anclado.");
            Assert.True(start.IsEnabled, "con lote reanudable y nada corriendo el botón tiene que estar habilitado.");
            Assert.Equal(Visibility.Visible, start.Visibility);

            SymbolIcon icon = Assert.Single(VisualTreeSearch.Find<SymbolIcon>(start));
            Assert.Equal(SymbolRegular.Play24, icon.Symbol);

            string tooltip = Assert.IsType<string>(start.ToolTip);
            Assert.Contains("reanudar", tooltip, StringComparison.OrdinalIgnoreCase);

            // Una sola acción principal a la vista en el pie: la de pausa queda colapsada.
            Assert.Single(PrimaryButtonsOn(view, footer));

            // El contenido ya no tiene su propio INICIAR.
            Assert.DoesNotContain(start, VisualTreeSearch.Find<Button>(content));
            Assert.DoesNotContain(
                VisualTreeSearch.Find<Button>(content),
                button => string.Equals(button.Content as string, "INICIAR", StringComparison.Ordinal));

            // REANUDAR como botón suelto ya no existe y no hay ícono de cuadrado ni de detener.
            Assert.DoesNotContain(
                VisualTreeSearch.Find<Button>(view),
                button => string.Equals(button.Content as string, "REANUDAR", StringComparison.Ordinal));
            Assert.DoesNotContain(
                VisualTreeSearch.Find<SymbolIcon>(view),
                symbol => symbol.Symbol is SymbolRegular.Square24 or SymbolRegular.Stop24);
            Assert.DoesNotContain(
                VisualTreeSearch.Find<Button>(view),
                button => string.Equals(button.Content as string, "CANCELAR", StringComparison.Ordinal));
        });
    }

    /// <summary>Sin lote reanudable la misma acción inicia la corrida y su tooltip dice qué hace al pulsarla.</summary>
    [Fact]
    public async Task Without_something_to_resume_the_same_play_button_starts_the_run()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);

        Assert.False(fixture.Execution.IsResumeAvailable);
        Assert.Equal("INICIAR", fixture.Execution.PrimaryActionLabel);
        Assert.Equal(fixture.Execution.StartToolTip, fixture.Execution.PrimaryIdleToolTip);
        Assert.True(fixture.Execution.PrimaryIdleCommand.CanExecute(null));

        await fixture.Execution.PrimaryIdleCommand.ExecuteAsync(null);

        // La misma acción corrió las fases 1 y 2: leyó los dos insumos.
        Assert.Equal(2, fixture.Reader.ReadCalls);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);
    }

    /// <summary>Con lote reanudable el botón cambia el rótulo y el tooltip, pero no el ícono: sigue siendo play.</summary>
    [Fact]
    public async Task With_something_to_resume_the_label_and_tooltip_speak_of_resuming_and_the_icon_is_the_same()
    {
        using RunFixture fixture = new(stateQuery: new ResumableOnlyQuery());
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("REANUDAR", fixture.Execution.PrimaryActionLabel);
        Assert.Contains("reanudar", fixture.Execution.PrimaryIdleToolTip, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// La misma acción reanuda cuando hay un lote listo: valida la recuperación y no arranca una corrida nueva.
    /// </summary>
    [Fact]
    public async Task The_same_play_button_resumes_instead_of_starting_when_a_batch_can_be_resumed()
    {
        FakeResumeService resume = new();
        using RunFixture fixture = new(stateQuery: new ResumableOnlyQuery(), resumeService: resume);
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryIdleCommand.ExecuteAsync(null);

        Assert.Equal(1, resume.Calls);
        Assert.Equal(0, fixture.Reader.ReadCalls);
        Assert.Equal(0, fixture.Writer.ApplyCalls);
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
            fixture.Execution.RequestStopCommand.Execute(null);
            requestedWhileReading = fixture.Execution.IsStopRequested;
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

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
            fixture.Execution.RequestStopCommand.Execute(null);
            requestedInsideTheWrite = fixture.Execution.IsStopRequested;

            // La escritura no recibe la marca ni un token: sigue con el plan completo.
            Assert.Equal(1, fixture.Writer.ApplyCalls);
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.True(requestedInsideTheWrite);
        Assert.Equal(1, fixture.Writer.ApplyCalls);
        Assert.Equal(RunFixture.PlanillaPath, fixture.Writer.LastPath);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("quedó completa", fixture.Execution.RunResultText, StringComparison.Ordinal);
        Assert.Contains("después de reemplazar", fixture.Execution.RunResultText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Con el proceso en marcha el ícono es pausa; al pedir la pausa el botón queda a la espera.</summary>
    [Fact]
    public void While_running_the_single_footer_action_shows_pause_and_asks_to_stop_at_the_next_checkpoint()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel execution = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = execution };

            execution.IsRunning = true;
            VisualTreeSearch.Realize(view);

            Button start = Assert.IsAssignableFrom<Button>(view.FindName("StartButton"));
            Button pause = Assert.IsAssignableFrom<Button>(view.FindName("PauseButton"));
            Border footer = Assert.IsType<Border>(view.FindName("FooterActions"));

            Assert.Equal(Visibility.Collapsed, start.Visibility);
            Assert.Equal(Visibility.Visible, pause.Visibility);
            Assert.True(VisualTreeSearch.IsInside(pause, footer));
            Assert.True(pause.IsEnabled);
            Assert.Equal(SymbolRegular.Pause24, Assert.Single(VisualTreeSearch.Find<SymbolIcon>(pause)).Symbol);
            Assert.Contains("detenga", Assert.IsType<string>(pause.ToolTip), StringComparison.OrdinalIgnoreCase);

            pause.Command.Execute(null);

            Assert.True(execution.IsStopRequested);
            Assert.False(pause.IsEnabled, "ya se pidió la pausa: el botón no se vuelve a pulsar.");
            Assert.Contains("ya pediste", Assert.IsType<string>(pause.ToolTip), StringComparison.OrdinalIgnoreCase);
            Assert.Single(PrimaryButtonsOn(view, footer));
        });
    }

    private static PlanillaFillPlan PlanWithOneCuota() =>
        new([new PlanillaFillValue(3, "CUOTA MENSUAL", "10")], [], [], [], [], []);

    /// <summary>Los botones del pie que usan el estilo de la acción principal y están a la vista.</summary>
    private static List<Button> PrimaryButtonsOn(ExecutionView view, DependencyObject footer)
    {
        Style primary = Assert.IsType<Style>(view.FindResource("StartActionButton"));

        return VisualTreeSearch
            .Find<Button>(footer)
            .Where(button => ReferenceEquals(button.Style, primary) && button.Visibility == Visibility.Visible)
            .ToList();
    }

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
