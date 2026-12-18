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
    public async Task After_a_pass_with_a_failed_recipient_the_play_says_retry_failed_and_is_enabled()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        Assert.Equal(2, fixture.EmailBrowser.SendCalls);
        Assert.True(fixture.Execution.IsAwaitingSend);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.True(fixture.Execution.PrimaryActionCommand.CanExecute(null));
        Assert.Equal("Reintentar envíos fallidos", fixture.Execution.PrimaryActionLegend);
        Assert.Equal("Reintentar envíos fallidos", fixture.Execution.PrimaryActionToolTip);
        Assert.Equal("Reintentar envíos fallidos", fixture.Execution.PrimaryActionAutomationName);
        Assert.Equal(
            SendStatus.FALLIDO,
            (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);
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

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.Single(fixture.EmailBrowser.SentMessages, message => message.To == CompleteEmail);
        Assert.Equal(2, fixture.EmailBrowser.SentMessages.Count(message => message.To == RetryEmail));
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
    public async Task After_a_successful_retry_the_play_stops_offering_the_retry()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.Equal(ExecutionNotices.StartActionLegend, fixture.Execution.PrimaryActionLegend);
        Assert.Equal("Iniciar el proceso", fixture.Execution.PrimaryActionAutomationName);
        Assert.NotEqual("Reintentar envíos fallidos", fixture.Execution.PrimaryActionToolTip);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.COMPLETADO, batch.Status);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);
    }

    [Fact]
    public async Task After_a_retry_that_fails_again_the_play_still_offers_the_retry()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        fixture.EmailBrowser.SendHandler = message =>
            message.To == RetryEmail
                ? OutlookSendResult.Failed("Outlook rechazó otra vez")
                : OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);

        BatchRecipient failed = await fixture.ReadRecipientAsync(FailedCedula);

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Contains("Outlook rechazó otra vez", failed.LastErrorMessage!, StringComparison.Ordinal);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula)).SendStatus);
        Assert.Equal(1, fixture.EmailBrowser.SentMessages.Count(message => message.To == CompleteEmail));

        Assert.True(fixture.Execution.IsAwaitingSend);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.True(fixture.Execution.PrimaryActionCommand.CanExecute(null));
        // S116: tras el segundo intento fallido la leyenda ofrece terminar conservando los cambios o cancelar.
        Assert.True(fixture.Execution.ShowsSecondAttemptNotice);
        Assert.Equal(ExecutionNotices.SecondAttemptLegend, fixture.Execution.PrimaryActionLegend);
        Assert.Equal("Reintentar envíos fallidos", fixture.Execution.PrimaryActionAutomationName);
        Assert.Equal(2, failed.SendAttemptCount);

        using AppDbContext context = fixture.Context();
        Assert.Equal(BatchStatus.LISTO, (await context.Batches.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_normal_pending_pass_still_sends_pending_only_and_then_offers_the_retry()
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

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);
        Assert.Equal(CompleteEmail, Assert.Single(fixture.EmailBrowser.SentMessages).To);
        Assert.Equal(SendStatus.FALLIDO, (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);
        Assert.Equal("Reintentar envíos fallidos", fixture.Execution.PrimaryActionLegend);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
    }

    [Fact]
    public async Task A_reopened_batch_with_retryable_failed_recipients_offers_retry_from_the_same_play()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        // S130: al abrir la app un lote LISTO ya no se carga solo; se usa el lote actual de la misma sesión.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);
        Assert.False(reopened.HasBatch);

        ExecutionViewModel screen = fixture.Execution;

        Assert.True(screen.IsAwaitingSend);
        Assert.True(screen.PrimaryActionIsEnabled);
        Assert.True(screen.PrimaryActionCommand.CanExecute(null));
        Assert.Equal("Reintentar envíos fallidos", screen.PrimaryActionLegend);
        Assert.Equal("Reintentar envíos fallidos", screen.PrimaryActionToolTip);
        Assert.Equal("Reintentar envíos fallidos", screen.PrimaryActionAutomationName);

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await screen.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);

        using AppDbContext context = fixture.Context();
        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    [Fact]
    public async Task Retrying_failed_emails_on_a_reopened_batch_keeps_phases_one_to_three_full_during_phase_four()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        // S130: al abrir la app un lote LISTO ya no se carga solo; se usa el lote actual de la misma sesión.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);
        Assert.False(reopened.HasBatch);

        ExecutionViewModel screen = fixture.Execution;

        // S97(1): al abrir el lote con fases completadas, sus anillos se muestran llenos (1-4 quedaron COMPLETADA).
        Assert.Equal(5, screen.RunProgress.For(1).ClosedCount);
        Assert.Equal(8, screen.RunProgress.For(2).ClosedCount);
        Assert.Equal(5, screen.RunProgress.For(3).ClosedCount);
        Assert.Equal(22, screen.RunProgress.ClosedCount);

        int phase1WhileSending = -1;
        int phase2WhileSending = -1;
        int phase3WhileSending = -1;
        string status1 = string.Empty;
        string status2 = string.Empty;
        string status3 = string.Empty;

        fixture.EmailBrowser.SendHandler = _ =>
        {
            RunProgress live = screen.RunProgress;

            phase1WhileSending = live.For(1).ClosedCount;
            phase2WhileSending = live.For(2).ClosedCount;
            phase3WhileSending = live.For(3).ClosedCount;
            status1 = screen.Phases[0].StatusLabel;
            status2 = screen.Phases[1].StatusLabel;
            status3 = screen.Phases[2].StatusLabel;

            return OutlookSendResult.Sent;
        };

        await screen.PrimaryActionCommand.ExecuteAsync(null);

        // S97(1): durante el reintento de fallidos, las fases 1-3 siguen visibles y completas.
        Assert.Equal(5, phase1WhileSending);
        Assert.Equal(8, phase2WhileSending);
        Assert.Equal(5, phase3WhileSending);
        Assert.Equal("Completada", status1);
        Assert.Equal("Completada", status2);
        Assert.Equal("Completada", status3);

        // Y al terminar el reintento siguen llenas, con la fase 4 completada.
        Assert.Equal(5, screen.RunProgress.For(1).ClosedCount);
        Assert.Equal(8, screen.RunProgress.For(2).ClosedCount);
        Assert.Equal(5, screen.RunProgress.For(3).ClosedCount);
        Assert.Equal(4, screen.RunProgress.For(4).ClosedCount);
    }

    [Fact]
    public async Task Retry_legend_names_how_many_failed_and_uncertain_enter_and_warns_about_duplicates()
    {
        using ExecutionPdfFixture fixture = await SeedMixedRetryAsync();

        Assert.True(fixture.Execution.IsAwaitingSend);
        Assert.True(fixture.Execution.OffersRetryFailed);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.False(fixture.Execution.ShowsSecondAttemptNotice);

        string legend = fixture.Execution.PrimaryActionLegend;

        Assert.Contains("1 fallido", legend, StringComparison.Ordinal);
        Assert.Contains("2 inciertos", legend, StringComparison.Ordinal);
        Assert.Contains("pudieron salir", legend, StringComparison.Ordinal);
        Assert.Contains("duplicados", legend, StringComparison.Ordinal);
        Assert.Equal("Reintentar envíos fallidos", fixture.Execution.PrimaryActionAutomationName);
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
    public async Task Second_attempt_legend_goes_away_when_nothing_is_left_unsent_and_on_a_new_batch()
    {
        using ExecutionPdfFixture fixture = await SeedPassWithFailureAsync();

        Assert.False(fixture.Execution.ShowsSecondAttemptNotice);

        fixture.EmailBrowser.SendHandler = message =>
            message.To == RetryEmail
                ? OutlookSendResult.Failed("Outlook rechazó otra vez")
                : OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.ShowsSecondAttemptNotice);
        Assert.Equal(ExecutionNotices.SecondAttemptLegend, fixture.Execution.PrimaryActionLegend);

        fixture.EmailBrowser.SendHandler = _ => OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.ShowsSecondAttemptNotice);
        Assert.Equal(ExecutionNotices.StartActionLegend, fixture.Execution.PrimaryActionLegend);

        using ExecutionViewModel fresh = new(new ConfigurationReadinessGate());

        Assert.False(fresh.ShowsSecondAttemptNotice);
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
