using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// T66/S118 y T67/S119: con la fase 4 terminada y sin correos por reintentar, el play ofrece «Generar informe
/// de notificaciones» y su acción corre la fase 5, escribe el Excel en la carpeta del lote y lo deja COMPLETADO.
/// Si quedan correos por reintentar, el reintento sigue siendo la opción del play.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionReportActionTests
{
    private const string CompleteEmail = "completo@ejemplo.test";
    private const string FailedEmail = "fallo@ejemplo.test";
    private const string FailedCedula = "2000001";

    [Fact]
    public async Task After_phase_four_the_report_is_generated_by_the_run_itself_and_the_lot_is_closed()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Enviar correos", fixture.Execution.PlayLegend);

        string reportPath = Path.Combine(
            fixture.BatchFolder,
            $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.False(File.Exists(reportPath));

        // S145: un solo clic —el envío— y el informe se genera solo, sin ofrecerlo en el play ni esperar otro clic.
        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);
        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReportPhase.StateLabel);
        // S131 (spec 0.46): el informe cierra el ciclo de la corrida y los cinco anillos vuelven a 0.
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.All(fixture.Execution.Phases, phase => Assert.Equal(0, phase.ClosedCount));
        Assert.All(fixture.Execution.Phases, phase => Assert.Equal(ExecutionLabels.NoBatchStatus, phase.StatusLabel));

        // S145: el play nunca dice «Generar informe de notificaciones»; al terminar ofrece la ejecución nueva.
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PlayLegend);
        Assert.Equal(ExecutionNotices.NewRunToolTip, fixture.Execution.PrimaryActionToolTip);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PlayAutomationName);

        IReadOnlyList<IReadOnlyList<string>> notified = ReadSheet(reportPath, "Notificados");
        int notifiedHeader = HeaderIndex(notified, "CÉDULA");
        Assert.Equal(["CÉDULA", "NOMBRE", "CORREO", "FECHA DE ENVÍO"], notified[notifiedHeader]);
        Assert.Contains(notified.Skip(notifiedHeader + 1), row => row[0] == ExecutionPdfFixture.CompleteCedula);

        IReadOnlyList<IReadOnlyList<string>> notNotified = ReadSheet(reportPath, "No notificados");
        int notNotifiedHeader = HeaderIndex(notNotified, "CÉDULA");
        Assert.Equal(["CÉDULA", "NOMBRE", "CORREO", "ESTADO", "MOTIVO"], notNotified[notNotifiedHeader]);
        Assert.Contains(notNotified.Skip(notNotifiedHeader + 1), row => row[0] == ExecutionPdfFixture.IncompleteCedula);

        // T79: el informe identifica el lote en cada una de sus dos hojas y no tiene ninguna hoja «Fases».
        using (SpreadsheetDocument report = SpreadsheetDocument.Open(reportPath, false))
        {
            Assert.Equal(
                ["Notificados", "No notificados"],
                report.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().Select(sheet => sheet.Name!.Value));
        }

        foreach ((string sheet, string firstHeader) in new[]
                 {
                     ("Notificados", "CÉDULA"),
                     ("No notificados", "CÉDULA"),
                 })
        {
            IReadOnlyList<IReadOnlyList<string>> rows = ReadSheet(reportPath, sheet);
            int header = HeaderIndex(rows, firstHeader);
            string identification = string.Join(" | ", rows.Take(header).Select(row => string.Join(" ", row)));

            Assert.True(header > 0, $"La hoja «{sheet}» debe identificar el lote antes de la tabla.");
            Assert.Contains(fixture.BatchCode, identification, StringComparison.Ordinal);
            Assert.Contains("agosto de 2026", identification, StringComparison.OrdinalIgnoreCase);
        }

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        PhaseExecution phase5 = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 5);

        Assert.Equal(BatchStatus.COMPLETADO, batch.Status);
        Assert.Equal(PhaseStatus.COMPLETADA, phase5.Status);
        Assert.NotNull(phase5.StartedAtUtc);
        Assert.NotNull(phase5.FinishedAtUtc);
        Assert.True(phase5.ProcessedCount > 0);
        Assert.Equal(phase5.ProcessedCount, phase5.TotalCount);
    }

    [Fact]
    public async Task When_retryable_emails_remain_the_second_attempt_is_automatic_and_the_retry_button_stays()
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

        // S145: el segundo intento del FALLIDO es automático; el play ya no lo ofrece ni ofrece el informe.
        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PlayLegend);
        Assert.NotEqual("Reintentar envíos fallidos", fixture.Execution.PlayLegend);

        // El informe se genera igual, con el fallo listado, y el reintento manual queda en su botón (tercer intento).
        string reportPath = Path.Combine(
            fixture.BatchFolder,
            $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");
        Assert.True(fixture.Execution.ShowsRetryFailedButton);
        Assert.True(fixture.Execution.CanRetryFailedSends);
        Assert.True(fixture.Execution.RetryFailedSendsCommand.CanExecute(null));
    }

    [Fact]
    public async Task An_advanced_batch_is_not_restarted_by_the_play()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);

        int batchesBefore;
        int executionsBefore;

        using (AppDbContext context = fixture.Context())
        {
            batchesBefore = await context.Batches.CountAsync();
            executionsBefore = await context.BatchExecutions.CountAsync();
        }

        string planillaBefore = ExecutionPdfFixture.Hash(fixture.PlanillaPath);

        // S130: al abrir la aplicación no se carga sola un lote LISTO (terminó sus fases y espera una decisión
        // del analista), así que una pantalla nueva arranca sin ese lote viejo.
        using (ExecutionViewModel reopened = fixture.CreateReopenedScreen())
        {
            await reopened.RefreshCommand.ExecuteAsync(null);

            Assert.False(reopened.HasAdvancedBatch);
        }

        // El lote avanzado sigue abierto en la sesión que lo procesó: su play no lo reinicia, lo termina.
        ExecutionViewModel session = fixture.Execution;

        await session.RefreshCommand.ExecuteAsync(null);

        Assert.True(session.HasAdvancedBatch);
        Assert.False(session.StartCommand.CanExecute(null));

        await session.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);

        using (AppDbContext context = fixture.Context())
        {
            Assert.Equal(batchesBefore, await context.Batches.CountAsync());
            Assert.Equal(executionsBefore, await context.BatchExecutions.CountAsync());
        }

        Assert.Equal(planillaBefore, ExecutionPdfFixture.Hash(fixture.PlanillaPath));
    }

    [Fact]
    public void The_execution_view_binds_the_legend_and_accessible_name_of_the_report_to_the_play()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };
            VisualTreeSearch.Realize(view);

            System.Windows.Controls.TextBlock legend = Assert.IsType<System.Windows.Controls.TextBlock>(
                view.FindName("PrimaryActionLegend"));

            Assert.Equal(
                nameof(ExecutionViewModel.PlayLegend),
                System.Windows.Data.BindingOperations.GetBinding(legend, System.Windows.Controls.TextBlock.TextProperty)?.Path.Path);

            System.Windows.Controls.Button start = Assert.IsAssignableFrom<System.Windows.Controls.Button>(
                view.FindName("StartButton"));

            Assert.Equal(
                nameof(ExecutionViewModel.PlayAutomationName),
                System.Windows.Data.BindingOperations.GetBinding(
                    start,
                    System.Windows.Automation.AutomationProperties.NameProperty)?.Path.Path);
        });
    }

    private static IReadOnlyList<IReadOnlyList<string>> ReadSheet(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        WorkbookPart workbook = document.WorkbookPart!;
        Sheet sheet = workbook.Workbook.Sheets!.Elements<Sheet>().Single(item => item.Name!.Value == sheetName);
        WorksheetPart part = (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);

        return [.. part.Worksheet.Descendants<Row>()
            .OrderBy(row => row.RowIndex?.Value ?? 0)
            .Select(row => (IReadOnlyList<string>)[.. row.Elements<Cell>()
                .OrderBy(cell => cell.CellReference?.Value, StringComparer.Ordinal)
                .Select(TextOf)])];
    }

    private static int HeaderIndex(IReadOnlyList<IReadOnlyList<string>> rows, string firstHeader)
    {
        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index].Count > 0 && rows[index][0] == firstHeader)
            {
                return index;
            }
        }

        return -1;
    }

    private static string TextOf(Cell cell) =>
        cell.InlineString is { } inline ? inline.InnerText : cell.CellValue?.Text ?? string.Empty;
}

internal sealed class AdvancedBatchQuery(BatchStateSnapshot snapshot) : IBatchStateQuery
{
    public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(snapshot.BatchId == batchId ? snapshot : null);

    public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(snapshot);

    public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BatchSummary>>([]);

    public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<RecoverableExecution?>(null);

    public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<PlanillaRestorePoint?>(null);
}

internal sealed class FixedRecipients(IReadOnlyList<BatchRecipient> items) : IBatchRecipientService
{
    public Task<BatchOperationResult> RegisterAsync(
        int batchId,
        IReadOnlyList<RecipientRegistration> recipients,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult> UpdatePdfStatusAsync(
        RecipientPdfUpdate update,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult> UpdateSendStatusAsync(
        RecipientSendUpdate update,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(items));

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListResendableAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(items));

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListConfirmedSentAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(items));

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListRegenerablePdfAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(items));
}

internal sealed class UnusedBatchService : IBatchService
{
    public Task<BatchOperationResult<BatchCreated>> CreateAsync(
        BatchCreationRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<BatchCreated>.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult<ExecutionAppended>> StartExecutionAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<ExecutionAppended>.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult<ExecutionAppended>> ResumeAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<ExecutionAppended>.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult> CloseExecutionAsync(
        int executionId,
        BatchStatus terminalStatus,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult> SetStateAsync(
        int executionId,
        BatchStatus status,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult> SetPlanillaRestorePointAsync(
        int executionId,
        string planillaPath,
        string backupPath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));
}

internal sealed class UnusedFingerprints : IInputFingerprintService
{
    public Task<BatchOperationResult> CaptureAsync(
        int executionId,
        IReadOnlyList<InputFileDescriptor> files,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult<IReadOnlyList<InputFingerprintComparison>>> VerifyAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<InputFingerprintComparison>>.Failed(BatchOutcome.InvalidData));
}

internal sealed class UnusedPhases : IPhaseExecutionService
{
    public Task<BatchOperationResult> StartAsync(
        int executionId,
        int phase,
        int? totalCount,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));

    public Task<BatchOperationResult> CloseAsync(
        int executionId,
        int phase,
        PhaseStatus status,
        int processedCount,
        int? totalCount,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(BatchOutcome.InvalidData));
}
