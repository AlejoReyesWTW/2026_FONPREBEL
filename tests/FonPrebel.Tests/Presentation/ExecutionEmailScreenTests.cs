using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T14 y S84 (§2.30 r10, r13 y §2.28 r2-r4): la pantalla del envío. El play único queda habilitado con
/// correo activo, fase 3 COMPLETADA y al menos un jubilado con PDF GENERADO y correo; la lista y el contador
/// salen del mismo dato persistido que escribe el servicio y se actualizan durante la tanda.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionEmailScreenTests
{
    private const string CompleteEmail = "completo@ejemplo.test";

    [Fact]
    public async Task Without_active_email_the_button_is_disabled_and_the_legend_is_the_literal_one()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.CanSendEmails);
        Assert.False(fixture.Execution.PrimaryActionCommand.CanExecute(null));
        Assert.True(fixture.Execution.ShowsMissingEmailLegend);
        Assert.Equal(EmailSettingsViewModel.MissingEmailLegend, fixture.Execution.MissingEmailLegendText);
        Assert.Equal(EmailSettingsViewModel.MissingEmailLegend, fixture.Execution.PrimaryActionLegend);
    }

    [Fact]
    public async Task With_active_email_phase_three_completed_and_generated_pdfs_the_button_is_enabled()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();
        await fixture.SetActiveEmailAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.CanSendEmails);
        Assert.True(fixture.Execution.PrimaryActionCommand.CanExecute(null));
        Assert.False(fixture.Execution.ShowsMissingEmailLegend);

        // Con la corrida en curso el play pide la pausa y no ofrece el envío (§2.28 r3).
        fixture.Execution.IsRunning = true;

        Assert.False(fixture.Execution.CanSendEmails);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Running, fixture.Execution.ActionState);

        fixture.Execution.IsRunning = false;

        Assert.True(fixture.Execution.CanSendEmails);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
    }

    [Fact]
    public async Task Without_generated_pdfs_or_without_recipient_email_the_button_is_disabled()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();
        await fixture.SetActiveEmailAsync();
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // Fase 3 COMPLETADA y correo activo, pero ningún jubilado tiene correo: no se ofrece envío.
        Assert.False(fixture.Execution.CanSendEmails);

        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);
        Assert.True(fixture.Execution.CanSendEmails);

        int batchId;

        using (AppDbContext context = fixture.Context())
        {
            batchId = (await context.Batches.SingleAsync()).Id;
        }

        // El único PDF válido se descarta: ya no queda ningún PDF GENERADO que enviar.
        BatchOperationResult discarded = await fixture.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(batchId, ExecutionPdfFixture.CompleteCedula, PdfStatus.DESCARTADO));

        Assert.True(discarded.Succeeded, discarded.Detail);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.CanSendEmails);
        Assert.False(fixture.Execution.PrimaryActionCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_loaded_batch_waiting_for_sending_can_be_sent_with_the_button()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();
        await fixture.SetActiveEmailAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);

        // La aplicación se abre de nuevo: la pantalla nueva no tiene el registro de la corrida en memoria.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);

        Assert.True(reopened.CanSendEmails);
        Assert.True(reopened.PrimaryActionCommand.CanExecute(null));

        await reopened.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula)).SendStatus);

        using AppDbContext context = fixture.Context();
        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    [Fact]
    public async Task The_progress_list_shows_each_retiree_with_status_and_updates_while_the_batch_runs()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();
        await fixture.SetActiveEmailAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync("2000001", "uno@ejemplo.test");
        await fixture.AddRecipientAsync("2000002", "dos@ejemplo.test");
        await fixture.AddRecipientAsync("2000003", null);
        await fixture.AddRecipientAsync("2000004", "cuatro@ejemplo.test", PdfStatus.FALLIDO);

        using ExecutionViewModel screen = fixture.CreateReopenedScreen();
        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(5, screen.EmailProgressRows.Count);
        Assert.Equal(
            "Pendiente",
            screen.EmailProgressRows.Single(row => row.Cedula == "2000001").StatusLabel);
        Assert.Contains(
            "sin correo",
            screen.EmailProgressRows.Single(row => row.Cedula == "2000003").StatusLabel,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            "PDF",
            screen.EmailProgressRows.Single(row => row.Cedula == "2000004").StatusLabel,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, screen.EmailSentCount);
        Assert.Equal(3, screen.EmailPendingCount);
        Assert.Contains("3 pendientes", screen.EmailCounterText, StringComparison.Ordinal);

        int sentDuring = -1;
        int pendingDuring = -1;
        string counterDuring = string.Empty;
        Dictionary<string, string> labelsDuring = [];
        SendStatus persistedFirstDuring = SendStatus.PENDIENTE;

        fixture.EmailBrowser.OnSend = message =>
        {
            if (message.To != "dos@ejemplo.test")
            {
                return;
            }

            sentDuring = screen.EmailSentCount;
            pendingDuring = screen.EmailPendingCount;
            counterDuring = screen.EmailCounterText;
            labelsDuring = screen.EmailProgressRows.ToDictionary(row => row.Cedula, row => row.StatusLabel);

            using AppDbContext context = fixture.Context();
            persistedFirstDuring = context.BatchRecipients
                .Single(row => row.Cedula == "2000001")
                .SendStatus;
        };

        await screen.PrimaryActionCommand.ExecuteAsync(null);

        // Mientras se envía el segundo: el primero ya está enviado y el segundo está enviando.
        Assert.Equal(1, sentDuring);
        Assert.Equal(2, pendingDuring);
        Assert.Contains("1 enviado", counterDuring, StringComparison.Ordinal);
        Assert.Contains("2 pendientes", counterDuring, StringComparison.Ordinal);
        Assert.Equal("Enviado", labelsDuring["2000001"]);
        Assert.Equal("Enviando", labelsDuring["2000002"]);
        Assert.Equal("Pendiente", labelsDuring[ExecutionPdfFixture.CompleteCedula]);
        Assert.Equal(SendStatus.ENVIADO, persistedFirstDuring);

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.Equal(3, screen.EmailSentCount);
        Assert.Equal(0, screen.EmailPendingCount);

        foreach (string cedula in new[] { "2000001", "2000002", ExecutionPdfFixture.CompleteCedula })
        {
            Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(cedula)).SendStatus);
            Assert.Equal("Enviado", screen.EmailProgressRows.Single(row => row.Cedula == cedula).StatusLabel);
        }
    }

    [Fact]
    public void The_two_factor_notice_appears_with_TwoFactorPending_and_goes_away_when_active()
    {
        FonPrebel.Tests.Outlook.FakeOutlookSessionService session = new();
        using ExecutionViewModel screen = new(new ConfigurationReadinessGate(), outlookSession: session);

        Assert.False(screen.ShowsTwoFactorNotice);
        Assert.Equal(OutlookSessionService.TwoFactorNotice, screen.TwoFactorNoticeText);

        session.Publish(OutlookSessionPhase.TwoFactorPending, OutlookSessionService.TwoFactorNotice);

        Assert.True(screen.ShowsTwoFactorNotice);
        Assert.Equal(OutlookSessionService.TwoFactorNotice, screen.TwoFactorNoticeText);

        session.Publish(OutlookSessionPhase.Active, "La sesión de Outlook quedó activa.");

        Assert.False(screen.ShowsTwoFactorNotice);
    }
}
