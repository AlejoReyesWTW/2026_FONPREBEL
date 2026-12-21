using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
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
/// S85 (§2.31) y S121: la vista del Historial. La caja de búsqueda, la lista de lotes y el indicador de expandir
/// cada fila están enlazados al ViewModel; las únicas acciones de escritura son las dos de la fila —descargar el
/// informe del lote y cancelar un lote con la corrida abierta— y el resto de la sección sigue de sólo lectura.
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

            // S121: las únicas acciones de la sección son las de paginar y las dos de cada fila —descargar
            // el informe del lote y cancelar un lote con la corrida abierta—. No hay ninguna otra: la
            // consulta no reanuda, no envía, no descarta y no borra.
            string[] commands = VisualTreeSearch.Find<Button>(view)
                .Select(button => BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path.Path ?? string.Empty)
                .Order(StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                new[]
                {
                    nameof(HistoryViewModel.NextPageCommand),
                    nameof(HistoryViewModel.PreviousPageCommand),
                    nameof(HistoryBatchRow.DownloadReportCommand),
                    nameof(HistoryBatchRow.DownloadReportCommand),
                    nameof(HistoryBatchRow.CancelBatchCommand),
                    nameof(HistoryBatchRow.CancelBatchCommand),
                }.Order(StringComparer.Ordinal),
                commands);
        });
    }

    [Fact]
    public async Task The_batch_row_has_the_excel_button_before_the_detail_toggle_and_the_cancel_action_for_open_runs()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(2, "FP-2026-11-002", BatchStatus.EJECUTANDO),
            Entry(1, "FP-2026-10-001"),
        ]);

        using HistoryViewModel viewModel = new(query, confirmation: new RecordingConfirmationDialog());
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            PageLayout layout = Assert.IsType<PageLayout>(view.Content);

            Assert.Equal("Historial y reportes", Assert.IsType<string>(layout.HeaderTitle));

            Button[] buttons = VisualTreeSearch.Find<Button>(view).ToArray();

            Button[] reportButtons = buttons
                .Where(button => BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path.Path
                    == nameof(HistoryBatchRow.DownloadReportCommand))
                .ToArray();

            Assert.Equal(2, reportButtons.Length);

            foreach (Button report in reportButtons)
            {
                HistoryBatchRow row = Assert.IsType<HistoryBatchRow>(report.DataContext);

                // S121: ícono de Excel y el texto emergente con el código del lote.
                Wpf.Ui.Controls.SymbolIcon icon = Assert.IsType<Wpf.Ui.Controls.SymbolIcon>(
                    Assert.IsType<Wpf.Ui.Controls.Button>(report).Icon);

                Assert.Equal(Wpf.Ui.Controls.SymbolRegular.DocumentTable24, icon.Symbol);
                Assert.Equal(
                    nameof(HistoryBatchRow.ReportToolTip),
                    BindingOperations.GetBinding(report, FrameworkElement.ToolTipProperty)?.Path.Path);
                Assert.Equal($"Descargar reporte del lote {row.Code}", Assert.IsType<string>(report.ToolTip));
                Assert.Equal(row.ReportToolTip, AutomationProperties.GetName(report));

                // El botón es hermano del que despliega el detalle, no hijo, y queda a su izquierda.
                ToggleButton toggle = Assert.Single(
                    VisualTreeSearch.Find<ToggleButton>(view),
                    item => ReferenceEquals(item.DataContext, row));

                Assert.Same(VisualTreeHelper.GetParent(report), VisualTreeHelper.GetParent(toggle));
                Assert.True(Grid.GetColumn(report) < Grid.GetColumn(toggle));
            }

            // S121: «Cancelar lote» aparece sólo en el lote con la corrida abierta.
            Button[] cancelButtons = buttons
                .Where(button => BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path.Path
                    == nameof(HistoryBatchRow.CancelBatchCommand))
                .ToArray();

            Assert.Equal(2, cancelButtons.Length);
            Assert.Equal(
                nameof(HistoryBatchRow.CanCancel),
                BindingOperations.GetBinding(cancelButtons[0], UIElement.VisibilityProperty)?.Path.Path);
            Assert.Equal(Visibility.Visible, cancelButtons[0].Visibility);
            Assert.Equal(Visibility.Collapsed, cancelButtons[1].Visibility);
            Assert.Equal("Cancelar lote", Assert.IsType<string>(cancelButtons[0].Content));
        });
    }

    /// <summary>S130: el botón «Cancelar lote» se ve en las filas no terminales y se oculta en las terminales.</summary>
    [Fact]
    public async Task S130_the_cancel_button_is_visible_for_every_non_terminal_row_and_hidden_for_terminal_ones()
    {
        BatchStatus[] statuses =
        [
            BatchStatus.LISTO,
            BatchStatus.LISTO_PARA_REANUDAR,
            BatchStatus.EJECUTANDO,
            BatchStatus.COMPLETADO,
            BatchStatus.CANCELADO_POR_ANALISTA,
        ];
        StubHistoryQuery query = new(() =>
            statuses.Select((status, index) => Entry(index + 1, $"FP-2026-11-{index + 1:000}", status)).ToArray());

        using HistoryViewModel viewModel = new(query, confirmation: new RecordingConfirmationDialog());
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            HistoryView view = new() { DataContext = viewModel };

            VisualTreeSearch.Realize(view);

            Button[] cancelButtons = VisualTreeSearch.Find<Button>(view)
                .Where(button => BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path.Path
                    == nameof(HistoryBatchRow.CancelBatchCommand))
                .ToArray();

            Assert.Equal(statuses.Length, cancelButtons.Length);

            foreach (Button button in cancelButtons)
            {
                HistoryBatchRow row = Assert.IsType<HistoryBatchRow>(button.DataContext);
                BatchStatus status = statuses[int.Parse(row.Code[^3..]) - 1];

                Assert.Equal(
                    BatchStatusRules.IsTerminal(status) ? Visibility.Collapsed : Visibility.Visible,
                    button.Visibility);
            }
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
                VisualTreeSearch.Find<TextBox>(view),
                box => BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path
                    == nameof(HistoryRecipientRow.DurationText));
            Assert.Contains(VisualTreeSearch.Find<TextBox>(view), box => box.Text == "12.4 s");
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

    /// <summary>
    /// S138 (§2.31, spec 0.48): los datos de las tablas se seleccionan y copian con Ctrl+C para pegarlos en
    /// Excel y buscarlos. En WPF el TextBlock no permite selección, así que la celda es un TextBox de sólo
    /// lectura, sin bordes ni fondo y con el mismo aspecto que la celda de antes; los encabezados siguen
    /// siendo TextBlock y no se copian.
    /// </summary>
    [Fact]
    public async Task S138_the_data_cells_are_selectable_and_copyable_while_the_headers_are_not()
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

            // La cédula de la persona es una caja de sólo lectura que el clic enfoca para copiar, sin bordes,
            // sin fondo y sin recorrerse con Tab: los controles de la fila —Excel, «Cancelar lote» y el
            // indicador de expandir— siguen a mano.
            TextBox cedula = SingleCell(view, nameof(HistoryRecipientRow.Cedula));

            Assert.True(cedula.IsReadOnly, "la celda se lee, no se edita.");
            Assert.False(cedula.IsTabStop, "la celda no se recorre con Tab.");
            Assert.False(cedula.IsReadOnlyCaretVisible);
            Assert.Equal(new Thickness(0), cedula.BorderThickness);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(cedula.Background).Color);
            Assert.Equal(new Thickness(0), cedula.Padding);
            Assert.Equal(13d, cedula.FontSize);
            Assert.Equal(TextWrapping.Wrap, cedula.TextWrapping);
            Assert.Equal(VerticalAlignment.Center, cedula.VerticalAlignment);

            // Lo seleccionado es exactamente el valor de la fila: es lo que se pega en Excel. WPF exige estar
            // en una ventana viva para dar el foco del teclado, y esta vista de prueba no cuelga de ninguna;
            // el foco del clic se comprueba por Focusable, y la copia por el comando que atiende Ctrl+C.
            Assert.True(cedula.Focusable, "el clic tiene que poder enfocar la celda para copiar.");
            Assert.Equal("8123456", cedula.Text);
            cedula.SelectAll();
            Assert.Equal("8123456", cedula.SelectedText);
            cedula.Select(0, 3);
            Assert.Equal("812", cedula.SelectedText);
            Assert.True(
                ApplicationCommands.Copy.CanExecute(null, cedula),
                "Ctrl+C tiene que poder copiar lo seleccionado en la celda.");

            TextBox email = SingleCell(view, nameof(HistoryRecipientRow.Email));
            email.SelectAll();
            Assert.Equal("ana@ejemplo.test", email.SelectedText);

            TextBox code = SingleCell(view, nameof(HistoryBatchRow.Code));
            code.SelectAll();
            Assert.Equal("FP-2026-11-001", code.SelectedText);

            // Los encabezados no se copian: siguen siendo TextBlock, sin caja que los seleccione.
            Assert.Contains(VisualTreeSearch.Find<TextBlock>(view), text => text.Text == "Cédula");
            Assert.Contains(VisualTreeSearch.Find<TextBlock>(view), text => text.Text == "Correo");
            Assert.DoesNotContain(VisualTreeSearch.Find<TextBox>(view), box => box.Text == "Cédula");

            // Mismo color que las celdas de antes —los encabezados son TextBlock y conservan el suyo— y el
            // brush lo pone el tema: en tema oscuro la celda no queda negra sobre fondo oscuro.
            TextBlock header = VisualTreeSearch.Find<TextBlock>(view).First(text => text.Text == "Cédula");

            Assert.Equal(
                Assert.IsType<SolidColorBrush>(header.Foreground).Color,
                Assert.IsType<SolidColorBrush>(cedula.Foreground).Color);

            Setter foreground = Assert.Single(
                cedula.Style.Setters.OfType<Setter>(),
                setter => setter.Property == TextBox.ForegroundProperty);

            Assert.Equal(
                "TextFillColorPrimaryBrush",
                Assert.IsType<DynamicResourceExtension>(foreground.Value).ResourceKey);
        });
    }

    /// <summary>La única caja de datos de la vista cuyo texto está enlazado a la propiedad pedida de la fila.</summary>
    private static TextBox SingleCell(HistoryView view, string property) =>
        Assert.Single(
            VisualTreeSearch.Find<TextBox>(view),
            box => BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path == property);
}
