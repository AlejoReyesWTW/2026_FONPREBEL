using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Tests.History;

/// <summary>
/// Datos y dobles de las pruebas de la sección Historial (§2.31, S85): lotes armados a mano para probar
/// paginación, búsqueda, expansión y refresco sin depender de la base, y esperas acotadas de las consultas
/// que la pantalla dispara sola.
/// </summary>
internal static class HistoryTestData
{
    internal static readonly DateTime DefaultDate = new(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);

    internal static BatchHistoryEntry Entry(
        int batchId,
        string code,
        BatchStatus status = BatchStatus.COMPLETADO,
        int periodYear = 2026,
        int periodMonth = 11,
        DateTime? dateUtc = null,
        int pdfGenerated = 0,
        int totalRecipients = 0,
        BatchEmailCounts? emails = null,
        params BatchHistoryRecipient[] recipients) =>
        new(
            batchId,
            code,
            dateUtc ?? DefaultDate,
            status,
            periodYear,
            periodMonth,
            pdfGenerated,
            totalRecipients,
            emails ?? Emails(),
            recipients);

    internal static BatchEmailCounts Emails(
        int sent = 0,
        int pending = 0,
        int sending = 0,
        int failed = 0,
        int uncertain = 0) =>
        new(sent, pending, sending, failed, uncertain);

    internal static async Task RefreshAsync(HistoryViewModel viewModel)
    {
        await WaitUntilIdleAsync(viewModel);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        await WaitUntilIdleAsync(viewModel);
    }

    internal static async Task WaitUntilIdleAsync(HistoryViewModel viewModel)
    {
        for (int attempt = 0; attempt < 500 && viewModel.RefreshCommand.IsRunning; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(viewModel.RefreshCommand.IsRunning, "La consulta del historial no terminó a tiempo.");
    }

    internal static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 2000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);

        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail($"La condición no se cumplió dentro de {timeoutMilliseconds} ms.");
            }

            await Task.Delay(10);
        }
    }
}

/// <summary>Lo que el ViewModel pidió a la consulta: la página y el texto de búsqueda ya recortado.</summary>
internal sealed record HistoryQueryCall(int Page, string? SearchText);

/// <summary>Consulta de historial de mentira: entrega los lotes que arme cada prueba, sin tocar la base.</summary>
internal sealed class StubHistoryQuery : IBatchHistoryQuery
{
    private readonly Func<IReadOnlyList<BatchHistoryEntry>> _load;
    private readonly object _sync = new();
    private readonly List<HistoryQueryCall> _requests = new();
    private readonly List<int> _recipientRequests = new();
    private int _calls;

    internal StubHistoryQuery(Func<IReadOnlyList<BatchHistoryEntry>> load)
    {
        _load = load;
    }

    internal int Calls => Volatile.Read(ref _calls);

    internal IReadOnlyList<HistoryQueryCall> Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToArray();
            }
        }
    }

    /// <summary>Permite reemplazar la respuesta paginada para probar que el ViewModel confía en la consulta.</summary>
    internal Func<int, string?, BatchHistoryPage>? PageHandler { get; set; }

    /// <summary>Lotes cuyas personas pidió el ViewModel con <see cref="QueryRecipientsAsync"/> (S140).</summary>
    internal IReadOnlyList<int> RecipientRequests
    {
        get
        {
            lock (_sync)
            {
                return _recipientRequests.ToArray();
            }
        }
    }

    /// <summary>Permite retener la respuesta de las personas para observar el estado «Cargando personas…».</summary>
    internal Func<int, CancellationToken, Task<IReadOnlyList<BatchHistoryRecipient>>>? RecipientHandler { get; set; }

    internal void ResetRequests()
    {
        lock (_sync)
        {
            _requests.Clear();
        }

        Interlocked.Exchange(ref _calls, 0);
    }

    internal void ResetRecipientRequests()
    {
        lock (_sync)
        {
            _recipientRequests.Clear();
        }
    }

    public Task<IReadOnlyList<BatchHistoryEntry>> ListBatchesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _calls);

        return Task.FromResult(_load());
    }

    public Task<BatchHistoryPage> QueryPageAsync(
        int page,
        string? searchText = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _calls);

        lock (_sync)
        {
            _requests.Add(new HistoryQueryCall(page, searchText));
        }

        if (PageHandler is not null)
        {
            return Task.FromResult(PageHandler(page, searchText));
        }

        IReadOnlyList<BatchHistoryEntry> all = _load();
        string needle = searchText?.Trim() ?? string.Empty;
        IReadOnlyList<BatchHistoryEntry> filtered = needle.Length == 0
            ? all
            : all.Where(entry =>
                    entry.Code.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || entry.Recipients.Any(recipient =>
                        (recipient.Email ?? string.Empty).Contains(needle, StringComparison.OrdinalIgnoreCase)))
                .ToArray();

        const int size = BatchHistoryPage.DefaultPageSize;
        int totalPages = filtered.Count == 0 ? 0 : (filtered.Count + size - 1) / size;
        int effectivePage = totalPages == 0 ? 1 : Math.Min(Math.Max(1, page), totalPages);
        IReadOnlyList<BatchHistoryEntry> entries = filtered
            .Skip((effectivePage - 1) * size)
            .Take(size)
            .ToArray();

        return Task.FromResult(new BatchHistoryPage(entries, effectivePage, filtered.Count, size));
    }

    public Task<IReadOnlyList<BatchHistoryRecipient>> QueryRecipientsAsync(
        int batchId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            _recipientRequests.Add(batchId);
        }

        if (RecipientHandler is not null)
        {
            return RecipientHandler(batchId, cancellationToken);
        }

        BatchHistoryEntry? entry = _load().FirstOrDefault(item => item.BatchId == batchId);

        return Task.FromResult<IReadOnlyList<BatchHistoryRecipient>>(entry?.Recipients ?? []);
    }
}
