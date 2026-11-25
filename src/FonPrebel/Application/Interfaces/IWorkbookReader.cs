namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Lectura de libros de Excel (Anexo H.3 y H.4). Devuelve los valores como texto tal cual están
/// guardados en la celda, sin convertirlos ni redondearlos: la precisión exacta es un requisito
/// (Anexo C.5) y convertir a un tipo numérico la altera.
/// </summary>
public interface IWorkbookReader
{
    /// <summary>
    /// Nombres de las hojas del libro, en el orden del archivo.
    /// Lanza <see cref="WorkbookReadException"/> si el archivo no existe, no se puede abrir o no es
    /// un libro de Excel.
    /// </summary>
    IReadOnlyList<string> ListSheets(string path);

    /// <summary>
    /// Contenido de una hoja: los encabezados de la primera fila con datos y las filas siguientes.
    /// Lanza <see cref="WorkbookReadException"/> si el libro se puede abrir pero la hoja no existe.
    /// </summary>
    WorkbookSheet ReadSheet(string path, string sheetName);
}

/// <summary>
/// Fila de una hoja, con el número real de fila del archivo y sus valores indexados por el texto del
/// encabezado. Un encabezado que la fila no trae no aparece en el diccionario.
/// </summary>
public sealed record WorkbookRow(int RowNumber, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>Valor de la columna, o cadena vacía cuando la fila no tiene esa celda.</summary>
    public string Value(string header) => Values.TryGetValue(header, out string? value) ? value : string.Empty;

    /// <summary>Indica si la fila trae un valor no vacío en esa columna.</summary>
    public bool Has(string header) => !string.IsNullOrWhiteSpace(Value(header));
}

/// <summary>
/// Contenido leído de una hoja. <see cref="Headers"/> conserva el texto exacto del archivo, en su
/// orden, porque las columnas se ubican por nombre y nunca por posición (Anexo H.3).
/// </summary>
public sealed record WorkbookSheet(
    string SheetName,
    IReadOnlyList<string> Headers,
    IReadOnlyList<WorkbookRow> Rows)
{
    /// <summary>Cantidad de filas de datos, sin contar el encabezado.</summary>
    public int Count => Rows.Count;
}

/// <summary>
/// Error de lectura de un libro, con el motivo en español para la bitácora y la pantalla
/// (apartado 2.17).
/// </summary>
public sealed class WorkbookReadException : Exception
{
    public WorkbookReadException(string message) : base(message)
    {
    }

    public WorkbookReadException(string message, Exception inner) : base(message, inner)
    {
    }
}
