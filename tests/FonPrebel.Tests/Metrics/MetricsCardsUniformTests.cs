using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Metrics;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;
using Card = Wpf.Ui.Controls.Card;

namespace FonPrebel.Tests.Metrics;

/// <summary>
/// S120: las tarjetas de Métricas se dibujan todas con la misma medida fija (ancho y alto) sin importar
/// su contenido, y el detalle que no cabe va debajo en un bloque desplegable que no cambia la medida de
/// la tarjeta.
/// </summary>
public sealed class MetricsCardsUniformTests
{
    [Fact]
    public async Task All_cards_are_drawn_with_the_same_fixed_size_whatever_their_content()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            Card[] cards = VisualTreeSearch.Find<Card>(view).ToArray();

            Assert.Equal(viewModel.Cards.Count, cards.Length);
            Assert.NotEmpty(cards);
            Assert.All(cards, card => Assert.False(double.IsNaN(card.Width), "La tarjeta no tiene ancho fijo."));
            Assert.All(cards, card => Assert.False(double.IsNaN(card.Height), "La tarjeta no tiene alto fijo."));
            Assert.Single(cards.Select(card => card.Width).Distinct());
            Assert.Single(cards.Select(card => card.Height).Distinct());
            Assert.All(cards, card => Assert.Equal(card.Width, card.ActualWidth, 1));
            Assert.All(cards, card => Assert.Equal(card.Height, card.ActualHeight, 1));
        });
    }

    [Fact]
    public async Task The_detail_is_collapsed_below_the_card_and_opens_without_changing_the_card_size()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            ToggleButton[] toggles = VisualTreeSearch.Find<ToggleButton>(view)
                .Where(toggle => toggle.Name == "DetailToggle")
                .ToArray();
            Border[] panels = VisualTreeSearch.Find<Border>(view)
                .Where(border => border.Name == "DetailPanel")
                .ToArray();
            Card[] cards = VisualTreeSearch.Find<Card>(view).ToArray();

            Assert.NotEmpty(toggles);
            Assert.Equal(toggles.Length, panels.Length);
            Assert.All(panels, panel => Assert.Equal(Visibility.Collapsed, panel.Visibility));

            Card first = cards[0];
            double width = first.ActualWidth;
            double height = first.ActualHeight;

            toggles[0].IsChecked = true;
            view.UpdateLayout();

            Assert.Equal(Visibility.Visible, panels[0].Visibility);
            Assert.Equal(width, first.ActualWidth, 1);
            Assert.Equal(height, first.ActualHeight, 1);

            toggles[0].IsChecked = false;
            view.UpdateLayout();

            Assert.Equal(Visibility.Collapsed, panels[0].Visibility);
        });
    }

    [Fact]
    public async Task Every_detail_panel_carries_the_title_of_its_own_card()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            TextBlock[] titles = VisualTreeSearch.Find<TextBlock>(view)
                .Where(block => block.Name == "DetailTitle")
                .ToArray();
            Border[] panels = VisualTreeSearch.Find<Border>(view)
                .Where(border => border.Name == "DetailPanel")
                .ToArray();

            Assert.NotEmpty(panels);
            Assert.Equal(panels.Length, titles.Length);

            // S129: el detalle pertenece a su tarjeta y lo dice con su título, sin depender de la de arriba.
            Assert.Equal(
                viewModel.Cards.Select(card => $"Detalle de: {card.Title}").ToArray(),
                titles.Select(block => block.Text).ToArray());
        });
    }

    private static async Task<MetricsViewModel> BuildViewModelAsync()
    {
        BatchSummary[] batches =
        [
            new(1, "2026-11-001", 2026, 11, BatchStatus.COMPLETADO, DateTime.UtcNow, 2),
            new(2, "2026-11-002", 2026, 11, BatchStatus.EJECUTANDO, DateTime.UtcNow, 1),
        ];

        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(1, "b@ejemplo.test", SendStatus.FALLIDO, PdfStatus.PENDIENTE),
            Recipient(2, null, SendStatus.PENDIENTE, PdfStatus.DESCARTADO),
        ];

        MetricsViewModel viewModel = new(new FakeStateQuery(batches), new FakeRecipients(recipients));

        await viewModel.RefreshCommand.ExecuteAsync(null);

        return viewModel;
    }

    private static BatchRecipient Recipient(
        int batchId,
        string? email,
        SendStatus send,
        PdfStatus pdf) =>
        new()
        {
            BatchId = batchId,
            Cedula = "100" + batchId,
            Email = email,
            SendStatus = send,
            PdfStatus = pdf,
        };
}

internal sealed class FakeStateQuery(IReadOnlyList<BatchSummary> batches) : IBatchStateQuery
{
    public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(null);

    public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(null);

    public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(batches);

    public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<RecoverableExecution?>(null);

    public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<PlanillaRestorePoint?>(null);
}

internal class FakeRecipients(IReadOnlyList<BatchRecipient> recipients) : IBatchRecipientService
{
    public int SingleBatchCalls { get; private set; }

    public int BatchRangeCalls { get; private set; }

    /// <summary>Devuelve fallo en la consulta masiva, como cuando la base local no responde (S126).</summary>
    public bool FailBatchRange { get; set; }

    public IReadOnlyList<int> LastBatchIds { get; private set; } = Array.Empty<int>();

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
        CancellationToken cancellationToken = default)
    {
        SingleBatchCalls++;

        return Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(
            recipients.Where(recipient => recipient.BatchId == batchId).ToArray()));
    }

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListByBatchIdsAsync(
        IReadOnlyList<int> batchIds,
        CancellationToken cancellationToken = default)
    {
        BatchRangeCalls++;
        LastBatchIds = batchIds;

        if (FailBatchRange)
        {
            return Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Failed(
                BatchOutcome.StorageUnavailable,
                "La base local no respondió."));
        }

        return Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(
            recipients.Where(recipient => batchIds.Contains(recipient.BatchId)).ToArray()));
    }

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListResendableAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(Array.Empty<BatchRecipient>()));

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListConfirmedSentAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(Array.Empty<BatchRecipient>()));

    public Task<BatchOperationResult<IReadOnlyList<BatchRecipient>>> ListRegenerablePdfAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult<IReadOnlyList<BatchRecipient>>.Ok(Array.Empty<BatchRecipient>()));
}
