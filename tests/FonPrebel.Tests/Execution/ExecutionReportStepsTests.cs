using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S145 (spec 0.52, T92): los pasos de la Fase 5 dicen la verdad y se ven en vivo —la marca de «arma las tablas»
/// no se pone verde antes de armar las tablas, el paso en curso se lee junto al indicador y la fase llega al
/// 100 % antes de reiniciar el tablero— y el reintento manual es el tercer intento, con su botón propio, que
/// regenera el informe.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionReportStepsTests
{
    private const string CompleteEmail = "completo@ejemplo.test";
    private const string FailedEmail = "no.salio@ejemplo.test";
    private const string FailedCedula = "2000001";

    /// <summary>
    /// S145(4): mientras el informe se está armando, la marca de «arma las tablas» sigue sin cerrarse y el paso en
    /// curso lo dice; no se pone verde antes de que las tablas existan.
    /// </summary>
    [Fact]
    public async Task S145_the_build_tables_mark_is_not_green_before_the_tables_are_built()
    {
        SplitNotificationReportService report = new() { HoldTables = true };
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false, notificationReport: report);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Task running = Task.Run(() => fixture.Execution.PrimaryActionCommand.ExecuteAsync(null));

        Assert.True(report.TablesEntered.Wait(TimeSpan.FromSeconds(20)), "El informe no empezó a armarse a tiempo.");

        PhaseProgress phaseFive = fixture.Execution.RunProgress.For(5);

        Assert.Equal(0, phaseFive.ClosedCount);
        Assert.Empty(phaseFive.Failed);
        Assert.Equal(0, phaseFive.Percent);
        Assert.Equal("Arma las dos tablas del informe", fixture.Execution.CurrentStepText);

        report.TablesRelease.Set();
        await running;
    }

    /// <summary>
    /// S145(4): con las tablas armadas y el Excel en curso, el paso en curso es «Escribe el Excel del informe» y la
    /// fase 5 va en 1 de 3; al terminar, la fase llegó al 100 % y la vista tuvo su turno de pintado con los anillos
    /// todavía cargados, antes de que el tablero se reiniciara.
    /// </summary>
    [Fact]
    public async Task S145_the_step_in_progress_is_shown_next_to_the_phase_indicator_and_the_ring_reaches_one_hundred()
    {
        SplitNotificationReportService report = new() { HoldWrite = true };
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false, notificationReport: report);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        RenderTurnProbe probe = new(fixture.Execution);
        Task running = Task.Run(async () =>
        {
            SynchronizationContext.SetSynchronizationContext(probe);

            await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null).ConfigureAwait(false);
        });

        Assert.True(report.WriteEntered.Wait(TimeSpan.FromSeconds(20)), "El Excel no empezó a escribirse a tiempo.");

        PhaseProgress phaseFive = fixture.Execution.RunProgress.For(5);

        Assert.Single(report.Built);
        Assert.Equal(1, phaseFive.ClosedCount);
        Assert.Equal(PhaseSubprocess.Phase5BuildsReportTables, phaseFive.LastClosed);
        Assert.Equal("33,3", fixture.Execution.Phases[4].PercentText);
        Assert.Equal("Escribe el Excel del informe", fixture.Execution.CurrentStepText);

        report.WriteRelease.Set();
        await running;

        // La fase 5 llegó al 100 % (3 de 3, terminada, 25 de 25 de la corrida) y hubo un turno de vista con los
        // anillos todavía cargados, antes de que el ciclo los reiniciara.
        Assert.Contains(probe.Turns, turn => turn is { PhaseFiveClosed: 3, PhaseFiveFinished: true, RunClosed: 25 });
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(string.Empty, fixture.Execution.CurrentStepText);
    }

    /// <summary>
    /// S145(1): mientras corre el segundo intento automático la pantalla lo dice —la fase 4 en curso, con el aviso
    /// de que reenviar puede duplicar un correo que quizá ya salió—, y la bitácora lo registra igual.
    /// </summary>
    [Fact]
    public async Task S145_the_second_attempt_is_shown_while_phase_four_runs_again()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(FailedCedula, FailedEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        int failedAttempts = 0;
        string secondAttemptStep = string.Empty;
        string secondAttemptNotice = string.Empty;
        bool noticeShown = false;
        bool phaseFourWorking = false;

        fixture.EmailBrowser.SendHandler = message =>
        {
            if (message.To == FailedEmail)
            {
                failedAttempts++;

                if (failedAttempts == 2)
                {
                    secondAttemptStep = fixture.Execution.CurrentStepText;
                    secondAttemptNotice = fixture.Execution.NoticeText;
                    noticeShown = fixture.Execution.HasNotice;
                    phaseFourWorking = fixture.Execution.Phases[3].ShowsSpinner;
                }
            }

            return message.To == FailedEmail
                ? OutlookSendResult.Failed("Outlook rechazó al destinatario")
                : OutlookSendResult.Sent;
        };

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(2, failedAttempts);
        Assert.True(phaseFourWorking);
        Assert.True(noticeShown);
        Assert.Contains("Segundo intento automático", secondAttemptStep, StringComparison.Ordinal);
        Assert.Contains("duplicar", secondAttemptStep, StringComparison.Ordinal);
        Assert.Contains("Segundo intento automático", secondAttemptNotice, StringComparison.Ordinal);
        Assert.Contains("1 fallido", secondAttemptNotice, StringComparison.Ordinal);
        Assert.DoesNotContain(FailedEmail, secondAttemptStep, StringComparison.Ordinal);
        Assert.DoesNotContain(FailedEmail, secondAttemptNotice, StringComparison.Ordinal);
    }

    /// <summary>
    /// S145(3): el reintento manual sigue disponible tras el segundo intento automático, es el tercer intento —sólo
    /// con los FALLIDO o INCIERTO— y al terminar regenera el informe para que no quede viejo.
    /// </summary>
    [Fact]
    public async Task S145_the_manual_retry_is_the_third_attempt_and_regenerates_the_report()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(FailedCedula, FailedEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        fixture.EmailBrowser.SendHandler = message =>
            message.To == FailedEmail
                ? OutlookSendResult.Failed("Outlook rechazó al destinatario")
                : OutlookSendResult.Sent;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        string reportPath = Path.Combine(fixture.BatchFolder, $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.True(fixture.Execution.ShowsRetryFailedButton);
        Assert.True(fixture.Execution.CanRetryFailedSends);
        Assert.True(File.Exists(reportPath));
        Assert.Equal(2, (await fixture.ReadRecipientAsync(FailedCedula)).SendAttemptCount);

        string legend = fixture.Execution.RetryFailedLegend;

        Assert.Contains("Reintentar envíos fallidos", legend, StringComparison.Ordinal);
        Assert.Contains("1 fallido", legend, StringComparison.Ordinal);
        Assert.Contains("duplicar", legend, StringComparison.Ordinal);
        Assert.DoesNotContain(FailedEmail, legend, StringComparison.Ordinal);
        Assert.DoesNotContain(CompleteEmail, legend, StringComparison.Ordinal);

        DateTime writtenBefore = File.GetLastWriteTimeUtc(reportPath);

        await Task.Delay(60);

        await fixture.Execution.RetryFailedSendsCommand.ExecuteAsync(null);

        // El tercer intento: un envío más, sólo el fallido, y el informe se regenera.
        Assert.Equal(4, fixture.EmailBrowser.SendCalls);
        Assert.Single(fixture.EmailBrowser.SentMessages, message => message.To == CompleteEmail);
        Assert.Equal(3, (await fixture.ReadRecipientAsync(FailedCedula)).SendAttemptCount);
        Assert.Equal(SendStatus.FALLIDO, (await fixture.ReadRecipientAsync(FailedCedula)).SendStatus);
        Assert.True(
            File.GetLastWriteTimeUtc(reportPath) > writtenBefore,
            "El informe debía regenerarse tras el tercer intento.");

        // El ciclo vuelve a quedar en cero, con la ejecución nueva ofrecida y el botón disponible si aún falla.
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.True(fixture.Execution.IsNewRunOffered);
        Assert.True(fixture.Execution.ShowsRetryFailedButton);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.COMPLETADO, batch.Status);
    }

    /// <summary>
    /// S145: la vista tiene el paso en curso junto al indicador de la fase y el botón de reintento —con su flecha
    /// circular— debajo del play, enlazados al ViewModel.
    /// </summary>
    [Fact]
    public void S145_the_view_binds_the_step_in_progress_and_the_retry_button()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            FonPrebel.Presentation.Views.ExecutionView view = new() { DataContext = viewModel };
            VisualTreeSearch.Realize(view);

            System.Windows.Controls.TextBlock step = Assert.IsType<System.Windows.Controls.TextBlock>(
                view.FindName("CurrentStepText"));

            Assert.Equal(
                nameof(ExecutionViewModel.CurrentStepText),
                System.Windows.Data.BindingOperations.GetBinding(step, System.Windows.Controls.TextBlock.TextProperty)?.Path.Path);

            System.Windows.Controls.Button retry = Assert.IsAssignableFrom<System.Windows.Controls.Button>(
                view.FindName("RetryFailedButton"));

            Assert.Equal(
                nameof(ExecutionViewModel.RetryFailedSendsCommand),
                System.Windows.Data.BindingOperations.GetBinding(
                    retry,
                    System.Windows.Controls.Primitives.ButtonBase.CommandProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.RetryFailedLegend),
                System.Windows.Data.BindingOperations.GetBinding(
                    retry,
                    System.Windows.Controls.ToolTipService.ToolTipProperty)?.Path.Path);
        });
    }

    /// <summary>
    /// S145: el botón de reintento no se muestra sin destinatarios reintentables ni durante una corrida, y su rótulo
    /// sólo lleva recuentos y el aviso de duplicado, nunca una dirección de correo.
    /// </summary>
    [Fact]
    public async Task S145_the_retry_button_hides_without_retryables_and_during_a_run()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.ShowsRetryFailedButton);
        Assert.False(fixture.Execution.CanRetryFailedSends);
        Assert.False(fixture.Execution.RetryFailedSendsCommand.CanExecute(null));

        bool visibleWhileRunning = true;

        fixture.EmailBrowser.SendHandler = _ =>
        {
            visibleWhileRunning = fixture.Execution.ShowsRetryFailedButton;

            return OutlookSendResult.Sent;
        };

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.False(visibleWhileRunning);
        Assert.False(fixture.Execution.ShowsRetryFailedButton);
        Assert.False(fixture.Execution.RetryFailedSendsCommand.CanExecute(null));
    }
}

/// <summary>
/// S145: servicio del informe con los dos pasos separados —armar las tablas y escribir el Excel—, que puede
/// retenerse en cada uno para comprobar lo que la corrida marca y lo que la pantalla muestra mientras tanto.
/// </summary>
internal sealed class SplitNotificationReportService : INotificationReportService
{
    private readonly NotificationReportService _real = new(new NotificationReportWorkbookWriter());

    internal List<NotificationReportRequest> Built { get; } = [];

    internal List<NotificationReportRequest> Written { get; } = [];

    internal bool HoldTables { get; set; }

    internal bool HoldWrite { get; set; }

    internal ManualResetEventSlim TablesEntered { get; } = new(false);

    internal ManualResetEventSlim TablesRelease { get; } = new(false);

    internal ManualResetEventSlim WriteEntered { get; } = new(false);

    internal ManualResetEventSlim WriteRelease { get; } = new(false);

    public string FileName(string batchCode) => _real.FileName(batchCode);

    public string? FindExistingPath(string batchCode, DateTime batchCreatedAtUtc, string? outputFolder) =>
        _real.FindExistingPath(batchCode, batchCreatedAtUtc, outputFolder);

    public NotificationReport BuildTables(NotificationReportRequest request)
    {
        Built.Add(request);

        if (HoldTables)
        {
            TablesEntered.Set();
            TablesRelease.Wait(TimeSpan.FromSeconds(15));
        }

        return _real.BuildTables(request);
    }

    public NotificationReportResult WriteReport(NotificationReportRequest request, NotificationReport report)
    {
        Written.Add(request);

        if (HoldWrite)
        {
            WriteEntered.Set();
            WriteRelease.Wait(TimeSpan.FromSeconds(15));
        }

        return _real.WriteReport(request, report);
    }

    public NotificationReportResult Generate(NotificationReportRequest request) =>
        WriteReport(request, BuildTables(request));
}
