using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Layout;
using FonPrebel.Tests.History;
using FonPrebel.Tests.Presentation;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.Views;

/// <summary>
/// S85 (§2.31): la vista del Historial. La caja de búsqueda, la lista de lotes y el indicador de expandir
/// cada fila están enlazados al ViewModel; la sección es de sólo lectura, sin botones de acción.
/// </summary>
public sealed class HistoryViewTests
{
    [Fact]
    public async Task The_view_binds_the_search_box_the_batch_list_and_the_row_expander_without_action_buttons()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(2, "FP-2026-11-002"),
            Entry(1, "FP-2026-10-001"),
        ]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Assert.IsType<PageLayout>(view.Content);

            TextBox search = Assert.IsType<TextBox>(view.FindName("SearchBox"));

            Assert.Equal(
                nameof(HistoryViewModel.SearchText),
                BindingOperations.GetBinding(search, TextBox.TextProperty)?.Path.Path);

            ItemsControl list = Assert.IsAssignableFrom<ItemsControl>(view.FindName("HistoryList"));

            Assert.Equal(
                nameof(HistoryViewModel.Batches),
                BindingOperations.GetBinding(list, ItemsControl.ItemsSourceProperty)?.Path.Path);

            // Un indicador de expandir/colapsar por fila, ligado a la expansión propia de su lote.
            ToggleButton[] toggles = VisualTreeSearch.Find<ToggleButton>(view).ToArray();

            Assert.Equal(2, toggles.Length);
            Assert.All(
                toggles,
                toggle =>
                {
                    BindingExpression? binding =
                        BindingOperations.GetBindingExpression(toggle, ToggleButton.IsCheckedProperty);

                    Assert.Equal(nameof(HistoryBatchRow.IsExpanded), binding?.ParentBinding.Path.Path);
                    Assert.Equal(BindingMode.TwoWay, binding?.ParentBinding.Mode);
                });

            // §2.31: la sección no tiene botones de acción: sólo los controles de paginación, que no
            // reanudan, no envían, no descartan y no borran.
            string[] commands = VisualTreeSearch.Find<Button>(view)
                .Select(button => BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path.Path ?? string.Empty)
                .Order(StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                new[] { nameof(HistoryViewModel.NextPageCommand), nameof(HistoryViewModel.PreviousPageCommand) }
                    .Order(StringComparer.Ordinal),
                commands);
        });
    }

    [Fact]
    public async Task Toggling_one_row_shows_only_its_detail_in_the_view()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(2, "FP-2026-11-002"),
            Entry(1, "FP-2026-10-001"),
        ]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            ToggleButton[] toggles = VisualTreeSearch.Find<ToggleButton>(view).ToArray();

            Assert.Equal(2, toggles.Length);

            toggles[0].IsChecked = true;

            Assert.True(viewModel.Batches[0].IsExpanded);
            Assert.False(viewModel.Batches[1].IsExpanded);

            view.UpdateLayout();

            Border[] details = VisualTreeSearch.Find<Border>(view)
                .Where(border => BindingOperations.GetBinding(border, UIElement.VisibilityProperty)?.Path.Path
                    == nameof(HistoryBatchRow.IsExpanded))
                .ToArray();

            Assert.Equal(2, details.Length);
            Assert.Equal(Visibility.Visible, details[0].Visibility);
            Assert.Equal(Visibility.Collapsed, details[1].Visibility);
        });
    }

    [Fact]
    public async Task Without_batches_the_view_shows_the_original_empty_message_and_hides_the_no_results_one()
    {
        StubHistoryQuery query = new(() => []);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            FrameworkElement empty = Assert.IsAssignableFrom<FrameworkElement>(view.FindName("EmptyState"));
            FrameworkElement noResults = Assert.IsAssignableFrom<FrameworkElement>(view.FindName("NoResultsState"));

            Assert.Equal(
                nameof(HistoryViewModel.IsEmpty),
                BindingOperations.GetBinding(empty, UIElement.VisibilityProperty)?.Path.Path);
            Assert.Equal(
                nameof(HistoryViewModel.HasNoResults),
                BindingOperations.GetBinding(noResults, UIElement.VisibilityProperty)?.Path.Path);
            Assert.Equal(Visibility.Visible, empty.Visibility);
            Assert.Equal(Visibility.Collapsed, noResults.Visibility);

            Assert.Contains(
                VisualTreeSearch.Find<TextBlock>(view),
                text => text.Text == "Todavía no hay lotes para consultar");
        });
    }

    [Fact]
    public async Task The_pagination_controls_show_the_page_indicator_and_disable_at_the_limits()
    {
        StubHistoryQuery query = new(() =>
            Enumerable.Range(1, 25)
                .Select(index => Entry(index, $"FP-2026-11-{index:000}"))
                .ToArray());

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Button previous = Assert.IsAssignableFrom<Button>(view.FindName("PreviousPageButton"));
            Button next = Assert.IsAssignableFrom<Button>(view.FindName("NextPageButton"));
            TextBlock indicator = Assert.IsAssignableFrom<TextBlock>(view.FindName("PaginationText"));

            Assert.Equal(
                nameof(HistoryViewModel.PreviousPageCommand),
                BindingOperations.GetBinding(previous, ButtonBase.CommandProperty)?.Path.Path);
            Assert.Equal(
                nameof(HistoryViewModel.NextPageCommand),
                BindingOperations.GetBinding(next, ButtonBase.CommandProperty)?.Path.Path);
            Assert.False(previous.IsEnabled);
            Assert.True(next.IsEnabled);
            Assert.Contains("Página 1 de 3", indicator.Text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task The_recipient_detail_shows_the_time_column_next_to_the_mail_status()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(
                1,
                "FP-2026-11-001",
                recipients:
                [
                    new BatchHistoryRecipient(
                        "8123456",
                        "Ana María",
                        "ana@ejemplo.test",
                        PdfStatus.GENERADO,
                        SendStatus.ENVIADO,
                        null,
                        SendStartedAtUtc: null,
                        SendDurationMs: 12_400),
                ]),
        ]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            ToggleButton toggle = Assert.Single(VisualTreeSearch.Find<ToggleButton>(view));
            toggle.IsChecked = true;
            view.UpdateLayout();

            Assert.Contains(VisualTreeSearch.Find<TextBlock>(view), text => text.Text == "Tiempo");
            Assert.Contains(
                VisualTreeSearch.Find<TextBlock>(view),
                text => BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path.Path
                    == nameof(HistoryRecipientRow.DurationText));
            Assert.Contains(VisualTreeSearch.Find<TextBlock>(view), text => text.Text == "12.4 s");
        });
    }

    [Fact]
    public async Task A_search_without_matches_shows_the_no_results_message_instead_of_the_empty_state()
    {
        StubHistoryQuery query = new(() => [Entry(1, "FP-2026-10-001")]);

        using HistoryViewModel viewModel = new(query);
        viewModel.SearchDebounce = TimeSpan.FromMilliseconds(20);
        await RefreshAsync(viewModel);

        viewModel.SearchText = "sin-coincidencias";
        await WaitUntilAsync(() => viewModel.HasNoResults);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            FrameworkElement empty = Assert.IsAssignableFrom<FrameworkElement>(view.FindName("EmptyState"));
            FrameworkElement noResults = Assert.IsAssignableFrom<FrameworkElement>(view.FindName("NoResultsState"));
            TextBlock message = Assert.IsType<TextBlock>(view.FindName("NoResultsMessage"));

            Assert.Equal(Visibility.Collapsed, empty.Visibility);
            Assert.Equal(Visibility.Visible, noResults.Visibility);
            Assert.Equal(
                nameof(HistoryViewModel.NoResultsText),
                BindingOperations.GetBinding(message, TextBlock.TextProperty)?.Path.Path);
            Assert.Contains("Ningún lote coincide", message.Text, StringComparison.Ordinal);
        });
    }
}
