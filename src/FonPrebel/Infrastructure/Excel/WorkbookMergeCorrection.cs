using System.Globalization;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Ajusta la combinación del grupo para que abarque <b>exactamente</b> sus filas (Anexo C.7 y A79).
///
/// El archivo llega como lo deja el analista —lo normal es que no tenga ninguna combinación—, así que se crea
/// cuando falta y se corrige cuando no coincide: una combinación más chica que el grupo se alarga, una más
/// grande se acorta y la que ya coincide no se toca. Nunca se mezclan filas de grupos distintos.
/// </summary>
/// <remarks>
/// Sólo se corrigen las combinaciones de una sola columna sobre la columna del total. Una combinación que
/// abarca varias columnas y pisa las filas del grupo no se puede acortar sin destruir lo que el analista armó:
/// se informa, no se toca y la verificación posterior rechaza la escritura, que es el camino seguro.
/// </remarks>
internal static class WorkbookMergeCorrection
{
    /// <summary>
    /// Deja la combinación del grupo con el rango exacto. Devuelve verdadero cuando creó o corrigió una
    /// combinación, y falso cuando ya era la correcta o no se pudo corregir.
    /// </summary>
    /// <param name="worksheet">Hoja que se está escribiendo.</param>
    /// <param name="column">Columna de la celda del total, ya resuelta por nombre de encabezado.</param>
    /// <param name="merge">Rango del grupo: su primera y su última fila.</param>
    /// <param name="skipped">Motivos de las combinaciones que no se pudieron corregir.</param>
    internal static bool Apply(
        Worksheet worksheet,
        string column,
        PlanillaFillMerge merge,
        List<string> skipped)
    {
        if (column.Length == 0 || merge.FirstRow >= merge.LastRow)
        {
            return false;
        }

        // El contenedor puede faltar —el caso normal— o venir del archivo en un puesto que el esquema no acepta:
        // se busca sin crear y, si ya existe, se deja en su puesto aunque la combinación ya sea la correcta.
        MergeCells? mergeCells = worksheet.GetFirstChild<MergeCells>();

        if (mergeCells is not null)
        {
            WorksheetSchemaOrder.Place(worksheet, mergeCells);
        }

        string reference = $"{column}{Text(merge.FirstRow)}:{column}{Text(merge.LastRow)}";
        bool exact = false;
        List<MergeCell> superseded = [];

        IEnumerable<MergeCell> existingMerges = mergeCells is null ? [] : mergeCells.Elements<MergeCell>();

        foreach (MergeCell existing in existingMerges)
        {
            if (!MergeRange.TryParse(existing.Reference?.Value, out MergeRange range))
            {
                continue;
            }

            if (range.IsExactly(reference))
            {
                exact = true;
                continue;
            }

            if (!range.Covers(column, merge.FirstRow, merge.LastRow))
            {
                continue;
            }

            if (!range.IsSingleColumn(column))
            {
                skipped.Add(
                    $"{reference}: no se puede corregir porque las filas del grupo están dentro de la " +
                    $"combinación {range.Text}, que abarca varias columnas.");

                return false;
            }

            superseded.Add(existing);
        }

        if (exact)
        {
            RefreshCount(mergeCells!);

            return false;
        }

        foreach (MergeCell replaced in superseded)
        {
            replaced.Remove();
        }

        mergeCells ??= CreateMergeCells(worksheet);
        mergeCells.Append(new MergeCell { Reference = reference });
        RefreshCount(mergeCells);

        return true;
    }

    /// <summary>Crea el contenedor de combinaciones y lo deja en el puesto que exige el esquema de la hoja.</summary>
    private static MergeCells CreateMergeCells(Worksheet worksheet)
    {
        MergeCells mergeCells = new();
        WorksheetSchemaOrder.Place(worksheet, mergeCells);

        return mergeCells;
    }

    /// <summary>
    /// Deja el conteo que declara Excel igual al número de combinaciones. No se conserva el que traía el archivo:
    /// un número viejo o ausente —el archivo entregado no tenía ninguno— es parte de lo que Excel repara.
    /// </summary>
    private static void RefreshCount(MergeCells mergeCells) =>
        mergeCells.Count = (uint)mergeCells.Elements<MergeCell>().Count();

    private static string Text(int row) => row.ToString(CultureInfo.InvariantCulture);

    /// <summary>Rango combinado de una hoja, descompuesto en sus dos esquinas.</summary>
    private readonly record struct MergeRange(string StartColumn, int StartRow, string EndColumn, int EndRow)
    {
        internal string Text => $"{StartColumn}{Text(StartRow)}:{EndColumn}{Text(EndRow)}";

        internal static bool TryParse(string? reference, out MergeRange range)
        {
            range = default;

            if (string.IsNullOrWhiteSpace(reference))
            {
                return false;
            }

            string[] parts = reference.Split(':');

            if (parts.Length is < 1 or > 2 ||
                !TryCorner(parts[0], out string startColumn, out int startRow) ||
                !TryCorner(parts[^1], out string endColumn, out int endRow))
            {
                return false;
            }

            range = new MergeRange(startColumn, startRow, endColumn, endRow);

            return true;
        }

        /// <summary>Indica si la combinación es una sola columna —la del grupo— con exactamente ese texto.</summary>
        internal bool IsExactly(string reference) =>
            string.Equals(Text, reference, StringComparison.OrdinalIgnoreCase);

        /// <summary>Indica si la combinación cubre alguna celda de esa columna en las filas del grupo.</summary>
        internal bool Covers(string column, int firstRow, int lastRow)
        {
            int groupColumn = ColumnIndex(column);

            return ColumnIndex(StartColumn) <= groupColumn &&
                   ColumnIndex(EndColumn) >= groupColumn &&
                   StartRow <= lastRow &&
                   EndRow >= firstRow;
        }

        internal bool IsSingleColumn(string column) =>
            string.Equals(StartColumn, column, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(EndColumn, column, StringComparison.OrdinalIgnoreCase);

        private static bool TryCorner(string corner, out string column, out int row)
        {
            column = new string([.. corner.TakeWhile(char.IsAsciiLetter)]).ToUpperInvariant();
            string digits = new([.. corner.Where(char.IsAsciiDigit)]);
            bool parsed = int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out row);

            return column.Length > 0 && parsed;
        }

        private static int ColumnIndex(string column)
        {
            int index = 0;

            foreach (char character in column)
            {
                index = (index * 26) + (character - 'A' + 1);
            }

            return index;
        }
    }
}
