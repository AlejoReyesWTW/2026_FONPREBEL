using System.Diagnostics;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S105 (T53): el ViewModel del Historial pagina contra la base, consulta al cambiar de página y espera
/// el debounce del buscador antes de hacer una sola consulta con el filtro, sin filtrar en memoria.
/// </summary>
public sealed class HistoryViewModelPagingTests
{
    [Fact]
    public void Default_refresh_interval_is_two_seconds_and_search_debounce_is_350_ms()
    {
        using HistoryViewModel viewModel = new(new StubHistoryQuery(() => []));

        Assert.Equal(TimeSpan.FromSeconds(2), viewModel.RefreshInterval);
        Assert.Equal(TimeSpan.FromMilliseconds(350), viewModel.SearchDebounce);
    }

    [Fact]
    public async Task Next_and_previous_query_the_database_for_the_requested_page()
    {
        StubHistoryQuery query = new(() => Entries(25));
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromHours(1);
        await WaitUntilIdleAsync(viewModel);
        query.ResetRequests();

        Assert.Equal(1, viewModel.CurrentPage);
        Assert.Equal(3, viewModel.TotalPages);
        Assert.Equal(25, viewModel.TotalCount);
        Assert.False(viewModel.PreviousPageCommand.CanExecute(null));
        Assert.True(viewModel.NextPageCommand.CanExecute(null));
        Assert.Contains("Página 1 de 3", viewModel.PaginationText, StringComparison.Ordinal);
        Assert.Contains("25 lotes", viewModel.PaginationText, StringComparison.Ordinal);

        await viewModel.NextPageCommand.ExecuteAsync(null);

        Assert.Equal(new HistoryQueryCall(2, null), Assert.Single(query.Requests));
        Assert.Equal(2, viewModel.CurrentPage);
        Assert.Equal(new[] { "FP-2026-11-011", "FP-2026-11-012" }, Codes(viewModel).Take(2).ToArray());
        Assert.True(viewModel.PreviousPageCommand.CanExecute(null));
        Assert.True(viewModel.NextPageCommand.CanExecute(null));

        query.ResetRequests();
        await viewModel.NextPageCommand.ExecuteAsync(null);

        Assert.Equal(new HistoryQueryCall(3, null), Assert.Single(query.Requests));
        Assert.Equal(3, viewModel.CurrentPage);
        Assert.Equal(5, viewModel.Batches.Count);
        Assert.True(viewModel.PreviousPageCommand.CanExecute(null));
        Assert.False(viewModel.NextPageCommand.CanExecute(null));

        query.ResetRequests();
        viewModel.NextPageCommand.Execute(null);
        await Task.Delay(80);
        Assert.Empty(query.Requests);
        Assert.Equal(3, viewModel.CurrentPage);

        query.ResetRequests();
        await viewModel.PreviousPageCommand.ExecuteAsync(null);

        Assert.Equal(new HistoryQueryCall(2, null), Assert.Single(query.Requests));
        Assert.Equal(2, viewModel.CurrentPage);
    }

    [Fact]
    public async Task Typing_in_search_waits_for_the_debounce_and_runs_a_single_query_from_page_one()
    {
        StubHistoryQuery query = new(() => Entries(25));
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromHours(1);
        await WaitUntilIdleAsync(viewModel);

        await viewModel.NextPageCommand.ExecuteAsync(null);
        Assert.Equal(2, viewModel.CurrentPage);

        query.ResetRequests();
        viewModel.SearchText = "persona";
        await Task.Delay(20);
        viewModel.SearchText = "persona1";
        await Task.Delay(20);
        viewModel.SearchText = " FP-2026-11-02 ";

        Assert.Empty(query.Requests);

        Stopwatch watch = Stopwatch.StartNew();
        await WaitUntilAsync(() => query.Requests.Count == 1, timeoutMilliseconds: 3000);
        watch.Stop();

        Assert.True(
            watch.Elapsed >= TimeSpan.FromMilliseconds(250),
            $"El debounce de 350 ms se venció demasiado rápido: {watch.Elapsed.TotalMilliseconds:0} ms.");
        Assert.Equal(new HistoryQueryCall(1, "FP-2026-11-02"), query.Requests[0]);
        Assert.Equal(1, viewModel.CurrentPage);

        await Task.Delay(250);

        Assert.Single(query.Requests);
        Assert.Contains(viewModel.Batches, row => row.Code == "FP-2026-11-022");
        Assert.All(viewModel.Batches, row => Assert.Contains("FP-2026-11-02", row.Code, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_filter_is_sent_to_the_query_and_the_view_does_not_filter_rows_in_memory()
    {
        StubHistoryQuery query = new(() => []);
        query.PageHandler = (_, _) => new BatchHistoryPage(
            new[] { Entry(9, "LOTE-QUE-NO-COINCIDE") },
            Page: 1,
            TotalCount: 1,
            PageSize: BatchHistoryPage.DefaultPageSize);
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromHours(1);
        viewModel.SearchDebounce = TimeSpan.FromMilliseconds(30);
        await WaitUntilIdleAsync(viewModel);
        query.ResetRequests();

        viewModel.SearchText = "ana@ejemplo";

        await WaitUntilAsync(() => query.Requests.Count == 1, timeoutMilliseconds: 2000);
        await WaitUntilAsync(() => viewModel.Batches.Count == 1, timeoutMilliseconds: 2000);

        Assert.Equal(new HistoryQueryCall(1, "ana@ejemplo"), query.Requests[0]);
        Assert.Equal("LOTE-QUE-NO-COINCIDE", Assert.Single(viewModel.Batches).Code);
        Assert.True(viewModel.HasVisibleBatches);
        Assert.False(viewModel.HasNoResults);
    }

    [Fact]
    public async Task A_search_without_results_keeps_the_no_results_state_distinct_from_the_empty_history()
    {
        StubHistoryQuery query = new(() => Entries(2));
        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromHours(1);
        viewModel.SearchDebounce = TimeSpan.FromMilliseconds(30);
        await WaitUntilIdleAsync(viewModel);

        viewModel.SearchText = "no-existe";

        await WaitUntilAsync(() => query.Requests.Count >= 2, timeoutMilliseconds: 2000);
        await WaitUntilAsync(() => viewModel.HasNoResults, timeoutMilliseconds: 2000);

        Assert.True(viewModel.HasNoResults);
        Assert.False(viewModel.IsEmpty);
        Assert.False(viewModel.HasVisibleBatches);
        Assert.Contains("Ningún lote coincide", viewModel.NoResultsText, StringComparison.Ordinal);
        Assert.Equal(1, viewModel.TotalPages);
        Assert.Equal(0, viewModel.TotalCount);
        Assert.False(viewModel.NextPageCommand.CanExecute(null));
    }

    [Fact]
    public async Task Without_batches_the_empty_history_state_stays_and_paginationShowsPageOne()
    {
        StubHistoryQuery query = new(() => []);
        using HistoryViewModel viewModel = new(query);
        await WaitUntilIdleAsync(viewModel);

        Assert.True(viewModel.IsEmpty);
        Assert.False(viewModel.HasNoResults);
        Assert.Equal(1, viewModel.TotalPages);
        Assert.False(viewModel.PreviousPageCommand.CanExecute(null));
        Assert.False(viewModel.NextPageCommand.CanExecute(null));
        Assert.Contains("Página 1 de 1", viewModel.PaginationText, StringComparison.Ordinal);
    }

    private static BatchHistoryEntry[] Entries(int count) =>
        Enumerable.Range(1, count)
            .Select(index => Entry(index, $"FP-2026-11-{index:000}"))
            .ToArray();

    private static string[] Codes(HistoryViewModel viewModel) =>
        viewModel.Batches.Select(row => row.Code).ToArray();
}
