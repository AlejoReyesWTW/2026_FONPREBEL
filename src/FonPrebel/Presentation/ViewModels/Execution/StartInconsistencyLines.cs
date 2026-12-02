using System.IO;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Texto de la incongruencia que se detecta **antes de empezar** (§2.29, spec 0.30, regla 3): la PLANILLA llega
/// con importes en las celdas que el proceso llena. Hasta la spec 0.30 ese hallazgo vivía sólo en la alerta de la
/// pantalla, así que el analista lo veía y la bitácora de incongruencias quedaba vacía: se iba con la pantalla.
/// </summary>
/// <remarks>
/// Es una línea de bitácora con el archivo, la hoja, cuántas filas son y por qué hay que vaciarlas, como las demás
/// incongruencias de datos. No la escribe la vista: la escribe la comprobación previa, que es la que detectó el
/// hallazgo.
/// </remarks>
internal static class StartInconsistencyLines
{
    /// <summary>
    /// Línea de la PLANILLA que llegó con importes:
    /// <c>PLANILLA «AGOSTO 2026» («PLANILLA DE COBROS 2026.xlsx»): 3 filas de póliza ya traen un importe escrito en
    /// CUOTA MENSUAL o TOTAL MENSUAL POLIZA; …</c>
    /// </summary>
    /// <param name="planillaPath">Ruta configurada de la PLANILLA; se nombra sólo el archivo.</param>
    /// <param name="sheetName">Hoja elegida de la PLANILLA.</param>
    /// <param name="rows">Filas de póliza que ya traen un importe escrito.</param>
    internal static string FilledPolicyCells(string? planillaPath, string? sheetName, int rows)
    {
        string file = string.IsNullOrWhiteSpace(planillaPath)
            ? "el archivo configurado"
            : Path.GetFileName(planillaPath.Trim());

        string rowsText = rows == 1 ? "1 fila de póliza ya trae" : $"{rows} filas de póliza ya traen";

        return $"PLANILLA «{Sheet(sheetName)}» («{file}»): {rowsText} un importe escrito en CUOTA MENSUAL o en " +
               "TOTAL MENSUAL POLIZA. Esas dos columnas tienen que llegar vacías: el sistema no reemplaza los " +
               "valores que ya están establecidos y, con las celdas llenas, no puede calcular los totales.";
    }

    /// <summary>La hoja elegida, o el nombre que la pantalla usa cuando todavía no se eligió ninguna.</summary>
    private static string Sheet(string? sheetName) =>
        string.IsNullOrWhiteSpace(sheetName) ? "sin hoja elegida" : sheetName.Trim();
}
