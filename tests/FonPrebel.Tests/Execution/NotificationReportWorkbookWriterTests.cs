using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// T67/S119: el Excel del informe tiene las dos hojas con sus encabezados y filas, y se escribe en un solo
/// paso: un fallo del reemplazo no deja un Excel a medias ni temporales en la carpeta.
/// </summary>
public sealed class NotificationReportWorkbookWriterTests
{
    [Fact]
    public void The_workbook_has_the_two_sheets_with_their_headers_and_rows()
    {
        using TempDirectory folder = new();
        string path = Path.Combine(folder.Path, "Informe de notificaciones 2026-08-001.xlsx");
        NotificationReport report = SampleReport();

        new NotificationReportWorkbookWriter().Write(path, report);

        Assert.True(File.Exists(path));

        IReadOnlyList<IReadOnlyList<string>> notified = ReadSheet(path, "Notificados");
        Assert.Equal(["CÉDULA", "NOMBRE", "CORREO", "FECHA DE ENVÍO"], notified[0]);
        Assert.Equal(["1", "ANA PEREZ", "ana@ejemplo.test", "15/08/2026 12:00"], notified[1]);

        IReadOnlyList<IReadOnlyList<string>> notNotified = ReadSheet(path, "No notificados");
        Assert.Equal(["CÉDULA", "NOMBRE", "CORREO", "ESTADO", "MOTIVO"], notNotified[0]);
        Assert.Equal(["2", "LUIS GOMEZ", "luis@ejemplo.test", "Fallido", "Outlook rechazó"], notNotified[1]);
        Assert.Equal(["3", "PEDRO RUIZ", "pedro@ejemplo.test", "Pendiente", "—"], notNotified[2]);

        Assert.Empty(Directory.GetFiles(folder.Path, "*.escribiendo-*"));
    }

    [Fact]
    public void A_failed_atomic_replacement_leaves_the_original_intact_and_no_partial_workbook()
    {
        using TempDirectory folder = new();
        string path = Path.Combine(folder.Path, "Informe de notificaciones 2026-08-001.xlsx");
        byte[] original = [1, 2, 3, 4];
        File.WriteAllBytes(path, original);

        NotificationReportWorkbookWriter writer = new();

        using (FileStream held = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<WorkbookWriteException>(() => writer.Write(path, SampleReport()));
        }

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(folder.Path));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.escribiendo-*"));
    }

    private static NotificationReport SampleReport() => new(
        "2026-08-001",
        [new NotificationReportNotifiedRow("1", "ANA PEREZ", "ana@ejemplo.test", "15/08/2026 12:00")],
        [
            new NotificationReportNotNotifiedRow("2", "LUIS GOMEZ", "luis@ejemplo.test", "Fallido", "Outlook rechazó"),
            new NotificationReportNotNotifiedRow("3", "PEDRO RUIZ", "pedro@ejemplo.test", "Pendiente", "—"),
        ]);

    private static IReadOnlyList<IReadOnlyList<string>> ReadSheet(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        WorkbookPart workbook = document.WorkbookPart!;
        Sheet sheet = workbook.Workbook.Sheets!.Elements<Sheet>().Single(item => item.Name!.Value == sheetName);
        WorksheetPart part = (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);

        return [.. part.Worksheet.Descendants<Row>()
            .OrderBy(row => row.RowIndex?.Value ?? 0)
            .Select(row => (IReadOnlyList<string>)[.. row.Elements<Cell>()
                .OrderBy(cell => cell.CellReference?.Value, StringComparer.Ordinal)
                .Select(TextOf)])];
    }

    private static string TextOf(Cell cell)
    {
        if (cell.InlineString is { } inline)
        {
            return inline.InnerText;
        }

        return cell.CellValue?.Text ?? string.Empty;
    }
}
