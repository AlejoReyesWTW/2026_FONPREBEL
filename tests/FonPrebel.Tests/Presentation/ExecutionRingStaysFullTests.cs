using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S161 (spec 0.58): terminada una corrida, el tablero de Ejecución se queda con su resultado —los cinco anillos
/// llenos y «100 % de la corrida» si completó, el avance hasta donde llegó si falló o se detuvo, con la fase
/// marcada— y la cabecera sigue mostrando el lote y su estado. Sólo el inicio de una corrida nueva y «Cancelar y
/// deshacer» devuelven los anillos y el progreso a cero.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionRingStaysFullTests
{
    private const string CompleteEmail = "completo@ejemplo.test";

    [Fact]
    public async Task After_a_completed_run_the_five_rings_stay_full_and_the_general_progress_says_100()
    {
        using ExecutionPdfFixture fixture = await CompletedFixtureAsync();
        string code = fixture.BatchCode;

        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(25, general.ClosedCount);
        Assert.Equal(25, general.Total);
        Assert.Equal(100, general.Percent);
        Assert.Equal("100", general.PercentText);

        foreach (ExecutionPhaseItem phase in fixture.Execution.Phases)
        {
            Assert.Equal(phase.Total, phase.ClosedCount);
            Assert.Equal("100", phase.PercentText);
            Assert.Equal("Completada", phase.StatusLabel);
            Assert.NotEqual(ExecutionLabels.NoBatchStatus, phase.StatusLabel);
        }

        // La cabecera sigue mostrando el lote y su estado.
        Assert.True(fixture.Execution.HasBatch);
        Assert.False(fixture.Execution.ShowsEmptyState);
        Assert.Equal(code, fixture.Execution.BatchCode);
        Assert.Equal(ExecutionLabels.BatchStatusLabel(BatchStatus.COMPLETADO), fixture.Execution.BatchStatusText);
        Assert.True(fixture.Execution.IsNewRunOffered);
    }

    [Fact]
    public async Task The_completed_run_stays_full_on_the_board_after_a_refresh_and_after_leaving_and_coming_back()
    {
        using ExecutionPdfFixture fixture = await CompletedFixtureAsync();
        string code = fixture.BatchCode;

        // Salir de la sección y volver: la vista se desactiva y se activa, que es un refresco completo.
        fixture.Execution.Deactivate();
        fixture.Execution.Activate();
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(25, general.ClosedCount);
        Assert.Equal(100, general.Percent);
        Assert.Equal("100", general.PercentText);
        Assert.All(fixture.Execution.Phases, phase =>
        {
            Assert.Equal(phase.Total, phase.ClosedCount);
            Assert.Equal("100", phase.PercentText);
            Assert.Equal("Completada", phase.StatusLabel);
            Assert.NotEqual(ExecutionLabels.NoBatchStatus, phase.StatusLabel);
        });
        Assert.True(fixture.Execution.HasBatch);
        Assert.Equal(code, fixture.Execution.BatchCode);
        Assert.Equal(ExecutionLabels.BatchStatusLabel(BatchStatus.COMPLETADO), fixture.Execution.BatchStatusText);
    }

    [Fact]
    public async Task Pressing_new_run_keeps_the_finished_run_on_the_board_until_the_next_run_starts()
    {
        using ExecutionPdfFixture fixture = await CompletedFixtureAsync();

        Assert.True(fixture.Execution.IsNewRunOffered);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        // «Nueva ejecución» solo vuelve a validar el arranque: el resultado de la corrida terminada sigue a la vista.
        Assert.False(fixture.Execution.IsNewRunOffered);
        Assert.Equal(25, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal("100", fixture.Execution.RunProgress.PercentText);
        Assert.True(fixture.Execution.CanStart);
        Assert.Equal(ExecutionNotices.StartActionLegend, fixture.Execution.PrimaryLegendText);
    }

    [Fact]
    public async Task Starting_a_new_run_after_a_finished_one_restarts_the_board_from_zero()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        RunProgress finished = fixture.Execution.RunProgress;

        Assert.Equal(16, finished.ClosedCount);
        Assert.Equal("64", finished.PercentText);

        bool sameProgressObject = true;
        int closedWhileWriting = -1;
        int phase1WhileWriting = -1;
        int phase2WhileWriting = -1;
        string percentWhileWriting = string.Empty;
        fixture.Writer.WhileWriting = () =>
        {
            RunProgress writing = fixture.Execution.RunProgress;

            sameProgressObject = ReferenceEquals(finished, writing);
            closedWhileWriting = writing.ClosedCount;
            phase1WhileWriting = writing.For(1).ClosedCount;
            phase2WhileWriting = writing.For(2).ClosedCount;
            percentWhileWriting = writing.PercentText;
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        // La corrida nueva parte de cero y cuenta solo lo suyo: la fase 1 con sus cuatro partes cerradas hasta la
        // escritura y la fase 2 con tres.
        Assert.False(sameProgressObject);
        Assert.Equal(7, closedWhileWriting);
        Assert.Equal(4, phase1WhileWriting);
        Assert.Equal(3, phase2WhileWriting);
        Assert.Equal("28", percentWhileWriting);
    }

    [Fact]
    public async Task After_a_failed_run_the_board_keeps_the_progress_reached_and_marks_the_failed_phase()
    {
        using StaleExecutionFixture fixture = new();
        fixture.Writer.Failure = new WorkbookWriteException(
            "la verificación posterior no coincidió con lo que se escribió.");

        await fixture.RunAsync();

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);

        RunProgress general = fixture.Execution.RunProgress;

        // El avance hasta donde llegó no es un 0 % falso: la fase 1 completa y la fase 2 con lo que alcanzó a hacer
        // antes de caer.
        Assert.Equal(5, general.For(1).ClosedCount);
        Assert.Equal(3, general.For(2).ClosedCount);
        Assert.Equal(8, general.ClosedCount);
        Assert.Equal(32, general.Percent);
        Assert.Equal("32", general.PercentText);
        Assert.Equal("Completada", fixture.Execution.Phases[0].StatusLabel);
        Assert.Equal("Fallida", fixture.Execution.Phases[1].StatusLabel);
        Assert.All(fixture.Execution.Phases.Skip(2), phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal("Pendiente", phase.StatusLabel);
        });

        // Al recargar la pantalla sigue igual: no baja a la foto del lote ni vuelve a cero.
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(8, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(3, fixture.Execution.RunProgress.For(2).ClosedCount);
        Assert.Equal("32", fixture.Execution.RunProgress.PercentText);
        Assert.Equal("Fallida", fixture.Execution.Phases[1].StatusLabel);
    }

    /// <summary>
    /// Una corrida que llegó al final —fases 1 a 3, envío del correo y el informe de la fase 5 que cierra el lote—
    /// tal como la corre el analista: un clic en el play cuando el lote espera el envío.
    /// </summary>
    private static async Task<ExecutionPdfFixture> CompletedFixtureAsync()
    {
        ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        return fixture;
    }
}
