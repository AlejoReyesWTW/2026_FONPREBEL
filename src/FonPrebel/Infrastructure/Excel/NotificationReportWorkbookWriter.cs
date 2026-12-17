using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Escritor OpenXml del Excel del informe de notificaciones (T67, S119): dos hojas —«Notificados» y
/// «No notificados»— y escritura en un solo paso con temporal en la misma carpeta y reemplazo atómico.
/// </summary>
public sealed class NotificationReportWorkbookWriter : INotificationReportWriter
{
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
        Sheets sheets = workbookPart.Workbook.AppendChild(new Sheets());

        AddSheet(
            workbookPart,
            sheets,
            1,
            NotificationReportData.NotifiedSheet,
            NotificationReportData.NotifiedHeaders,
            report.Notified.Select(row => (IReadOnlyList<string>)[row.Cedula, row.FullName, row.Email, row.SentAt]));

        AddSheet(
            workbookPart,
            sheets,
            2,
            NotificationReportData.NotNotifiedSheet,
            NotificationReportData.NotNotifiedHeaders,
            report.NotNotified.Select(row =>
                (IReadOnlyList<string>)[row.Cedula, row.FullName, row.Email, row.Estado, row.Motivo]));

        workbookPart.Workbook.Save();
    }

    private static void AddSheet(
        WorkbookPart workbookPart,
        Sheets sheets,
        uint sheetId,
        string name,
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string>> rows)
    {
        WorksheetPart worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        SheetData data = new();
        uint rowIndex = 1;

        data.Append(BuildRow(rowIndex++, headers));

        foreach (IReadOnlyList<string> row in rows)
        {
            data.Append(BuildRow(rowIndex++, row));
        }

        worksheetPart.Worksheet = new Worksheet(data);

        sheets.Append(new Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = sheetId,
            Name = name,
        });
    }

    private static Row BuildRow(uint rowIndex, IReadOnlyList<string> values)
    {
        Row row = new() { RowIndex = rowIndex };

        for (int index = 0; index < values.Count; index++)
        {
            row.Append(new Cell
            {
                CellReference = Column(index + 1) + rowIndex.ToString(CultureInfo.InvariantCulture),
                DataType = CellValues.InlineString,
                InlineString = new InlineString(
                    new Text(values[index] ?? string.Empty)
                    {
                        Space = SpaceProcessingModeValues.Preserve,
                    }),
            });
        }

        return row;
    }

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
