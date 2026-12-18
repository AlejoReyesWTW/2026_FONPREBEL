using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Tests.History;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S131 (spec 0.46) y S132 (T76 y T77): los anillos vuelven a 0 en cuanto una corrida termina su ciclo y no se
/// repinta la última corrida guardada al abrir sin lote activo; el lote que se mostró no es el actual, así que el
/// play abre uno nuevo. El informe generado desde el Historial lleva sus cinco fases con su estado y su motivo.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionReportRingTests
{
    private const string HistoryBatchCode = "FP-2026-11-009";

    /// <summary>
    /// S132(5) y S132(6): el informe que se genera desde «Historial y reportes» lee las fases del lote en la base
    /// y las escribe con su estado y el motivo de la que falló, en lugar de dejar la hoja «Fases» vacía.
    /// </summary>
    [Fact]
    public async Task S132_the_report_generated_from_the_history_lists_the_five_phases_with_their_motive()
    {
        using TempDirectory folder = new();
        StubHistoryQuery query = new(() => [HistoryTestData.Entry(7, HistoryBatchCode)]);
        StubConfigurationStore configuration = new();
        configuration.Text[AppConfigurationKeys.OutputFolder] = folder.Path;
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();
        StubRecipientList recipients = new();
        NotificationReportService service = new(new NotificationReportWorkbookWriter());

        using HistoryViewModel viewModel = new(
            query,
            configuration: configuration,
            notificationReport: service,
            folderOpener: opener,
            recipients: recipients,
            stateQuery: new FixedBatchQuery(HistoryBatch()),
            confirmation: confirmation);

        await HistoryTestData.RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.DownloadReportCommand!.ExecuteAsync(null);

        Assert.Empty(confirmation.Acknowledged);
        Assert.Equal(new[] { 7 }, recipients.Batches);

        string reportPath = Path.Combine(Assert.Single(opener.Opened), service.FileName(HistoryBatchCode));

        Assert.True(File.Exists(reportPath), $"El informe del Historial debía quedar escrito en {reportPath}.");

        IReadOnlyList<IReadOnlyList<string>> phases = ReadSheet(reportPath, NotificationReportData.PhasesSheet);
        int header = HeaderIndex(phases, "FASE");

        // S132(6): la hoja dice, encima de su tabla, qué contiene.
        Assert.Contains(phases.Take(header), row => row[0] == NotificationReportData.PhasesSheetTitle);
        Assert.Equal("Estado de cada fase del lote y motivo de las omitidas", NotificationReportData.PhasesSheetTitle);

        Assert.Equal(["FASE", "NOMBRE", "ESTADO", "MOTIVO"], phases[header]);
        Assert.Equal(["1", "Lectura", "Completada", ""], phases[header + 1]);
        Assert.Equal(["2", "Completado", "Completada", ""], phases[header + 2]);
        Assert.Equal(["3", "PDFs", "Fallida", "No hay carpeta de salida configurada."], phases[header + 3]);
        Assert.Equal(["4", "Correos", "Completada", ""], phases[header + 4]);
        Assert.Equal(["5", "Informe", "Pendiente", ""], phases[header + 5]);
        Assert.Equal(header + 6, phases.Count);
    }

    /// <summary>
    /// S131(2) y T76: sin lote activo —el último quedó COMPLETADO en la base— las cinco fases quedan en el estado
    /// neutro de forma uniforme, ninguna acción se activa por ese lote y el play abre un lote nuevo sin tocar el
    /// guardado.
    /// </summary>
    [Fact]
    public async Task S131_without_an_active_batch_the_rings_are_zero_and_the_play_opens_a_new_batch()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        string firstCode;
        int executionId;

        using (AppDbContext context = fixture.Context())
        {
            firstCode = (await context.Batches.SingleAsync()).Code;
            executionId = (await context.BatchExecutions.SingleAsync()).Id;
        }

        BatchOperationResult closed = await fixture.Batches.CloseExecutionAsync(executionId, BatchStatus.COMPLETADO);

        Assert.True(closed.Succeeded, closed.Detail);

        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);

        // S131(2): sin lote activo los cinco anillos quedan en 0 y las fases en «Sin lote», todas por igual.
        Assert.False(reopened.HasBatch);
        Assert.Equal(0, reopened.RunProgress.ClosedCount);
        Assert.Equal(0, reopened.RunProgress.Percent);
        Assert.Equal("0", reopened.RunProgress.PercentText);
        Assert.All(reopened.Phases, phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal("0", phase.PercentText);
            Assert.Equal(ExecutionLabels.NoBatchStatus, phase.StatusLabel);
            Assert.All(phase.Steps, step => Assert.Equal(PhaseStepState.Pending, step.State));
        });

        // T76: el lote mostrado no es el actual; el play no envía correos ni continúa su ciclo.
        Assert.False(reopened.HasAdvancedBatch);
        Assert.False(reopened.IsReportAvailable);
        Assert.False(reopened.IsAwaitingSend);
        Assert.False(reopened.OffersRetryFailed);
        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
        Assert.Equal(ExecutionNotices.StartActionLegend, reopened.PlayLegend);
        Assert.True(reopened.PrimaryActionIsEnabled);

        await reopened.PrimaryActionCommand.ExecuteAsync(null);

        using (AppDbContext context = fixture.Context())
        {
            Batch[] batches = await context.Batches.OrderBy(batch => batch.Id).ToArrayAsync();

            // T76(4): el play creó un lote nuevo y no tocó el completado.
            Assert.Equal(2, batches.Length);
            Assert.Equal(firstCode, batches[0].Code);
            Assert.Equal(BatchStatus.COMPLETADO, batches[0].Status);
            Assert.NotEqual(firstCode, batches[1].Code);
        }

        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
    }

    /// <summary>
    /// S131(3): un lote cargado con corrida reanudable sigue mostrando el avance que la base guardó en sus fases.
    /// </summary>
    [Fact]
    public async Task S131_a_loaded_batch_that_still_needs_work_keeps_showing_its_progress()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        int executionId;

        using (AppDbContext context = fixture.Context())
        {
            executionId = (await context.BatchExecutions.SingleAsync()).Id;
        }

        BatchOperationResult attention = await fixture.Batches
            .SetStateAsync(executionId, BatchStatus.LISTO_PARA_REANUDAR);

        Assert.True(attention.Succeeded, attention.Detail);

        using ExecutionViewModel loaded = fixture.CreateReopenedScreen();
        await loaded.RefreshCommand.ExecuteAsync(null);

        Assert.True(loaded.HasBatch);
        Assert.Equal(18, loaded.RunProgress.ClosedCount);
        Assert.Equal(72, loaded.RunProgress.Percent);
        Assert.Equal(5, loaded.Phases[0].ClosedCount);
        Assert.Equal(8, loaded.Phases[1].ClosedCount);
    }

    /// <summary>
    /// S131 y T77: al generar el informe desde Ejecución el lote se suelta igual que en las dos paradas del
    /// analista —el play vuelve a ofrecer «Iniciar proceso» y los anillos quedan en 0—, sin perder el informe, que
    /// sigue escrito en la carpeta del lote y disponible en «Historial y reportes».
    /// </summary>
    [Fact]
    public async Task S131_after_the_report_the_lot_is_released_and_the_play_offers_a_new_run()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(ExecutionViewModel.ReportActionLegend, fixture.Execution.PlayLegend);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        // El lote se soltó: el play ofrece un lote nuevo, no otra vez el informe del mismo lote.
        Assert.False(fixture.Execution.IsReportAvailable);
        Assert.False(fixture.Execution.CanGenerateReport);
        Assert.False(fixture.Execution.HasAdvancedBatch);
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.False(fixture.Execution.OffersRetryFailed);
        Assert.Equal(ExecutionNotices.StartActionLegend, fixture.Execution.PlayLegend);
        Assert.Equal("Iniciar el proceso", fixture.Execution.PrimaryActionAutomationName);
        Assert.True(fixture.Execution.PrimaryActionCommand.CanExecute(null));

        // Los anillos vuelven a 0 y el resultado queda dicho en pantalla, en la base y en el archivo.
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.All(fixture.Execution.Phases, phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal(ExecutionLabels.NoBatchStatus, phase.StatusLabel);
        });
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReportPhase.StateLabel);

        string reportPath = Path.Combine(
            fixture.PeriodFolder,
            fixture.BatchCode,
            $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");

        using AppDbContext context = fixture.Context();

        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    private static BatchStateSnapshot HistoryBatch()
    {
        DateTime started = new(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        PhaseSnapshot[] phases =
        [
            new PhaseSnapshot(1, PhaseStatus.COMPLETADA, 10, 10),
            new PhaseSnapshot(2, PhaseStatus.COMPLETADA, 120, 127),
            new PhaseSnapshot(
                3,
                PhaseStatus.FALLIDA,
                0,
                5,
                LastErrorCode: "CARPETA",
                LastErrorMessage: "No hay carpeta de salida configurada."),
            new PhaseSnapshot(4, PhaseStatus.COMPLETADA, 4, 4),
            new PhaseSnapshot(5, PhaseStatus.PENDIENTE, 0, null),
        ];

        return new BatchStateSnapshot(
            7,
            HistoryBatchCode,
            2026,
            11,
            BatchStatus.COMPLETADO,
            started,
            "analista",
            [new ExecutionSnapshot(11, 1, BatchStatus.COMPLETADO, started, started, null, null, phases)]);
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

/// <summary>Consulta de estado que sólo responde por el lote que la prueba le da: no hay lote activo.</summary>
internal sealed class FixedBatchQuery(BatchStateSnapshot batch) : IBatchStateQuery
{
    public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(batch.BatchId == batchId ? batch : null);

    public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(null);

    public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BatchSummary>>([]);

    public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<RecoverableExecution?>(null);

    public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<PlanillaRestorePoint?>(null);
}
