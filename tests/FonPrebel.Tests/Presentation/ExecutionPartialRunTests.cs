using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Execution;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S55 (A65) en la pantalla Ejecución: un grupo con incongruencia ya no detiene la corrida. La PLANILLA se
/// escribe con los grupos sanos y el resultado y la confirmación dicen cuántos grupos se completan y cuántos
/// quedan sin tocar. Si ningún grupo se puede completar, no se escribe nada y el motivo se muestra, como antes.
/// </summary>
/// <remarks>
/// Todas las pruebas usan dobles: ningún libro real se abre ni se escribe.
/// </remarks>
public sealed class ExecutionPartialRunTests
{
    private const string PlanillaPath = RunFixture.PlanillaPath;

    /// <summary>
    /// A65: con un grupo sin tocar y el resto sano, se escribe una sola vez y el resultado dice en cuántos grupos
    /// quedó completa la PLANILLA y cuántos no se tocaron.
    /// </summary>
    [Fact]
    public async Task A_conflicted_group_does_not_stop_the_write_of_the_healthy_groups()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [new PlanillaFillConflict(8, "CUOTA MENSUAL", "99", "10")],
            [])
        {
            Groups = 5,
            UntouchedGroups =
            [
                new PlanillaFillUntouchedGroup(8, "15376284", "23148", 2, "La PLANILLA ya trae escrito otro valor en este grupo"),
                new PlanillaFillUntouchedGroup(12, "87654321", "777", 1, "No se encontró la fila en la BASE"),
            ],
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.Writer.ApplyCalls);
        Assert.Equal(PlanillaPath, fixture.Writer.LastPath);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Equal(
            "La PLANILLA quedó completa en 3 de 5 grupos. 2 grupos no se tocaron: revise el apartado de Logs.",
            fixture.Execution.RunResultText);
    }

    /// <summary>
    /// S55: si ningún grupo se puede completar no se escribe nada —ni se pregunta— y la pantalla muestra el
    /// motivo, como antes.
    /// </summary>
    [Fact]
    public async Task Nothing_is_written_when_every_group_is_left_untouched()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [],
            [],
            [],
            [],
            [new PlanillaFillConflict(3, "CUOTA MENSUAL", "99", "10")],
            [])
        {
            Groups = 1,
            UntouchedGroups = [new PlanillaFillUntouchedGroup(3, "8266638", "900001168884", 1, "otro valor")],
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(0, fixture.Dialog.RequestCount);
        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);
        Assert.True(fixture.Execution.HasRunReport);
        Assert.Contains("conflicto", fixture.Execution.RunReportText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No se escribió nada", fixture.Execution.RunResultText, StringComparison.Ordinal);
        Assert.Contains("Logs", fixture.Execution.RunResultText, StringComparison.Ordinal);
    }

    /// <summary>
    /// S55: la confirmación previa dice cuántos grupos se completan y cuántos quedan sin tocar, y el resultado
    /// lo repite con la cantidad en singular bien escrita.
    /// </summary>
    [Fact]
    public async Task The_confirmation_says_how_many_groups_are_completed_and_how_many_stay_untouched()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            [])
        {
            Groups = 3,
            UntouchedGroups = [new PlanillaFillUntouchedGroup(8, "15376284", "23148", 1, "otro valor")],
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string message = fixture.Dialog.LastMessage;

        Assert.Contains("Grupos que se completan: 2 de 3", message, StringComparison.Ordinal);
        Assert.Contains("Grupos que quedan sin tocar: 1", message, StringComparison.Ordinal);
        Assert.Equal(
            "La PLANILLA quedó completa en 2 de 3 grupos. 1 grupo no se tocó: revise el apartado de Logs.",
            fixture.Execution.RunResultText);
    }

    /// <summary>
    /// Con todos los grupos sanos el resultado es el de siempre: la corrida completa, sin grupos sin tocar.
    /// </summary>
    [Fact]
    public async Task A_run_with_every_group_healthy_reports_the_same_as_before()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            [])
        {
            Groups = 1,
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.Writer.ApplyCalls);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Equal(ExecutionNotices.RunCompletedOutcome, fixture.Execution.RunResultText);
        Assert.DoesNotContain("sin tocar", fixture.Dialog.LastMessage, StringComparison.Ordinal);
    }
}
