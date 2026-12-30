using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Tests.Excel;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// T67/S119, T73/S128 y T79: el Excel del informe tiene exactamente dos hojas —«Notificados» y «No notificados»,
/// ninguna «Fases»— con sus encabezados y filas, se escribe en un solo paso —un fallo del reemplazo no deja un
/// Excel a medias ni temporales en la carpeta— y se presenta como pide la spec: cabeceras en negrita con verde
/// suave, columnas ajustadas, cabecera fija e identificación del lote en cada hoja.
/// </summary>
public sealed class NotificationReportWorkbookWriterTests
{
    private const string NotifiedSheet = NotificationReportData.NotifiedSheet;
    private const string NotNotifiedSheet = NotificationReportData.NotNotifiedSheet;

    [Fact]
    public void The_workbook_has_the_two_sheets_with_their_headers_and_rows()
    {
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        Assert.True(File.Exists(path));

        // T79: el informe tiene dos hojas y nada más: la hoja «Fases» ya no existe.
        Assert.Equal(["Notificados", "No notificados"], SheetNames(path));
        Assert.DoesNotContain("Fases", SheetNames(path));

        IReadOnlyList<IReadOnlyList<string>> notified = ReadSheet(path, NotifiedSheet);
        int notifiedHeader = HeaderIndex(notified, "CÉDULA");
        Assert.Equal(["CÉDULA", "NOMBRE", "CORREO", "FECHA DE ENVÍO"], notified[notifiedHeader]);
        Assert.Equal(["1", "ANA PEREZ", "ana@ejemplo.test", "15/08/2026 12:00"], notified[notifiedHeader + 1]);

        IReadOnlyList<IReadOnlyList<string>> notNotified = ReadSheet(path, NotNotifiedSheet);
        int notNotifiedHeader = HeaderIndex(notNotified, "CÉDULA");
        Assert.Equal(["CÉDULA", "NOMBRE", "CORREO", "ESTADO", "MOTIVO"], notNotified[notNotifiedHeader]);
        Assert.Equal(["2", "LUIS GOMEZ", "luis@ejemplo.test", "Fallido", "Outlook rechazó"], notNotified[notNotifiedHeader + 1]);
        Assert.Equal(["3", "PEDRO RUIZ", "pedro@ejemplo.test", "Pendiente", "—"], notNotified[notNotifiedHeader + 2]);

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

    [Fact]
    public void The_header_row_is_bold_with_the_soft_green_fill_and_dark_green_text()
    {
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        Stylesheet stylesheet = document.WorkbookPart!.WorkbookStylesPart!.Stylesheet;
        IReadOnlyList<CellFormat> formats = [.. stylesheet.GetFirstChild<CellFormats>()!.Elements<CellFormat>()];
        IReadOnlyList<Font> fonts = [.. stylesheet.GetFirstChild<Fonts>()!.Elements<Font>()];
        IReadOnlyList<Fill> fills = [.. stylesheet.GetFirstChild<Fills>()!.Elements<Fill>()];

        Row header = HeaderRow(document, NotifiedSheet, "CÉDULA");
        Cell headerCell = header.Elements<Cell>().First();
        uint headerStyle = headerCell.StyleIndex!.Value;

        Assert.NotEqual(0u, headerStyle);
        Assert.All(header.Elements<Cell>(), cell => Assert.Equal(headerStyle, cell.StyleIndex!.Value));

        CellFormat format = formats[(int)headerStyle];
        Font font = fonts[(int)format.FontId!.Value];
        Assert.NotNull(font.Bold);
        Assert.Equal("FF2E6B33", font.Color!.Rgb!.Value);

        Fill fill = fills[(int)format.FillId!.Value];
        Assert.Equal(PatternValues.Solid, fill.PatternFill!.PatternType!.Value);
        Assert.Equal("FFE4F2E0", fill.PatternFill.ForegroundColor!.Rgb!.Value);

        Row title = RowsOf(document, NotifiedSheet).First();
        uint titleStyle = title.Elements<Cell>().First().StyleIndex!.Value;
        Assert.NotEqual(0u, titleStyle);
        Assert.NotEqual(headerStyle, titleStyle);
        Assert.NotNull(fonts[(int)formats[(int)titleStyle].FontId!.Value].Bold);
    }

    [Fact]
    public void The_header_row_stays_frozen_on_every_sheet()
    {
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);

        foreach ((string sheet, string firstHeader) in new[]
                     {
                         (NotifiedSheet, "CÉDULA"),
                         (NotNotifiedSheet, "CÉDULA"),
                     })
        {
            WorksheetPart part = WorksheetPartOf(document, sheet);
            Row header = HeaderRow(document, sheet, firstHeader);
            Pane pane = part.Worksheet.GetFirstChild<SheetViews>()!.Elements<SheetView>().First().GetFirstChild<Pane>()!;

            Assert.Equal(PaneStateValues.Frozen, pane.State!.Value);
            Assert.Equal(header.RowIndex!.Value, (uint)pane.VerticalSplit!.Value);
            Assert.Equal("A" + (header.RowIndex.Value + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), pane.TopLeftCell!.Value);
        }
    }

    [Fact]
    public void The_columns_are_sized_from_the_header_and_the_content_within_limits()
    {
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        IReadOnlyList<Column> columns = [.. WorksheetPartOf(document, NotNotifiedSheet)
            .Worksheet.GetFirstChild<Columns>()!.Elements<Column>()];

        Assert.Equal(5, columns.Count);
        Assert.All(columns, column => Assert.True(column.CustomWidth!.Value));

        for (int index = 0; index < columns.Count; index++)
        {
            Assert.Equal((uint)(index + 1), columns[index].Min!.Value);
            Assert.Equal((uint)(index + 1), columns[index].Max!.Value);
            Assert.InRange(columns[index].Width!.Value, 10d, 60d);
        }

        // CÉDULA: el encabezado manda y el mínimo lo deja legible.
        Assert.Equal(10d, columns[0].Width!.Value);

        // NOMBRE: manda el contenido («PEDRO RUIZ», diez caracteres), no el encabezado.
        Assert.Equal(12d, columns[1].Width!.Value);

        // CORREO y MOTIVO: el texto largo ensancha la columna en vez de cortarse.
        Assert.Equal(20d, columns[2].Width!.Value);
        Assert.Equal(17d, columns[4].Width!.Value);
    }

    [Fact]
    public void A_very_long_text_caps_the_column_at_the_maximum_and_wraps_inside_it()
    {
        using TempDirectory folder = new();
        string longReason = new('x', 240);
        NotificationReport report = SampleReport() with
        {
            NotNotified =
            [
                new NotificationReportNotNotifiedRow(
                    "2",
                    "LUIS GOMEZ",
                    new string('a', 70) + "@ejemplo.test",
                    "Fallido",
                    longReason),
            ],
        };

        string path = WriteReport(folder, report);

        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        WorksheetPart part = WorksheetPartOf(document, NotNotifiedSheet);
        IReadOnlyList<Column> columns = [.. part.Worksheet.GetFirstChild<Columns>()!.Elements<Column>()];

        Assert.Equal(60d, columns[2].Width!.Value);
        Assert.Equal(60d, columns[4].Width!.Value);

        Stylesheet stylesheet = document.WorkbookPart!.WorkbookStylesPart!.Stylesheet;
        IReadOnlyList<CellFormat> formats = [.. stylesheet.GetFirstChild<CellFormats>()!.Elements<CellFormat>()];
        Row dataRow = RowsOf(document, NotNotifiedSheet)
            .Single(row => row.Elements<Cell>().First().InlineString?.InnerText == "2");
        uint dataStyle = dataRow.Elements<Cell>().Last().StyleIndex!.Value;

        Assert.NotEqual(0u, dataStyle);
        Assert.True(formats[(int)dataStyle].Alignment!.WrapText!.Value);
    }

    [Fact]
    public void Every_sheet_identifies_the_batch_with_its_period_and_generation_time()
    {
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        foreach ((string sheet, string firstHeader) in new[]
                 {
                     (NotifiedSheet, "CÉDULA"),
                     (NotNotifiedSheet, "CÉDULA"),
                 })
        {
            IReadOnlyList<IReadOnlyList<string>> rows = ReadSheet(path, sheet);
            int header = HeaderIndex(rows, firstHeader);
            string identification = string.Join(" | ", rows.Take(header).Select(row => string.Join(" ", row)));

            Assert.True(header > 0, $"La hoja «{sheet}» debe identificar el lote antes de la tabla.");
            Assert.Contains("2026-08-001", identification, StringComparison.Ordinal);
            Assert.Contains("agosto de 2026", identification, StringComparison.Ordinal);
            Assert.Contains("17/12/2026 10:45", identification, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_sheet_labels_the_data_month_and_the_execution_time()
    {
        // S156: dos etiquetas inequívocas en vez de «Período» y «Generado».
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        foreach ((string sheet, string firstHeader) in new[]
                 {
                     (NotifiedSheet, "CÉDULA"),
                     (NotNotifiedSheet, "CÉDULA"),
                 })
        {
            IReadOnlyList<IReadOnlyList<string>> rows = ReadSheet(path, sheet);
            int header = HeaderIndex(rows, firstHeader);
            string identification = string.Join(" | ", rows.Take(header).Select(row => string.Join(" ", row)));

            Assert.Contains("Datos de: agosto de 2026", identification, StringComparison.Ordinal);
            Assert.Contains("Ejecutado el: 17/12/2026 10:45", identification, StringComparison.Ordinal);
            Assert.Contains("Enviado desde: envios@ejemplo.test", identification, StringComparison.Ordinal);
            Assert.DoesNotContain("Período:", identification, StringComparison.Ordinal);
            Assert.DoesNotContain("Generado:", identification, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_sheet_writes_the_batch_duration_line_like_the_other_identification_lines()
    {
        using TempDirectory folder = new();
        NotificationReport report = SampleReport() with { Duration = new TimeSpan(0, 4, 12) };
        string path = WriteReport(folder, report);

        foreach ((string sheet, string firstHeader) in new[]
                 {
                     (NotifiedSheet, "CÉDULA"),
                     (NotNotifiedSheet, "CÉDULA"),
                 })
        {
            IReadOnlyList<IReadOnlyList<string>> rows = ReadSheet(path, sheet);
            int header = HeaderIndex(rows, firstHeader);
            string identification = string.Join(" | ", rows.Take(header).Select(row => string.Join(" ", row)));

            Assert.Contains("Duración: 00:04:12", identification, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_sheet_shows_a_dash_when_the_batch_has_no_duration()
    {
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        foreach ((string sheet, string firstHeader) in new[]
                 {
                     (NotifiedSheet, "CÉDULA"),
                     (NotNotifiedSheet, "CÉDULA"),
                 })
        {
            IReadOnlyList<IReadOnlyList<string>> rows = ReadSheet(path, sheet);
            int header = HeaderIndex(rows, firstHeader);
            string identification = string.Join(" | ", rows.Take(header).Select(row => string.Join(" ", row)));

            Assert.Contains("Duración: —", identification, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_written_workbook_has_no_schema_errors()
    {
        using TempDirectory folder = new();
        string path = WriteReport(folder, SampleReport());

        Assert.Empty(PackageErrors.All(path));
    }

    private static IReadOnlyList<string> SheetNames(string path)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);

        return
        [
            .. document.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>()
                .Select(sheet => sheet.Name!.Value ?? string.Empty),
        ];
    }

    private static string WriteReport(TempDirectory folder, NotificationReport report)
    {
        string path = Path.Combine(folder.Path, "Informe de notificaciones 2026-08-001.xlsx");
        new NotificationReportWorkbookWriter().Write(path, report);

        return path;
    }

    private static NotificationReport SampleReport() => new(
        "2026-08-001",
        [new NotificationReportNotifiedRow("1", "ANA PEREZ", "ana@ejemplo.test", "15/08/2026 12:00")],
        [
            new NotificationReportNotNotifiedRow("2", "LUIS GOMEZ", "luis@ejemplo.test", "Fallido", "Outlook rechazó"),
            new NotificationReportNotNotifiedRow("3", "PEDRO RUIZ", "pedro@ejemplo.test", "Pendiente", "—"),
        ])
    {
        PeriodLabel = "agosto de 2026",
        GeneratedAt = "17/12/2026 10:45",
        SenderAccount = "envios@ejemplo.test",
    };

    private static WorksheetPart WorksheetPartOf(SpreadsheetDocument document, string sheetName)
    {
        WorkbookPart workbook = document.WorkbookPart!;
        Sheet sheet = workbook.Workbook.Sheets!.Elements<Sheet>().Single(item => item.Name!.Value == sheetName);

        return (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);
    }

    private static IReadOnlyList<Row> RowsOf(SpreadsheetDocument document, string sheetName) =>
        [.. WorksheetPartOf(document, sheetName).Worksheet.Descendants<Row>().OrderBy(row => row.RowIndex?.Value ?? 0)];

    private static Row HeaderRow(SpreadsheetDocument document, string sheetName, string firstHeader) =>
        RowsOf(document, sheetName).Single(row => TextOf(row.Elements<Cell>().First()) == firstHeader);

    private static IReadOnlyList<IReadOnlyList<string>> ReadSheet(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);

        return [.. RowsOf(document, sheetName).Select(row => (IReadOnlyList<string>)[.. row.Elements<Cell>()
            .OrderBy(cell => cell.CellReference?.Value, StringComparer.Ordinal)
            .Select(TextOf)])];
    }

    private static int HeaderIndex(IReadOnlyList<IReadOnlyList<string>> rows, string firstHeader)
    {
        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index].Count > 0 && rows[index][0] == firstHeader)
            {
                return index;
            }
        }

        return -1;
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
