using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Metrics;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;
using Wpf.Ui.Controls;
using Card = Wpf.Ui.Controls.Card;
using TextBlock = System.Windows.Controls.TextBlock;

namespace FonPrebel.Tests.Metrics;

/// <summary>
/// S120 y S133: las tarjetas de Métricas se dibujan todas con la misma medida base (244 de ancho por 200 de
/// alto) mientras están cerradas; el detalle vive dentro de la tarjeta, se abre con un chevron que cambia
/// entre abajo y arriba y, al abrirse, hace crecer la tarjeta hacia abajo sin ensancharla ni mover las demás.
/// </summary>
public sealed class MetricsCardsUniformTests
{
    [Fact]
    public async Task All_cards_are_drawn_with_the_same_base_size_while_closed()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            Card[] cards = VisualTreeSearch.Find<Card>(view).ToArray();

            Assert.Equal(viewModel.Cards.Count, cards.Length);
            Assert.NotEmpty(cards);
            Assert.All(cards, card => Assert.Equal(244, card.Width, 1));
            Assert.Single(cards.Select(card => card.ActualWidth).Distinct());
            Assert.Single(cards.Select(card => card.ActualHeight).Distinct());
            Assert.All(cards, card => Assert.Equal(200, card.ActualHeight, 1));
        });
    }

    [Fact]
    public async Task The_detail_is_inside_the_card_and_opening_it_grows_the_card_downwards()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            ToggleButton[] chevrons = VisualTreeSearch.Find<ToggleButton>(view)
                .Where(toggle => toggle.Name == "DetailChevron")
                .ToArray();
            Border[] panels = VisualTreeSearch.Find<Border>(view)
                .Where(border => border.Name == "DetailPanel")
                .ToArray();
            Card[] cards = VisualTreeSearch.Find<Card>(view).ToArray();

            Assert.NotEmpty(chevrons);
            Assert.Equal(chevrons.Length, panels.Length);
            Assert.All(panels, panel => Assert.Equal(Visibility.Collapsed, panel.Visibility));
            Assert.All(panels, panel => Assert.Contains(cards, card => VisualTreeSearch.IsInside(panel, card)));
            Assert.All(chevrons, toggle => Assert.Contains(cards, card => VisualTreeSearch.IsInside(toggle, card)));

            Card first = cards[0];
            double width = first.ActualWidth;
            double height = first.ActualHeight;

            ToggleButton firstChevron = Assert.Single(chevrons, toggle => VisualTreeSearch.IsInside(toggle, first));
            Border firstPanel = Assert.Single(panels, panel => VisualTreeSearch.IsInside(panel, first));

            firstChevron.IsChecked = true;
            view.UpdateLayout();

            Assert.Equal(Visibility.Visible, firstPanel.Visibility);
            Assert.Equal(width, first.ActualWidth, 1);
            Assert.True(
                first.ActualHeight > height,
                $"La tarjeta debe crecer al abrir el detalle: {first.ActualHeight} no supera {height}.");

            // La alineación de la grilla no se rompe: las demás tarjetas conservan su medida base.
            Assert.All(cards.Skip(1), card => Assert.Equal(height, card.ActualHeight, 1));
            Assert.All(cards.Skip(1), card => Assert.Equal(width, card.ActualWidth, 1));

            firstChevron.IsChecked = false;
            view.UpdateLayout();

            Assert.Equal(Visibility.Collapsed, firstPanel.Visibility);
            Assert.Equal(height, first.ActualHeight, 1);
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

    [Fact]
    public async Task The_view_has_no_detail_buttons_with_text()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            string[] texts = VisualTreeSearch.Find<TextBlock>(view).Select(block => block.Text).ToArray();
            string[] contents = VisualTreeSearch.Find<ContentControl>(view)
                .Select(control => control.Content as string)
                .Where(text => text is not null)
                .Select(text => text!)
                .ToArray();
            string[] visible = texts.Concat(contents).ToArray();

            Assert.DoesNotContain(visible, text => text.Contains("Ver detalle", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(visible, text => text.Contains("Ocultar detalle", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public async Task Every_card_has_a_chevron_that_changes_between_down_and_up_and_announces_its_action()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            ToggleButton[] chevrons = VisualTreeSearch.Find<ToggleButton>(view)
                .Where(toggle => toggle.Name == "DetailChevron")
                .ToArray();
            Card[] cards = VisualTreeSearch.Find<Card>(view).ToArray();

            Assert.Equal(cards.Length, chevrons.Length);

            foreach (ToggleButton chevron in chevrons)
            {
                Card owner = Assert.Single(cards, card => VisualTreeSearch.IsInside(chevron, card));
                string title = ((MetricCard)owner.DataContext).Title;
                SymbolIcon icon = Assert.Single(VisualTreeSearch.Find<SymbolIcon>(chevron));

                Assert.Equal(Visibility.Visible, chevron.Visibility);
                Assert.Equal(SymbolRegular.ChevronDown24, icon.Symbol);
                Assert.Equal($"Ver detalle de {title}", AutomationProperties.GetName(chevron));

                chevron.IsChecked = true;
                view.UpdateLayout();

                Assert.Equal(SymbolRegular.ChevronUp24, icon.Symbol);
                Assert.Equal($"Ocultar detalle de {title}", AutomationProperties.GetName(chevron));

                chevron.IsChecked = false;
                view.UpdateLayout();

                Assert.Equal(SymbolRegular.ChevronDown24, icon.Symbol);
                Assert.Equal($"Ver detalle de {title}", AutomationProperties.GetName(chevron));
            }
        });
    }

    [Fact]
    public async Task The_view_shows_the_requested_titles_and_no_period_comparison_card()
    {
        MetricsViewModel viewModel = await BuildViewModelAsync();

        StaTest.Run(() =>
        {
            MetricsView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view, 1180, 1800);

            string[] titles = VisualTreeSearch.Find<TextBlock>(view).Select(block => block.Text).ToArray();

            Assert.Contains("Lotes registrados", titles);
            Assert.Contains("Éxito de los procesos", titles);
            Assert.Contains("Correos", titles);
            Assert.Contains("PDFs generados", titles);
            Assert.Contains("Fallos por causa", titles);
            Assert.Contains("Tiempo medio por fase", titles);
            Assert.DoesNotContain("Comparación entre periodos", titles);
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
