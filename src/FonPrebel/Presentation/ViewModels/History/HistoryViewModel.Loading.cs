using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Carga paginada, debounce del buscador y refresco periódico del Historial (S105 y S107). Las consultas se
/// serializan con un candado y cada pedido cancela el anterior; el refresco automático se salta si ya hay una
/// consulta en curso, si el debounce está pendiente o si la sección dejó de estar visible.
/// </summary>
public sealed partial class HistoryViewModel
{
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly object _loadSync = new();
    private readonly object _timersSync = new();
    private readonly SynchronizationContext? _uiContext =
        SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext
            ? SynchronizationContext.Current
            : null;

    private CancellationTokenSource? _loadCancellation;
    private Timer? _searchDebounceTimer;
    private Timer? _refreshTimer;
    private string? _pendingSearch;
    private int _searchVersion;
    private int _loadInFlight;
    private int _refreshTickPending;
    private bool _isActive;

    private async Task LoadPageAsync(int page, string? searchText, bool showBusy)
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Increment(ref _loadInFlight);
        CancellationTokenSource cancellation = new();
        CancellationTokenSource? previous;

        lock (_loadSync)
        {
            previous = _loadCancellation;
            _loadCancellation = cancellation;
        }

        TryCancel(previous);
        CancellationToken cancellationToken = cancellation.Token;

        if (showBusy)
        {
            IsBusy = true;
        }

        try
        {
            await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(true);

            try
            {
                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    return;
                }

                BatchHistoryPage result = await Task
                    .Run(() => _query.QueryPageAsync(page, searchText, cancellationToken), cancellationToken)
                    .ConfigureAwait(true);

                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    return;
                }

                await ApplyPageAsync(result, cancellationToken).ConfigureAwait(true);
            }
            finally
            {
                _loadGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // Un refresco nuevo, el debounce o el cierre de la vista canceló esta consulta: no se pisa nada.
        }
        finally
        {
            bool canceled = cancellationToken.IsCancellationRequested;
            bool isCurrent;

            lock (_loadSync)
            {
                isCurrent = ReferenceEquals(_loadCancellation, cancellation);

                if (isCurrent)
                {
                    _loadCancellation = null;
                }
            }

            if (showBusy && (!canceled || isCurrent))
            {
                IsBusy = false;
            }

            cancellation.Dispose();
            Interlocked.Decrement(ref _loadInFlight);
        }
    }

    private void ScheduleSearchQuery()
    {
        lock (_timersSync)
        {
            _searchDebounceTimer?.Dispose();
            int version = ++_searchVersion;
            _pendingSearch = NormalizeSearch(SearchText);
            _searchDebounceTimer = new Timer(
                _ => OnSearchDebounceElapsed(version),
                null,
                SearchDebounce,
                Timeout.InfiniteTimeSpan);
        }
    }

    private void OnSearchDebounceElapsed(int version)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiContext(() =>
        {
            if (_disposed)
            {
                return;
            }

            string? search;

            lock (_timersSync)
            {
                if (version != _searchVersion)
                {
                    return;
                }

                _searchDebounceTimer?.Dispose();
                _searchDebounceTimer = null;
                search = _pendingSearch;
                _pendingSearch = null;
            }

            _ = LoadPageAsync(1, search, showBusy: true);
        });
    }

    private void CancelSearchDebounce()
    {
        lock (_timersSync)
        {
            _searchDebounceTimer?.Dispose();
            _searchDebounceTimer = null;
            _pendingSearch = null;
            _searchVersion++;
        }
    }

    private bool HasPendingSearchDebounce()
    {
        lock (_timersSync)
        {
            return _searchDebounceTimer is not null || _pendingSearch is not null;
        }
    }

    private void StartPeriodicRefresh()
    {
        if (RefreshInterval <= TimeSpan.Zero)
        {
            return;
        }

        lock (_timersSync)
        {
            _refreshTimer?.Dispose();
            _refreshTimer = new Timer(_ => OnRefreshTick(), null, RefreshInterval, RefreshInterval);
        }
    }

    private void StopPeriodicRefresh()
    {
        lock (_timersSync)
        {
            _refreshTimer?.Dispose();
            _refreshTimer = null;
        }
    }

    private void OnRefreshTick()
    {
        if (_disposed
            || !_isActive
            || HasPendingSearchDebounce()
            || Volatile.Read(ref _loadInFlight) > 0
            || Interlocked.CompareExchange(ref _refreshTickPending, 1, 0) != 0)
        {
            return;
        }

        RunOnUiContext(() => _ = RunAutomaticRefreshAsync());
    }

    private async Task RunAutomaticRefreshAsync()
    {
        try
        {
            if (_disposed
                || !_isActive
                || HasPendingSearchDebounce()
                || Volatile.Read(ref _loadInFlight) > 0)
            {
                return;
            }

            await LoadPageAsync(CurrentPage, NormalizeSearch(SearchText), showBusy: false).ConfigureAwait(true);
        }
        finally
        {
            Interlocked.Exchange(ref _refreshTickPending, 0);
        }
    }

    /// <summary>
    /// S140: al expandir una fila se piden las personas de ese lote. La consulta se hace directa —sin pasar por
    /// la consulta de la página— y el resultado se publica en la misma fila.
    /// </summary>
    private Task LoadRecipientsOnExpandAsync(HistoryBatchRow row) =>
        LoadRecipientsAsync(row, CancellationToken.None);

    /// <summary>
    /// S140: en cada refresco se vuelven a pedir las personas sólo de los lotes que siguen expandidos; los
    /// lotes cerrados no gastan ninguna consulta de personas.
    /// </summary>
    private async Task RefreshOpenRecipientsAsync(CancellationToken cancellationToken)
    {
        HistoryBatchRow[] open = Batches.Where(row => row.IsExpanded).ToArray();

        foreach (HistoryBatchRow row in open)
        {
            await LoadRecipientsAsync(row, cancellationToken).ConfigureAwait(true);
        }
    }

    private async Task LoadRecipientsAsync(HistoryBatchRow row, CancellationToken cancellationToken)
    {
        if (_disposed || row.IsLoadingRecipients)
        {
            return;
        }

        row.BeginRecipientsLoad();

        try
        {
            IReadOnlyList<BatchHistoryRecipient> recipients = await _query
                .QueryRecipientsAsync(row.BatchId, cancellationToken)
                .ConfigureAwait(true);

            if (_disposed || !Batches.Contains(row))
            {
                return;
            }

            row.ApplyRecipients(recipients, DateTime.UtcNow);
        }
        catch (OperationCanceledException)
        {
            // La consulta se canceló al iniciar otra carga o al cerrar la vista: no se pisa nada.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _ = exception;
        }
        finally
        {
            row.EndRecipientsLoad();
        }
    }

    private void CancelPendingLoad()
    {
        CancellationTokenSource? pending;

        lock (_loadSync)
        {
            pending = _loadCancellation;
            _loadCancellation = null;
        }

        TryCancel(pending);
    }

    private static void TryCancel(CancellationTokenSource? cancellation)
    {
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // La consulta anterior terminó justo mientras se cancelaba: no hay nada que detener.
        }
    }

    private void RunOnUiContext(Action action)
    {
        SynchronizationContext? context = _uiContext;

        if (context is not null && SynchronizationContext.Current != context)
        {
            context.Post(_ => action(), null);
            return;
        }

        action();
    }
}
