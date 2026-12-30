using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.History;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S107 (T55): el Historial se refresca solo cada 2 s mientras está visible, sin consultas solapadas,
/// conservando página, búsqueda y filas expandidas; al salir se detiene y se cancela lo pendiente.
/// </summary>
public sealed class HistoryViewModelRefreshTests
{
    [Fact]
    public async Task Automatic_refresh_updates_the_visible_page_and_keeps_page_search_and_expanded_rows()
    {
        List<BatchHistoryEntry> data = [.. Entries(12, SendStatus.PENDIENTE, error: null)];
        StubHistoryQuery query = new(() => data);
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        viewModel.SearchDebounce = TimeSpan.FromMilliseconds(15);
        await WaitUntilIdleAsync(viewModel);

        viewModel.SearchText = "persona";
        await WaitUntilAsync(() => viewModel.Batches.Count == 10, timeoutMilliseconds: 2000);
        await viewModel.NextPageCommand.ExecuteAsync(null);
        Assert.Equal(2, viewModel.CurrentPage);
        viewModel.Batches.Single(row => row.BatchId == 12).IsExpanded = true;
        query.ResetRequests();

        viewModel.Activate();
        await WaitUntilAsync(() => query.Requests.Count >= 1, timeoutMilliseconds: 2000);
        await WaitUntilAsync(() => !viewModel.IsBusy, timeoutMilliseconds: 2000);

        bool busyDuringAutomaticRefresh = false;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(HistoryViewModel.IsBusy) && viewModel.IsBusy)
            {
                busyDuringAutomaticRefresh = true;
            }
        };

        data[^1] = data[^1] with
        {
            Emails = Emails(failed: 1),
            Recipients =
            [
                new BatchHistoryRecipient(
                    "8000012",
                    "Persona 12",
                    "persona12@ejemplo.test",
                    PdfStatus.GENERADO,
                    SendStatus.FALLIDO,
                    "motivo nuevo"),
            ],
        };

        await WaitUntilAsync(
            () => viewModel.Batches.Any(row => row.BatchId == 12
                && row.Recipients.Count > 0
                && row.Recipients[0].StatusLabel == "Fallido"
                && row.EmailsText.Contains("1 fallido", StringComparison.Ordinal)),
            timeoutMilliseconds: 3000);

        HistoryBatchRow updated = viewModel.Batches.Single(row => row.BatchId == 12);

        Assert.Equal(2, viewModel.CurrentPage);
        Assert.Equal("persona", viewModel.SearchText);
        Assert.True(updated.IsExpanded);
        Assert.Equal("motivo nuevo", updated.Recipients[0].Reason);
        Assert.Contains("1 fallido", updated.EmailsText, StringComparison.Ordinal);
        Assert.False(busyDuringAutomaticRefresh);
        Assert.StartsWith("Actualizado a las", viewModel.LastRefreshText, StringComparison.Ordinal);

        viewModel.Deactivate();
        int callsAfterDeactivate = query.Requests.Count;
        await Task.Delay(160);

        Assert.Equal(callsAfterDeactivate, query.Requests.Count);
    }

    [Fact]
    public async Task Deactivate_cancels_a_pending_search_debounce()
    {
        StubHistoryQuery query = new(() => Entries(2, SendStatus.PENDIENTE, error: null));
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromHours(1);
        viewModel.SearchDebounce = TimeSpan.FromMilliseconds(80);
        await WaitUntilIdleAsync(viewModel);
        query.ResetRequests();

        viewModel.SearchText = "ana";
        viewModel.Deactivate();
        await Task.Delay(220);

        Assert.Empty(query.Requests);
    }

    [Fact]
    public async Task Deactivate_cancels_the_in_flight_query_and_stops_the_periodic_refresh()
    {
        FirstThenBlockingHistoryQuery query = new();
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(30);
        await WaitUntilIdleAsync(viewModel);

        viewModel.Activate();
        await query.WaitForBlockedCallAsync();
        viewModel.Deactivate();

        Assert.True(await query.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(2, query.Calls);

        await Task.Delay(150);

        Assert.Equal(2, query.Calls);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task Automatic_refreshes_never_overlap_when_a_query_takes_longer_than_the_period()
    {
        DelayedHistoryQuery query = new(TimeSpan.FromMilliseconds(90));
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(20);
        await WaitUntilIdleAsync(viewModel);

        viewModel.Activate();
        await WaitUntilAsync(() => query.Calls >= 4, timeoutMilliseconds: 4000);

        Assert.Equal(1, query.MaxConcurrent);

        viewModel.Deactivate();
        await Task.Delay(150);
        int calls = query.Calls;
        await Task.Delay(150);

        Assert.Equal(calls, query.Calls);
        Assert.Equal(1, query.MaxConcurrent);
    }

    private static BatchHistoryEntry[] Entries(int count, SendStatus status, string? error) =>
        Enumerable.Range(1, count)
            .Select(index => Entry(
                index,
                $"FP-2026-11-{index:000}",
                emails: status == SendStatus.FALLIDO ? Emails(failed: 1) : Emails(pending: 1),
                recipients:
                [
                    new BatchHistoryRecipient(
                        $"80000{index:00}",
                        $"Persona {index}",
                        $"persona{index:00}@ejemplo.test",
                        PdfStatus.GENERADO,
                        status,
                        error),
                ]))
            .ToArray();
}

/// <summary>Consulta que responde la primera llamada y deja la segunda esperando la cancelación.</summary>
internal sealed class FirstThenBlockingHistoryQuery : IBatchHistoryQuery
{
    private readonly TaskCompletionSource<bool> _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public TaskCompletionSource<bool> Cancelled => _cancelled;

    public Task<IReadOnlyList<BatchHistoryEntry>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BatchHistoryEntry>>([]);

    public Task<IReadOnlyList<BatchHistoryRecipient>> QueryRecipientsAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BatchHistoryRecipient>>([]);

    public async Task<BatchHistoryPage> QueryPageAsync(
        int page,
        string? searchText = null,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _calls) == 1)
        {
            return new BatchHistoryPage([], page, 0, BatchHistoryPage.DefaultPageSize);
        }

        _entered.TrySetResult(true);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _cancelled.TrySetResult(true);
            throw;
        }

        return new BatchHistoryPage([], page, 0, BatchHistoryPage.DefaultPageSize);
    }

    public Task WaitForBlockedCallAsync() => _entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
}

/// <summary>Consulta que cuenta llamadas concurrentes y tarda lo indicado antes de responder.</summary>
internal sealed class DelayedHistoryQuery : IBatchHistoryQuery
{
    private readonly TimeSpan _delay;
    private int _calls;
    private int _active;
    private int _maxConcurrent;

    public DelayedHistoryQuery(TimeSpan delay) => _delay = delay;

    public int Calls => Volatile.Read(ref _calls);

    public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

    public Task<IReadOnlyList<BatchHistoryEntry>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BatchHistoryEntry>>([]);

    public Task<IReadOnlyList<BatchHistoryRecipient>> QueryRecipientsAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BatchHistoryRecipient>>([]);

    public async Task<BatchHistoryPage> QueryPageAsync(
        int page,
        string? searchText = null,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        int active = Interlocked.Increment(ref _active);
        UpdateMax(active);

        try
        {
            await Task.Delay(_delay, cancellationToken);
            return new BatchHistoryPage([], page, 0, BatchHistoryPage.DefaultPageSize);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    private void UpdateMax(int active)
    {
        while (true)
        {
            int current = Volatile.Read(ref _maxConcurrent);

            if (active <= current || Interlocked.CompareExchange(ref _maxConcurrent, active, current) == current)
            {
                return;
            }
        }
    }
}
