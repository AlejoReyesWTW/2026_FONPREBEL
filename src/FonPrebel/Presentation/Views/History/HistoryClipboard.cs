using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Presentation.Views.History;

/// <summary>
/// S139 (§2.31): qué se copia de las tablas del Historial y cómo llega al portapapeles. Vive fuera de la vista
/// para que el menú contextual, el atajo Ctrl+C y el triple clic compartan un solo camino, y para que las
/// pruebas comprueben el texto exacto que se copia sin depender del portapapeles real de la máquina.
/// </summary>
public static class HistoryClipboard
{
    /// <summary>Separador entre columnas: al pegar en Excel cada campo cae en su propia columna.</summary>
    public const char ColumnSeparator = '\t';

    /// <summary>Aviso cuando otra aplicación tiene tomado el portapapeles.</summary>
    public const string ClipboardBusyNotice =
        "No se pudo copiar: otra aplicación tiene tomado el portapapeles. Inténtalo de nuevo.";

    /// <summary>Aviso cuando la celda está vacía y no hay nada que copiar.</summary>
    public const string EmptyNotice = "No hay nada que copiar en esa celda.";

    /// <summary>Valor de la celda: es lo que copia la opción «Copiar» del menú.</summary>
    public static string CellValue(TextBox cell)
    {
        ArgumentNullException.ThrowIfNull(cell);

        return cell.Text ?? string.Empty;
    }

    /// <summary>Lo seleccionado en la celda o, sin selección, su valor completo: es lo que copia Ctrl+C.</summary>
    public static string CellSelectionOrValue(TextBox cell)
    {
        ArgumentNullException.ThrowIfNull(cell);

        return cell.SelectionLength > 0 ? cell.SelectedText : CellValue(cell);
    }

    /// <summary>
    /// El tercer clic seguido sobre una celda selecciona todo su texto —la celda entera— y consume el clic para
    /// que el manejo nativo no lo devuelva a una palabra. El doble clic no se toca: el TextBox ya selecciona la
    /// palabra completa. Devuelve verdadero cuando el clic ya quedó atendido.
    /// </summary>
    public static bool AppliesTripleClick(TextBox cell, int clickCount)
    {
        ArgumentNullException.ThrowIfNull(cell);

        if (clickCount < 3)
        {
            return false;
        }

        cell.SelectAll();

        return true;
    }

    /// <summary>Una fila con sus celdas separadas por tabuladores, en el orden visible de las columnas.</summary>
    public static string JoinCells(params string?[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);

        return string.Join(ColumnSeparator, cells.Select(cell => cell ?? string.Empty));
    }

    /// <summary>
    /// El texto de la fila visible: en una persona, nombre, cédula, correo, estado del correo, tiempo y motivo;
    /// en un lote, código, fecha, estado, correos y PDFs. Nulo si el origen no es una fila de las tablas.
    /// </summary>
    public static string? RowText(object? row) => row switch
    {
        HistoryRecipientRow recipient => JoinCells(
            recipient.DisplayName,
            recipient.Cedula,
            recipient.Email,
            recipient.StatusLabel,
            recipient.DurationText,
            recipient.Reason),
        HistoryBatchRow batch => JoinCells(
            batch.Code,
            batch.DateText,
            batch.StatusText,
            batch.EmailsText,
            batch.PdfsText),
        _ => null,
    };

    /// <summary>
    /// Escribe el texto en el portapapeles por el camino que le pasen —en la aplicación,
    /// <see cref="WriteToSystemClipboard"/>, que llama a <see cref="Clipboard.SetText(string)"/> en el hilo de
    /// interfaz—. Si otra aplicación tiene tomado el portapapeles, devuelve falso sin tumbar la pantalla.
    /// </summary>
    public static bool TryWrite(string? text, Func<string, bool> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            return writer(text);
        }
        catch (ExternalException)
        {
            // El portapapeles está tomado por otro programa: se pierde la copia, no la pantalla.
            return false;
        }
    }

    /// <summary>La escritura real: Clipboard.SetText en el hilo de interfaz.</summary>
    public static bool WriteToSystemClipboard(string text)
    {
        Clipboard.SetText(text);

        return true;
    }
}
