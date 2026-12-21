using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views.History;

namespace FonPrebel.Presentation.Views;

/// <summary>
/// Vista de la sección «Historial y reportes» (§2.31, S85 y S121): tabla de lotes con búsqueda y detalle
/// expandible, con el botón de Excel de cada fila y la acción para cancelar un lote con la corrida abierta.
/// S138: los datos de las tablas son celdas de sólo lectura que se seleccionan y se copian con Ctrl+C.
/// S139: cada celda de datos tiene su menú contextual —«Copiar» y «Copiar fila», con tabuladores—, el triple
/// clic selecciona el texto entero de la celda y Ctrl+C escribe en el portapapeles por el mismo camino que el
/// menú, avisando si otra aplicación lo tiene tomado. Toda la lógica de la consulta vive en el ViewModel; la
/// vista sólo pide una lectura nueva cada vez que se muestra, para que los lotes creados desde la última vez
/// aparezcan al abrir la sección.
/// </summary>
public partial class HistoryView : UserControl
{
    private static readonly TimeSpan CopyNoticeDuration = TimeSpan.FromSeconds(4);

    private DispatcherTimer? _copyNoticeTimer;

    public HistoryView()
    {
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// Escritura del portapapeles de las celdas (S139). Las pruebas la reemplazan para comprobar el texto que se
    /// copia sin depender del portapapeles real de la máquina, que puede estar tomado por otro programa.
    /// </summary>
    internal Func<string, bool> ClipboardWriter { get; set; } = HistoryClipboard.WriteToSystemClipboard;

    /// <summary>«Copiar»: el valor de la celda, tal como se lee en la tabla.</summary>
    internal bool CopyCell(TextBox cell)
    {
        ArgumentNullException.ThrowIfNull(cell);

        return CopyText(HistoryClipboard.CellValue(cell));
    }

    /// <summary>«Copiar fila»: la fila completa separada por tabuladores, en el orden visible de las columnas.</summary>
    internal bool CopyRow(object? row)
    {
        string? text = HistoryClipboard.RowText(row);

        return text is not null && CopyText(text);
    }

    /// <summary>
    /// S139: Ctrl+C con una selección activa escribe en el portapapeles lo seleccionado —o el valor completo de
    /// la celda si no hay selección—, sin depender del comando nativo. Devuelve verdadero cuando la tecla era
    /// esta y ya quedó atendida; cualquier otra tecla sigue su camino.
    /// </summary>
    internal bool TryHandleCellKey(TextBox cell, Key key, ModifierKeys modifiers)
    {
        ArgumentNullException.ThrowIfNull(cell);

        if (key != Key.C || (modifiers & ModifierKeys.Control) != ModifierKeys.Control)
        {
            return false;
        }

        CopyText(HistoryClipboard.CellSelectionOrValue(cell));

        return true;
    }

    private bool CopyText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            ShowCopyNotice(HistoryClipboard.EmptyNotice);

            return false;
        }

        bool copied = HistoryClipboard.TryWrite(text, ClipboardWriter);

        ShowCopyNotice(copied ? string.Empty : HistoryClipboard.ClipboardBusyNotice);

        return copied;
    }

    /// <summary>Muestra un aviso breve bajo la pista de copiar; con el texto vacío lo quita.</summary>
    private void ShowCopyNotice(string message)
    {
        _copyNoticeTimer?.Stop();

        CopyNotice.Text = message;
        CopyNotice.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (message.Length == 0)
        {
            return;
        }

        _copyNoticeTimer ??= CreateCopyNoticeTimer();
        _copyNoticeTimer.Start();
    }

    private DispatcherTimer CreateCopyNoticeTimer()
    {
        DispatcherTimer timer = new() { Interval = CopyNoticeDuration };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            CopyNotice.Text = string.Empty;
            CopyNotice.Visibility = Visibility.Collapsed;
        };

        return timer;
    }

    private void OnCopyCellClick(object sender, RoutedEventArgs e)
    {
        if (CellOf(sender) is TextBox cell)
        {
            CopyCell(cell);
        }
    }

    private void OnCopyRowClick(object sender, RoutedEventArgs e)
    {
        if (CellOf(sender) is TextBox cell)
        {
            CopyRow(cell.DataContext);
        }
    }

    /// <summary>La celda sobre la que se abrió el menú: WPF deja el menú apuntando a la caja pulsada.</summary>
    private static TextBox? CellOf(object sender) =>
        (sender as MenuItem)?.Parent is ContextMenu { PlacementTarget: TextBox cell } ? cell : null;

    /// <summary>S139: el tercer clic seguido selecciona todo el texto de la celda; el doble clic es nativo.</summary>
    private void OnCellPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox cell && HistoryClipboard.AppliesTripleClick(cell, e.ClickCount))
        {
            e.Handled = true;
        }
    }

    private void OnCellPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is TextBox cell && TryHandleCellKey(cell, e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is HistoryViewModel viewModel)
        {
            viewModel.Activate();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _copyNoticeTimer?.Stop();

        if (DataContext is HistoryViewModel viewModel)
        {
            viewModel.Deactivate();
        }
    }
}
