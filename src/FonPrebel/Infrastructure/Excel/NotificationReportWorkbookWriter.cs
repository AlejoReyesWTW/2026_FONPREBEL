using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Escritor OpenXml del Excel del informe de notificaciones (T67, S119; T73, S128): tres hojas —«Notificados»,
/// «No notificados» y «Fases»—, cada una con la identificación del lote, la cabecera fija y su estilo, y
/// escritura en un solo paso con temporal en la misma carpeta y reemplazo atómico.
/// </summary>
public sealed class NotificationReportWorkbookWriter : INotificationReportWriter
{
    /// <summary>Ancho mínimo de columna, en caracteres: lo que necesita un encabezado corto como CÉDULA.</summary>
    public const double MinColumnWidth = 10;

    /// <summary>Ancho máximo de columna, en caracteres: ni el correo ni el motivo ocupan media pantalla.</summary>
    public const double MaxColumnWidth = 60;

    /// <summary>Caracteres de más que se le dejan a la columna sobre el texto más largo que guarda.</summary>
    private const double ColumnPadding = 2;

    private const string TitlePrefix = "Informe de notificaciones — lote ";

    private const string NoValue = "—";

    /// <inheritdoc />
    public void Write(string path, NotificationReport report)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(report);

        string full = Path.GetFullPath(path);
        string? folder = Path.GetDirectoryName(full);

        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
        }

        AtomicFileReplacement.TrySweepStaleTemporaries(full);
        string temporary = AtomicFileReplacement.TemporaryPathNextTo(full);

        try
        {
            CreateWorkbook(temporary, report);
            AtomicFileReplacement.Replace(temporary, full);
        }
        finally
        {
            AtomicFileReplacement.TryDelete(temporary);
        }
    }

    private static void CreateWorkbook(string path, NotificationReport report)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        WorkbookPart workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();

        WorkbookStylesPart stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
        stylesPart.Stylesheet = NotificationReportStyles.Create();
        stylesPart.Stylesheet.Save();

        Sheets sheets = workbookPart.Workbook.AppendChild(new Sheets());

        AddSheet(
            workbookPart,
            sheets,
            1,
            NotificationReportData.NotifiedSheet,
            report,
            NotificationReportData.NotifiedHeaders,
            report.Notified.Select(row => (IReadOnlyList<string>)[row.Cedula, row.FullName, row.Email, row.SentAt]));

        AddSheet(
            workbookPart,
            sheets,
            2,
            NotificationReportData.NotNotifiedSheet,
            report,
            NotificationReportData.NotNotifiedHeaders,
            report.NotNotified.Select(row =>
                (IReadOnlyList<string>)[row.Cedula, row.FullName, row.Email, row.Estado, row.Motivo]));

        AddSheet(
            workbookPart,
            sheets,
            3,
            NotificationReportData.PhasesSheet,
            report,
            NotificationReportData.PhaseHeaders,
            report.Phases.Select(row => (IReadOnlyList<string>)
                [NumberText(row.Number), row.Name, row.Status, row.Reason]),
            NotificationReportData.PhasesSheetTitle);

        workbookPart.Workbook.Save();
    }

    private static void AddSheet(
        WorkbookPart workbookPart,
        Sheets sheets,
        uint sheetId,
        string name,
        NotificationReport report,
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string>> rows,
        string? sheetTitle = null)
    {
        IReadOnlyList<IReadOnlyList<string>> dataRows = [.. rows];
        WorksheetPart worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        SheetData data = new();
        uint rowIndex = 1;

        // S128: la hoja identifica el lote antes de su tabla —código, período y momento de generación—.
        data.Append(BuildRow(rowIndex++, [TitlePrefix + report.BatchCode], NotificationReportStyles.TitleStyleIndex));
        data.Append(BuildRow(rowIndex++, ["Período: " + TextOrDash(report.PeriodLabel)], null));
        data.Append(BuildRow(rowIndex++, ["Generado: " + TextOrDash(report.GeneratedAt)], null));

        // S132(6): la hoja que lo necesita —«Fases»— dice encima de su tabla qué contiene.
        if (!string.IsNullOrWhiteSpace(sheetTitle))
        {
            data.Append(BuildRow(rowIndex++, [sheetTitle!], NotificationReportStyles.TitleStyleIndex));
        }

        uint headerRow = rowIndex++;
        data.Append(BuildRow(headerRow, headers, NotificationReportStyles.HeaderStyleIndex));

        foreach (IReadOnlyList<string> row in dataRows)
        {
            data.Append(BuildRow(rowIndex++, row, NotificationReportStyles.DataStyleIndex));
        }

        worksheetPart.Worksheet = new Worksheet(
            new SheetViews(new SheetView(FrozenPane(headerRow)) { WorkbookViewId = 0U }),
            new Columns(BuildColumns(headers, dataRows)),
            data);

        sheets.Append(new Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = sheetId,
            Name = name,
        });
    }

    /// <summary>§S128: la fila de encabezados no se desplaza al bajar por la tabla.</summary>
    private static Pane FrozenPane(uint headerRow) => new()
    {
        VerticalSplit = headerRow,
        TopLeftCell = "A" + NumberText(headerRow + 1),
        ActivePane = PaneValues.BottomLeft,
        State = PaneStateValues.Frozen,
    };

    /// <summary>Anchos de columna ajustados al texto más largo entre el encabezado y el contenido.</summary>
    private static IEnumerable<Column> BuildColumns(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        for (int index = 0; index < headers.Count; index++)
        {
            uint number = (uint)(index + 1);

            yield return new Column
            {
                Min = number,
                Max = number,
                Width = ColumnWidth(index, headers, rows),
                CustomWidth = true,
            };
        }
    }

    private static double ColumnWidth(int index, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        int longest = headers[index].Length;

        foreach (IReadOnlyList<string> row in rows)
        {
            if (index < row.Count && row[index] is { } value && value.Length > longest)
            {
                longest = value.Length;
            }
        }

        return Math.Clamp(longest + ColumnPadding, MinColumnWidth, MaxColumnWidth);
    }

    private static Row BuildRow(uint rowIndex, IReadOnlyList<string> values, uint? styleIndex)
    {
        Row row = new() { RowIndex = rowIndex };

        for (int index = 0; index < values.Count; index++)
        {
            Cell cell = new()
            {
                CellReference = Column(index + 1) + NumberText(rowIndex),
                DataType = CellValues.InlineString,
                InlineString = new InlineString(
                    new Text(values[index] ?? string.Empty)
                    {
                        Space = SpaceProcessingModeValues.Preserve,
                    }),
            };

            if (styleIndex is uint style)
            {
                cell.StyleIndex = style;
            }

            row.Append(cell);
        }

        return row;
    }

    private static string TextOrDash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? NoValue : value.Trim();

    private static string NumberText(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Column(int number)
    {
        string column = string.Empty;
        int value = number;

        while (value > 0)
        {
            int remainder = (value - 1) % 26;
            column = (char)('A' + remainder) + column;
            value = (value - 1) / 26;
        }

        return column;
    }
}
