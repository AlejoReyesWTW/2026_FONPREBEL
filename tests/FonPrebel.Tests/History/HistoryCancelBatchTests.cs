using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Tests.Batches;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S121 (T70): desde el Historial se cierra un lote cuya última ejecución quedó <c>EJECUTANDO</c>. La
/// acción sólo aparece en esos lotes y, tras confirmar, cierra la ejecución y el lote como
/// <c>CANCELADO_POR_ANALISTA</c> sin borrar ni mover la PLANILLA ni los PDFs. Consultar sigue sin modificar nada.
/// </summary>
public sealed class HistoryCancelBatchTests
{
    private const string BatchCode = "FP-2026-11-003";

    [Fact]
    public async Task Cancel_batch_is_offered_only_for_batches_with_an_open_run()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(7, BatchCode, BatchStatus.EJECUTANDO),
            Entry(6, "FP-2026-10-002", BatchStatus.COMPLETADO),
            Entry(5, "FP-2026-09-001", BatchStatus.CANCELADO_POR_ANALISTA),
        ]);

        using HistoryViewModel viewModel = new(
            query,
            confirmation: new RecordingConfirmationDialog());

        await RefreshAsync(viewModel);

        HistoryBatchRow running = viewModel.Batches.Single(row => row.BatchId == 7);
        HistoryBatchRow completed = viewModel.Batches.Single(row => row.BatchId == 6);
        HistoryBatchRow cancelled = viewModel.Batches.Single(row => row.BatchId == 5);

        Assert.True(running.CanCancel);
        Assert.False(completed.CanCancel);
        Assert.False(cancelled.CanCancel);
        Assert.Equal("Cancelar lote", running.CancelActionText);
    }

    [Fact]
    public async Task Cancelling_asks_for_confirmation_and_does_nothing_when_the_analyst_declines()
    {
        using BatchTestContext context = new();
        BatchCreated created = await CreateRunningAsync(context);
        RecordingConfirmationDialog confirmation = new() { Answer = false };

        using HistoryViewModel viewModel = CreateViewModel(context, confirmation);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.True(row.CanCancel);

        await row.CancelBatchCommand!.ExecuteAsync(null);

        (string title, string message) = Assert.Single(confirmation.Confirmed);

        Assert.Equal("Cancelar lote", title);
        Assert.Contains(created.Code, message, StringComparison.Ordinal);
        Assert.Contains("PLANILLA", message, StringComparison.Ordinal);
        Assert.Contains("PDFs", message, StringComparison.Ordinal);
        Assert.Empty(confirmation.Acknowledged);

        BatchStateSnapshot snapshot = await ReadAsync(context, created.BatchId);

        Assert.Equal(BatchStatus.EJECUTANDO, snapshot.Status);
        Assert.Equal(BatchStatus.EJECUTANDO, snapshot.LastExecution!.Status);
    }

    [Fact]
    public async Task Cancelling_closes_the_batch_and_its_execution_and_keeps_the_planilla_and_the_pdfs_where_they_are()
    {
        using BatchTestContext context = new();
        BatchCreated created = await CreateRunningAsync(context);

        string planilla = context.WriteFile("PLANILLA.xlsx", "planilla escrita");
        string pdfFolder = Path.Combine(context.Files.Path, "2026", "11", created.Code);
        Directory.CreateDirectory(pdfFolder);
        string pdf = Path.Combine(pdfFolder, "8123456.pdf");
        File.WriteAllText(pdf, "pdf cifrado");

        RecordingConfirmationDialog confirmation = new() { Answer = true };

        using HistoryViewModel viewModel = CreateViewModel(context, confirmation);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.CancelBatchCommand!.ExecuteAsync(null);

        BatchStateSnapshot snapshot = await ReadAsync(context, created.BatchId);

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, snapshot.Status);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, snapshot.LastExecution!.Status);
        Assert.NotNull(snapshot.LastExecution.FinishedAtUtc);

        Assert.True(File.Exists(planilla));
        Assert.Equal("planilla escrita", File.ReadAllText(planilla));
        Assert.True(File.Exists(pdf));
        Assert.Equal("pdf cifrado", File.ReadAllText(pdf));

        (string title, string message) = Assert.Single(confirmation.Acknowledged);

        Assert.Equal("Cancelar lote", title);
        Assert.Contains(created.Code, message, StringComparison.Ordinal);
        Assert.Contains("CANCELADO_POR_ANALISTA", message, StringComparison.Ordinal);
        Assert.Contains("PLANILLA", message, StringComparison.Ordinal);
        Assert.Contains("PDFs", message, StringComparison.Ordinal);

        HistoryBatchRow refreshed = Assert.Single(viewModel.Batches);

        Assert.False(refreshed.CanCancel);
        Assert.Equal("Cancelado por el analista", refreshed.StatusText);
    }

    [Fact]
    public async Task A_batch_whose_run_already_closed_is_not_touched_from_the_history()
    {
        using BatchTestContext context = new();
        BatchCreated created = await CreateRunningAsync(context);

        BatchOperationResult closed = await context.Batches.CloseExecutionAsync(
            created.ExecutionId,
            BatchStatus.COMPLETADO);

        Assert.True(closed.Succeeded, $"La ejecución de prueba debe cerrarse: {closed.Detail}");

        StubHistoryQuery stale = new(() => [Entry(created.BatchId, created.Code, BatchStatus.EJECUTANDO)]);
        RecordingConfirmationDialog confirmation = new() { Answer = true };

        using HistoryViewModel viewModel = CreateViewModel(context, confirmation, stale);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.CancelBatchCommand!.ExecuteAsync(null);

        Assert.Empty(confirmation.Confirmed);
        Assert.Single(confirmation.Acknowledged);

        BatchStateSnapshot snapshot = await ReadAsync(context, created.BatchId);

        Assert.Equal(BatchStatus.COMPLETADO, snapshot.Status);
        Assert.Equal(BatchStatus.COMPLETADO, snapshot.LastExecution!.Status);
    }

    [Fact]
    public async Task A_run_that_is_live_in_this_session_is_not_cancelled_from_the_history()
    {
        using BatchTestContext context = new();
        BatchCreated created = await CreateRunningAsync(context);
        StubLiveRunRegistry liveRuns = new();
        liveRuns.MarkRunning(created.ExecutionId);
        RecordingConfirmationDialog confirmation = new() { Answer = true };

        using HistoryViewModel viewModel = CreateViewModel(context, confirmation, liveRuns: liveRuns);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.CancelBatchCommand!.ExecuteAsync(null);

        Assert.Empty(confirmation.Confirmed);
        Assert.Single(confirmation.Acknowledged);

        BatchStateSnapshot snapshot = await ReadAsync(context, created.BatchId);

        Assert.Equal(BatchStatus.EJECUTANDO, snapshot.Status);
        Assert.Equal(BatchStatus.EJECUTANDO, snapshot.LastExecution!.Status);
    }

    [Fact]
    public async Task Consulting_the_history_changes_no_batch_no_recipient_and_no_file()
    {
        using BatchTestContext context = new();
        BatchCreated created = await CreateRunningAsync(context);
        string cedula = await context.RegisterAsync(created.BatchId, "8123456");

        string planilla = context.WriteFile("PLANILLA.xlsx", "planilla escrita");
        string pdfFolder = Path.Combine(context.Files.Path, "2026", "11", created.Code);
        Directory.CreateDirectory(pdfFolder);
        string pdf = Path.Combine(pdfFolder, "8123456.pdf");
        File.WriteAllText(pdf, "pdf cifrado");

        RecordingConfirmationDialog confirmation = new();
        RecordingFolderOpener opener = new();

        using HistoryViewModel viewModel = new(
            context.History,
            configuration: new StubConfigurationStore(),
            notificationReport: new StubNotificationReportService(),
            folderOpener: opener,
            recipients: context.Recipients,
            stateQuery: context.State,
            batches: context.Batches,
            liveRuns: new StubLiveRunRegistry(),
            confirmation: confirmation);

        await RefreshAsync(viewModel);
        await RefreshAsync(viewModel);

        BatchStateSnapshot snapshot = await ReadAsync(context, created.BatchId);

        Assert.Equal(BatchStatus.EJECUTANDO, snapshot.Status);
        Assert.Equal(BatchStatus.EJECUTANDO, snapshot.LastExecution!.Status);

        BatchOperationResult<IReadOnlyList<BatchRecipient>> recipients =
            await context.Recipients.ListAsync(created.BatchId);

        Assert.True(recipients.Succeeded);
        Assert.Equal(cedula, Assert.Single(recipients.Value!).Cedula);
        Assert.Equal(SendStatus.PENDIENTE, recipients.Value![0].SendStatus);

        Assert.True(File.Exists(planilla));
        Assert.Equal("planilla escrita", File.ReadAllText(planilla));
        Assert.True(File.Exists(pdf));
        Assert.Equal("pdf cifrado", File.ReadAllText(pdf));

        Assert.Empty(confirmation.Confirmed);
        Assert.Empty(confirmation.Acknowledged);
        Assert.Empty(opener.Opened);
    }

    [Fact]
    public async Task A_reload_that_fails_after_cancelling_tells_the_analyst_without_naming_the_exception()
    {
        using BatchTestContext context = new();
        BatchCreated created = await CreateRunningAsync(context);
        StubHistoryQuery query = new(() => [Entry(created.BatchId, created.Code, BatchStatus.EJECUTANDO)]);
        RecordingConfirmationDialog confirmation = new() { Answer = true };

        using HistoryViewModel viewModel = CreateViewModel(context, confirmation, query);
        await RefreshAsync(viewModel);
        query.PageHandler = (_, _) => throw new InvalidOperationException("La base local no respondió a tiempo.");

        await Assert.Single(viewModel.Batches).CancelBatchCommand!.ExecuteAsync(null);

        (string title, string message) = confirmation.Acknowledged[1];

        Assert.Equal("Cancelar lote", title);
        Assert.Contains("no se pudo actualizar", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_view_model_disposed_while_cancelling_does_not_reload_the_page()
    {
        using BatchTestContext context = new();
        BatchCreated created = await CreateRunningAsync(context);
        StubHistoryQuery query = new(() => [Entry(created.BatchId, created.Code, BatchStatus.EJECUTANDO)]);
        RecordingConfirmationDialog confirmation = new() { Answer = true };
        HistoryViewModel? viewModel = null;

        confirmation.OnConfirm = () => viewModel!.Dispose();
        viewModel = CreateViewModel(context, confirmation, query);
        await RefreshAsync(viewModel);
        int before = query.Requests.Count;

        await Assert.Single(viewModel.Batches).CancelBatchCommand!.ExecuteAsync(null);

        Assert.Equal(before, query.Requests.Count);
    }

    private static async Task<BatchCreated> CreateRunningAsync(BatchTestContext context)
    {
        BatchCreated created = await context.CreateAsync(2026, 11);
        BatchOperationResult<ExecutionAppended> started = await context.Batches.StartExecutionAsync(created.ExecutionId);

        Assert.True(started.Succeeded, $"La ejecución de prueba debe iniciarse: {started.Outcome} {started.Detail}");

        return created;
    }

    private static async Task<BatchStateSnapshot> ReadAsync(BatchTestContext context, int batchId)
    {
        BatchStateSnapshot? snapshot = await context.State.GetBatchAsync(batchId);

        Assert.NotNull(snapshot);

        return snapshot!;
    }

    private static HistoryViewModel CreateViewModel(
        BatchTestContext context,
        RecordingConfirmationDialog confirmation,
        StubHistoryQuery? query = null,
        StubLiveRunRegistry? liveRuns = null) =>
        new(
            query ?? context.History,
            configuration: new StubConfigurationStore(),
            notificationReport: new StubNotificationReportService(),
            folderOpener: new RecordingFolderOpener(),
            recipients: context.Recipients,
            stateQuery: context.State,
            batches: context.Batches,
            liveRuns: liveRuns ?? new StubLiveRunRegistry(),
            confirmation: confirmation);
}

/// <summary>Registro de corridas vivas de mentira: sólo recuerda lo que la prueba le marca.</summary>
internal sealed class StubLiveRunRegistry : ILiveRunRegistry
{
    private readonly HashSet<int> _running = new();

    public void MarkRunning(int executionId) => _running.Add(executionId);

    public void MarkStopped(int executionId) => _running.Remove(executionId);

    public bool IsRunning(int executionId) => _running.Contains(executionId);
}

/// <summary>Abridor de carpetas de mentira: anota qué carpeta se pidió abrir y nunca abre nada.</summary>
internal sealed class RecordingFolderOpener : IFolderOpener
{
    internal List<string> Opened { get; } = new();

    internal bool Result { get; set; } = true;

    public bool Open(string folderPath)
    {
        Opened.Add(folderPath);

        return Result;
    }
}

/// <summary>Destinatarios de mentira: entrega la lista armada por la prueba y no escribe nada.</summary>
internal sealed class StubRecipientList : IBatchRecipientService
{
    internal List<int> Batches { get; } = new();

    internal IReadOnlyList<BatchRecipient> Recipients { get; set; } =
    [
        new BatchRecipient
        {
            BatchId = 7,
            Cedula = "8123456",
            FullName = "Ana María",
            Email = "ana@ejemplo.test",
            PdfStatus = PdfStatus.GENERADO,
            SendStatus = SendStatus.ENVIADO,
        },
    ];

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListAsync(
        int batchId,
        CancellationToken cancellationToken = default)
    {
        Batches.Add(batchId);

        return Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(Recipients));
    }

    public Task<BatchOperationResult> RegisterAsync(
        int batchId,
        IReadOnlyList<RecipientRegistration> recipients,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<BatchOperationResult> UpdatePdfStatusAsync(
        RecipientPdfUpdate update,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<BatchOperationResult> UpdateSendStatusAsync(
        RecipientSendUpdate update,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListResendableAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListConfirmedSentAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListRegenerablePdfAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
