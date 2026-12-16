using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Tests.History;

/// <summary>
/// Datos y dobles de las pruebas de la sección Historial (§2.31, S85): lotes armados a mano para probar
/// el filtrado y la expansión sin depender de la base, y la espera de la consulta que la pantalla dispara sola.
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
}

/// <summary>Consulta de historial de mentira: entrega los lotes que arme cada prueba, sin tocar la base.</summary>
internal sealed class StubHistoryQuery : IBatchHistoryQuery
{
    private readonly Func<IReadOnlyList<BatchHistoryEntry>> _load;

    internal StubHistoryQuery(Func<IReadOnlyList<BatchHistoryEntry>> load)
    {
        _load = load;
    }

    internal int Calls { get; private set; }

    public Task<IReadOnlyList<BatchHistoryEntry>> ListBatchesAsync(CancellationToken cancellationToken = default)
    {
        Calls++;

        return Task.FromResult(_load());
    }
}
