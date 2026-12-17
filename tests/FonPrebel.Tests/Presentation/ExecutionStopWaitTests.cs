using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Outlook;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// B5 (corrección del verificador independiente, S67 y §2.30 r12): las dos paradas —«Detener aquí» y «Cancelar y
/// deshacer»— cancelan de inmediato la espera de sesión o de doble factor, así la tanda termina sola en vez de
/// quedarse esperando para siempre, y los botones no se ocultan mientras la parada todavía no se atendió.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionStopWaitTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stopping_cancels_a_blocked_session_wait_and_the_batch_ends(bool stopHere)
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");

        // La comprobación de sesión se queda esperando sin tope, como el doble factor de Outlook (§2.30 r4).
        fixture.EmailSession.WaitUntilCancelled();
        fixture.Dialog.StopResponse = true;

        Task<bool> running = fixture.Execution.SendEmailsAsync();

        await fixture.EmailSession.WaitStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        if (stopHere)
        {
            fixture.Execution.StopHereCommand.Execute(null);
        }
        else
        {
            fixture.Execution.CancelCommand.Execute(null);
        }

        Task finished = await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(10)));

        Assert.True(
            finished == running,
            "la parada tenía que cancelar la espera de sesión y dejar que la tanda termine sola");

        Assert.False(await running);
        Assert.Equal(0, fixture.EmailBrowser.SendCalls);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        PhaseExecution phase4 = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 4);

        Assert.Equal(
            stopHere ? "TERMINADO_POR_ANALISTA" : "CANCELADO_POR_ANALISTA",
            batch.Status.ToString());
        Assert.Equal(PhaseStatus.CANCELADA, phase4.Status);

        // Con la parada ya atendida, los dos botones quedan ocultos y el play vuelve a estar disponible.
        Assert.False(fixture.Execution.ShowsStopHereAction);
        Assert.False(fixture.Execution.ShowsCancelAction);
        Assert.True(fixture.Execution.CanStart);
    }

    [Fact]
    public void The_stop_buttons_stay_visible_while_the_stop_has_not_been_honoured()
    {
        using ExecutionViewModel screen = new(
            new ConfigurationReadinessGate(),
            outlookSession: new FakeOutlookSessionService());

        screen.IsRunning = true;
        screen.IsCancelRequested = true;

        // La parada pedida todavía no se atendió: el botón sigue visible, pero ya no se puede volver a pulsar.
        Assert.True(screen.ShowsStopHereAction);
        Assert.True(screen.ShowsCancelAction);
        Assert.False(screen.CanStopHere);
        Assert.False(screen.CanCancel);
    }
}
