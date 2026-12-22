using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S86 (spec 0.38, §2.28 r2): después de que la fase 4 terminó con destinatarios FALLIDO enviables, el play único
/// pasa a decir «Reintentar envíos fallidos» y al pulsarlo ejecuta una tanda nueva sólo con esos FALLIDO; los
/// ENVIADO no se reenvían, los omitidos no entran y las fases 1-3 no se rehacen.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionRetryFailedTests
{
    private const string CompleteEmail = "completo@ejemplo.test";
    private const string RetryEmail = "reintento@ejemplo.test";
    private const string FailedCedula = "2000001";
    private const string WithoutPdfCedula = "2000002";
    private const string WithoutEmailCedula = "2000003";

    [Fact]
    public async Task After_a_pass_with_a_failed_recipient_the_second_attempt_is_automatic_and_the_retry_button_is_enabled()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        // S145: dos intentos del fallido —el de la tanda y el segundo automático— sin pulsar nada.
        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.True(fixture.Execution.ShowsRetryFailedButton);
        Assert.True(fixture.Execution.CanRetryFailedSends);
        Assert.True(fixture.Execution.RetryFailedSendsCommand.CanExecute(null));
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PrimaryActionLegend);
        Assert.Equal("Reintentar envíos fallidos: 1 fallido. Reenviar puede duplicar un correo que quizá ya salió.", fixture.Execution.RetryFailedLegend);
        Assert.Equal(
            SendStatus.FALLIDO,
            (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);
        Assert.Equal(2, (await fixture.ReadRecipientAsync(FailedCedula)).SendAttemptCount);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula)).SendStatus);
    }

    [Fact]
    public async Task Pressing_retry_sends_only_the_failed_ones_without_resent_confirmed_or_omitted()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        string planillaBefore = ExecutionPdfFixture.Hash(fixture.PlanillaPath);
        DateTime? confirmedBefore = (await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula)).ConfirmedAtUtc;

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await fixture.Execution.RetryFailedSendsCommand.ExecuteAsync(null);

        // La tanda normal, el segundo intento automático y el tercer intento manual: tres envíos del fallido.
        Assert.Equal(4, fixture.EmailBrowser.SendCalls);
        Assert.Single(fixture.EmailBrowser.SentMessages, message => message.To == CompleteEmail);
        Assert.Equal(3, fixture.EmailBrowser.SentMessages.Count(message => message.To == RetryEmail));
        Assert.DoesNotContain(fixture.EmailBrowser.SentMessages, message => message.To == "sinpdf@ejemplo.test");

        BatchRecipient retried = await fixture.ReadRecipientAsync(FailedCedula);
        BatchRecipient confirmed = await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula);
        BatchRecipient withoutPdf = await fixture.ReadRecipientAsync(WithoutPdfCedula);
        BatchRecipient withoutEmail = await fixture.ReadRecipientAsync(WithoutEmailCedula);

        Assert.Equal(SendStatus.ENVIADO, retried.SendStatus);
        Assert.NotNull(retried.ConfirmedAtUtc);
        Assert.Equal(SendStatus.ENVIADO, confirmed.SendStatus);
        Assert.Equal(confirmedBefore, confirmed.ConfirmedAtUtc);
        Assert.Equal(SendStatus.PENDIENTE, withoutPdf.SendStatus);
        Assert.Equal(PdfStatus.FALLIDO, withoutPdf.PdfStatus);
        Assert.Equal(SendStatus.PENDIENTE, withoutEmail.SendStatus);

        // S86 (4): el reintento no rehace fases 1-3 ni recalcula la PLANILLA.
        Assert.Equal(planillaBefore, ExecutionPdfFixture.Hash(fixture.PlanillaPath));

        using AppDbContext context = fixture.Context();
        Assert.Equal(1, await context.BatchExecutions.CountAsync());
        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    [Fact]
    public async Task After_a_successful_retry_the_retry_button_disappears()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await fixture.Execution.RetryFailedSendsCommand.ExecuteAsync(null);

        Assert.Equal(4, fixture.EmailBrowser.SendCalls);
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.False(fixture.Execution.ShowsRetryFailedButton);
        Assert.False(fixture.Execution.CanRetryFailedSends);
        Assert.False(fixture.Execution.RetryFailedSendsCommand.CanExecute(null));
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PrimaryActionLegend);
        Assert.NotEqual("Reintentar envíos fallidos", fixture.Execution.PrimaryActionToolTip);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.COMPLETADO, batch.Status);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);
    }

    [Fact]
    public async Task After_a_third_attempt_that_fails_again_the_retry_button_stays_available()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        fixture.EmailBrowser.SendHandler = message =>
            message.To == RetryEmail
                ? OutlookSendResult.Failed("Outlook rechazó otra vez")
                : OutlookSendResult.Sent;

        await fixture.Execution.RetryFailedSendsCommand.ExecuteAsync(null);

        Assert.Equal(4, fixture.EmailBrowser.SendCalls);

        BatchRecipient failed = await fixture.ReadRecipientAsync(FailedCedula);

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Contains("Outlook rechazó otra vez", failed.LastErrorMessage!, StringComparison.Ordinal);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula)).SendStatus);
        Assert.Equal(1, fixture.EmailBrowser.SentMessages.Count(message => message.To == CompleteEmail));
        Assert.Equal(3, failed.SendAttemptCount);

        // S145: el botón de reintento sigue disponible mientras queden FALLIDO o INCIERTO.
        Assert.True(fixture.Execution.ShowsRetryFailedButton);
        Assert.True(fixture.Execution.RetryFailedSendsCommand.CanExecute(null));
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PrimaryActionLegend);

        using AppDbContext context = fixture.Context();
        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_normal_pending_pass_sends_pending_only_and_the_second_attempt_takes_the_rest()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(FailedCedula, RetryEmail);

        int batchId;

        using (AppDbContext context = fixture.Context())
        {
            batchId = (await context.Batches.SingleAsync()).Id;
        }

        BatchOperationResult failed = await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(batchId, FailedCedula, SendStatus.FALLIDO, ErrorMessage: "falla previa"));

        Assert.True(failed.Succeeded, failed.Detail);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.IsAwaitingSend);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionLegend);

        fixture.EmailBrowser.SendHandler = message =>
            message.To == RetryEmail
                ? OutlookSendResult.Failed("Outlook rechazó al destinatario")
                : OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        // La tanda normal envía sólo el PENDIENTE y el segundo intento automático toma el FALLIDO.
        Assert.Equal(2, fixture.EmailBrowser.SendCalls);
        Assert.Equal(CompleteEmail, Assert.Single(fixture.EmailBrowser.SentMessages, message => message.To == CompleteEmail).To);
        Assert.Equal(SendStatus.FALLIDO, (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);
        Assert.True(fixture.Execution.ShowsRetryFailedButton);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PrimaryActionLegend);
    }

    [Fact]
    public async Task A_finished_batch_with_retryable_failed_recipients_keeps_the_retry_button_in_the_same_screen()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        // S130: al abrir la app un lote LISTO ya no se carga solo; se usa el lote actual de la misma sesión.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);
        Assert.False(reopened.HasBatch);

        ExecutionViewModel screen = fixture.Execution;

        Assert.False(screen.IsAwaitingSend);
        Assert.True(screen.ShowsRetryFailedButton);
        Assert.True(screen.CanRetryFailedSends);
        Assert.True(screen.RetryFailedSendsCommand.CanExecute(null));

        // Navegar a otra sección y volver: el botón de reintento sigue disponible con el lote terminado.
        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.True(screen.ShowsRetryFailedButton);
        Assert.True(screen.RetryFailedSendsCommand.CanExecute(null));

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await screen.RetryFailedSendsCommand.ExecuteAsync(null);

        Assert.Equal(4, fixture.EmailBrowser.SendCalls);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);

        using AppDbContext context = fixture.Context();
        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    [Fact]
    public async Task Retrying_failed_emails_after_the_report_does_not_rerun_phases_one_to_three()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        // S130: al abrir la app un lote LISTO ya no se carga solo; se usa el lote actual de la misma sesión.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);
        Assert.False(reopened.HasBatch);

        ExecutionViewModel screen = fixture.Execution;

        // S161 (spec 0.58): el informe cierra la corrida y el tablero conserva el avance (25 de 25);
        // el reinicio a cero ocurre al empezar otra corrida, no al terminar ésta.
        Assert.Equal(25, screen.RunProgress.ClosedCount);

        string planillaBefore = ExecutionPdfFixture.Hash(fixture.PlanillaPath);
        bool phaseFourWorking = false;

        fixture.EmailBrowser.SendHandler = _ =>
        {
            phaseFourWorking = screen.Phases[3].ShowsSpinner;

            return OutlookSendResult.Sent;
        };

        await screen.RetryFailedSendsCommand.ExecuteAsync(null);

        // El tercer intento sólo reenvía correos: la fase 4 trabaja y no se rehacen los insumos.
        Assert.True(phaseFourWorking);
        Assert.Equal(4, fixture.EmailBrowser.SendCalls);
        Assert.Equal(planillaBefore, ExecutionPdfFixture.Hash(fixture.PlanillaPath));
    }

    [Fact]
    public async Task Retry_legend_names_how_many_failed_and_uncertain_enter_and_warns_about_duplicates()
    {
        using ExecutionPdfFixture fixture = await SeedMixedRetryAsync();

        Assert.True(fixture.Execution.ShowsRetryFailedButton);
        Assert.True(fixture.Execution.CanRetryFailedSends);
        Assert.False(fixture.Execution.ShowsSecondAttemptNotice);

        // S145: el play sólo envía; el reintento es su propio botón y su rótulo lleva recuentos y el aviso de duplicado.
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionLegend);

        string legend = fixture.Execution.RetryFailedLegend;

        Assert.Contains("Reintentar envíos fallidos", legend, StringComparison.Ordinal);
        Assert.Contains("1 fallido y 2 inciertos", legend, StringComparison.Ordinal);
        Assert.Contains("duplicar", legend, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retry_phase_count_includes_FALLIDO_and_INCIERTO_and_excludes_an_invalid_email()
    {
        using ExecutionPdfFixture fixture = await SeedMixedRetryAsync();
        await fixture.AddRecipientAsync("2000006", "no-es-correo");
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.OffersRetryFailed);

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.Equal("3 de 3 correos (100%)", fixture.Execution.EmailProgressText);
        Assert.DoesNotContain(fixture.EmailBrowser.SentMessages, message => message.To == "no-es-correo");
        Assert.Equal(SendStatus.PENDIENTE, (await fixture.ReadRecipientAsync("2000006")).SendStatus);
    }

    [Fact]
    public async Task Second_attempt_legend_is_gone_and_the_retry_button_takes_over()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        Assert.False(fixture.Execution.ShowsSecondAttemptNotice);

        fixture.EmailBrowser.SendHandler = message =>
            message.To == RetryEmail
                ? OutlookSendResult.Failed("Outlook rechazó otra vez")
                : OutlookSendResult.Sent;

        await fixture.Execution.RetryFailedSendsCommand.ExecuteAsync(null);

        // S145: la corrida terminó con el informe generado; la leyenda que ofrecía cancelar ya no aplica y el
        // reintento sigue disponible en su botón mientras queden fallidos.
        Assert.False(fixture.Execution.ShowsSecondAttemptNotice);
        Assert.True(fixture.Execution.ShowsRetryFailedButton);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PrimaryActionLegend);

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await fixture.Execution.RetryFailedSendsCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.ShowsRetryFailedButton);
        Assert.False(fixture.Execution.ShowsSecondAttemptNotice);

        using ExecutionViewModel fresh = new(new ConfigurationReadinessGate());

        Assert.False(fresh.ShowsSecondAttemptNotice);
        Assert.False(fresh.ShowsRetryFailedButton);
    }

    private static async Task<ExecutionPdfFixture> SeedMixedRetryAsync()
    {
        ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(FailedCedula, RetryEmail);
        await fixture.AddRecipientAsync("2000004", "incierto1@ejemplo.test");
        await fixture.AddRecipientAsync("2000005", "incierto2@ejemplo.test");

        int batchId;

        using (AppDbContext context = fixture.Context())
        {
            batchId = (await context.Batches.SingleAsync()).Id;
        }

        await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(batchId, ExecutionPdfFixture.CompleteCedula, SendStatus.ENVIADO, DateTime.UtcNow));
        await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(batchId, FailedCedula, SendStatus.FALLIDO));
        await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(batchId, "2000004", SendStatus.INCIERTO));
        await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(batchId, "2000005", SendStatus.INCIERTO));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        return fixture;
    }

    /// <summary>
    /// Deja el lote después de la primera tanda: un enviado, un fallido reintentable y dos omitidos (sin PDF
    /// generado y sin correo) que no deben entrar en la tanda de reintento.
    /// </summary>
    private static async Task<ExecutionPdfFixture> SeedPassWithFailureAsync()
    {
        ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(FailedCedula, RetryEmail);
        await fixture.AddRecipientAsync(WithoutPdfCedula, "sinpdf@ejemplo.test", PdfStatus.FALLIDO);
        await fixture.AddRecipientAsync(WithoutEmailCedula, null);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        fixture.EmailBrowser.SendHandler = message =>
            message.To == RetryEmail
                ? OutlookSendResult.Failed("Outlook rechazó al destinatario")
                : OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        return fixture;
    }
}
