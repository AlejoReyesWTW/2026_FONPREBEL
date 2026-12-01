using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// Agrupa las filas del detalle con la misma regla de la planilla (§3, punto 4): las filas seguidas que
/// comparten póliza forman un solo grupo con su total, y una fila que es concepto propio o de otra póliza
/// queda en su propio grupo.
/// </summary>
/// <remarks>
/// <para>
/// Se agrupa por <b>filas seguidas</b>, no por póliza suelta, porque el documento copia el bloque de la
/// planilla y tiene que poder cotejarse contra el archivo sin buscar: si la misma póliza aparece en dos
/// tramos separados, son dos tramos también en el PDF.
/// </para>
/// <para>
/// El total del grupo es el que la corrida escribió en la planilla, nunca una suma hecha acá. Si ninguna
/// fila del grupo lo trae, la planilla quedó incompleta y el documento no debe generarse: se lanza
/// <see cref="InvalidOperationException"/> en lugar de escribir un cero que parezca un dato.
/// </para>
/// </remarks>
public static class PdfReportGrouping
{
    /// <summary>Agrupa las filas en el orden recibido, que es el de la planilla.</summary>
    /// <exception cref="InvalidOperationException">
    /// Algún grupo no trae su total: la planilla quedó incompleta y ese jubilado no tiene documento (§3).
    /// </exception>
    public static IReadOnlyList<PdfReportGroup> Build(IEnumerable<PdfReportRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        List<PdfReportGroup> groups = [];
        List<PdfReportRow> current = [];
        string currentKey = string.Empty;
        int currentFirstRow = 0;
        int index = 0;

        foreach (PdfReportRow row in rows)
        {
            string key = Normalize(row.Poliza);

            bool continuesCurrent =
                current.Count > 0 &&
                key.Length > 0 &&
                currentKey.Length > 0 &&
                string.Equals(key, currentKey, StringComparison.OrdinalIgnoreCase);

            if (!continuesCurrent && current.Count > 0)
            {
                groups.Add(Close(currentKey, current, currentFirstRow));
                current = [];
            }

            if (current.Count == 0)
            {
                currentKey = key;
                currentFirstRow = index;
            }

            current.Add(row);
            index++;
        }

        if (current.Count > 0)
        {
            groups.Add(Close(currentKey, current, currentFirstRow));
        }

        return groups;
    }

    private static PdfReportGroup Close(string poliza, List<PdfReportRow> rows, int firstRow)
    {
        decimal? total = rows.Select(row => row.Total).FirstOrDefault(value => value.HasValue);

        if (total is null)
        {
            string grupo = poliza.Length == 0 ? "sin póliza" : $"de la póliza {poliza}";

            throw new InvalidOperationException(
                $"El grupo {grupo} que empieza en la fila {firstRow + 1} del detalle no trae total: la " +
                "planilla quedó incompleta y ese jubilado no tiene documento (§3).");
        }

        return new PdfReportGroup(poliza, total.Value, rows);
    }

    private static string Normalize(string? poliza) =>
        string.IsNullOrWhiteSpace(poliza) ? string.Empty : poliza.Trim();
}
