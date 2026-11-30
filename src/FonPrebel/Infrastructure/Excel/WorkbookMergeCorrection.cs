using System.Globalization;
using DocumentFormat.OpenXml;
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

        MergeCells mergeCells = worksheet.GetFirstChild<MergeCells>() ?? CreateMergeCells(worksheet);
        string reference = $"{column}{Text(merge.FirstRow)}:{column}{Text(merge.LastRow)}";
        bool exact = false;
        List<MergeCell> superseded = [];

        foreach (MergeCell existing in mergeCells.Elements<MergeCell>())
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
            return false;
        }

        foreach (MergeCell replaced in superseded)
        {
            replaced.Remove();
        }

        mergeCells.Append(new MergeCell { Reference = reference });
        RefreshCount(mergeCells);

        return true;
    }

    /// <summary>Inserta el contenedor de combinaciones respetando el orden que exige el esquema de la hoja.</summary>
    private static MergeCells CreateMergeCells(Worksheet worksheet)
    {
        MergeCells mergeCells = new();
        OpenXmlElement? following = worksheet.Elements<ConditionalFormatting>().FirstOrDefault();
        following ??= worksheet.Elements<DataValidations>().FirstOrDefault();
        following ??= worksheet.Elements<Hyperlinks>().FirstOrDefault();
        following ??= worksheet.Elements<PrintOptions>().FirstOrDefault();
        following ??= worksheet.Elements<PageMargins>().FirstOrDefault();
        following ??= worksheet.Elements<PageSetup>().FirstOrDefault();
        following ??= worksheet.Elements<HeaderFooter>().FirstOrDefault();

        if (following is null)
        {
            worksheet.Append(mergeCells);
        }
        else
        {
            worksheet.InsertBefore(mergeCells, following);
        }

        return mergeCells;
    }

    /// <summary>
    /// Mantiene el conteo que declara Excel al día: si el archivo lo traía, se recalcula después de crear o
    /// quitar combinaciones para no dejarle un número viejo.
    /// </summary>
    private static void RefreshCount(MergeCells mergeCells)
    {
        if (mergeCells.Count is null)
        {
            return;
        }

        mergeCells.Count = (uint)mergeCells.Elements<MergeCell>().Count();
    }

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
