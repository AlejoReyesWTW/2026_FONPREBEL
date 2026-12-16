using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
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

            // §2.31: la sección no tiene botones de acción: no reanuda, no envía, no descarta y no borra.
            Assert.Empty(VisualTreeSearch.Find<Button>(view));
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
    public async Task A_search_without_matches_shows_the_no_results_message_instead_of_the_empty_state()
    {
        StubHistoryQuery query = new(() => [Entry(1, "FP-2026-10-001")]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        viewModel.SearchText = "sin-coincidencias";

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
