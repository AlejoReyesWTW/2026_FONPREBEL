using System.Diagnostics;
using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Tests.Configuration;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// A61: el lector del propio aplicativo no puede negarle al aplicativo la escritura del mismo libro.
///
/// El defecto medido: mientras <see cref="OpenXmlWorkbookReader"/> tenía el libro abierto, la comprobación de
/// escritura de la ruta de la PLANILLA (<see cref="FileRouteValidation.ValidatePlanillaInput"/>) recibía
/// <c>IOException 0x80070020</c> —violación de compartición— y el analista veía «ciérrala si está abierta en
/// Excel» con el libro cerrado, sin poder guardar.
/// </summary>
public sealed class OpenXmlWorkbookSharingTests : IDisposable
{
    private readonly string _folder;
    private readonly OpenXmlWorkbookReader _reader = new();

    public OpenXmlWorkbookSharingTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-sharing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>
    /// La comprobación de escritura de la PLANILLA tiene que pasar mientras el lector está leyendo ese mismo
    /// libro: son dos operaciones del mismo aplicativo y no un libro abierto en Excel.
    /// </summary>
    [Fact]
    public void The_planilla_route_stays_valid_while_the_reader_is_reading_that_book()
    {
        const int ReadsToObserve = 8;

        string path = Workbook("planilla.xlsx", dataRows: 400);
        int reads = 0;

        using CancellationTokenSource stop = new();

        Thread reading = new(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    _reader.ReadSheet(path, "AGOSTO 2026");
                }
                catch (WorkbookReadException)
                {
                    // Una lectura fallida no cambia lo que se mide: sólo importa la ventana en que el
                    // archivo está abierto por el lector.
                }

                Interlocked.Increment(ref reads);
            }
        })
        {
            IsBackground = true,
            Name = "lector-planilla",
        };

        reading.Start();

        int probes = 0;
        int rejected = 0;
        string lastMessage = string.Empty;

        try
        {
            // Se espera a que el lector esté leyendo de verdad y se comprueba la ruta mientras sigue leyendo.
            bool started = SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 1, TimeSpan.FromSeconds(20));
            Assert.True(started, "El lector no llegó a abrir el libro.");

            int limit = Volatile.Read(ref reads) + ReadsToObserve;

            while (Volatile.Read(ref reads) < limit && probes < 200_000)
            {
                probes++;

                ValidationResult result = FileRouteValidation.ValidatePlanillaInput(path);

                if (!result.IsValid)
                {
                    rejected++;
                    lastMessage = result.Message;
                }
            }
        }
        finally
        {
            stop.Cancel();
            reading.Join(TimeSpan.FromSeconds(30));
        }

        Assert.True(probes > 0, "No se llegó a comprobar la ruta con el libro abierto por el lector.");
        Assert.True(Volatile.Read(ref reads) >= 2, "El lector no llegó a leer el libro dos veces.");
        Assert.True(
            rejected == 0,
            $"La comprobación de escritura se rechazó {rejected} de {probes} veces mientras el lector leía " +
            $"({Volatile.Read(ref reads)} lecturas). Último motivo: {lastMessage}");
    }

    /// <summary>Dos lecturas del mismo libro pueden convivir: el lector no se niega a sí mismo el archivo.</summary>
    [Fact]
    public void Two_reads_of_the_same_book_can_happen_at_the_same_time()
    {
        string path = Workbook("dos-lecturas.xlsx", dataRows: 400);
        int reads = 0;

        using CancellationTokenSource stop = new();

        Thread reading = new(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                _reader.ListSheets(path);
                Interlocked.Increment(ref reads);
            }
        })
        {
            IsBackground = true,
        };

        reading.Start();

        Exception? failure = null;

        try
        {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 1, TimeSpan.FromSeconds(20)));

            int limit = Volatile.Read(ref reads) + 8;

            while (Volatile.Read(ref reads) < limit)
            {
                _reader.ReadSheet(path, "AGOSTO 2026");
            }
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            stop.Cancel();
            reading.Join(TimeSpan.FromSeconds(30));
        }

        Assert.Null(failure);
    }

    /// <summary>
    /// Lo que ya funcionaba sigue igual: una PLANILLA que se puede escribir se acepta en el acto, sin
    /// gastar los reintentos de la sonda.
    /// </summary>
    [Fact]
    public void A_planilla_that_can_be_written_is_accepted_without_waiting_for_retries()
    {
        string path = Workbook("planilla-libre.xlsx", dataRows: 2);

        Stopwatch clock = Stopwatch.StartNew();
        ValidationResult result = FileRouteValidation.ValidatePlanillaInput(path);
        clock.Stop();

        Assert.True(result.IsValid, result.Message);
        Assert.True(
            clock.Elapsed < TimeSpan.FromMilliseconds(150),
            $"La comprobación de una ruta libre tardó {clock.ElapsedMilliseconds} ms: esperó un reintento.");
    }

    /// <summary>
    /// Cuando el libro sí está abierto en otro programa, la comprobación tiene que seguir fallando con el
    /// mensaje que el analista necesita, y sólo después de reintentar unas pocas veces.
    /// </summary>
    [Fact]
    public void A_book_that_another_program_has_open_still_reports_that_it_must_be_closed()
    {
        string path = Workbook("abierta-en-excel.xlsx", dataRows: 2);

        using FileStream other = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Stopwatch clock = Stopwatch.StartNew();
        ValidationResult result = FileRouteValidation.ValidatePlanillaInput(path);
        clock.Stop();

        Assert.False(result.IsValid);
        Assert.Contains(FileRouteValidation.PlanillaInputParameter, result.Message, StringComparison.Ordinal);
        Assert.Contains("ciérrala si está abierta en Excel", result.Message, StringComparison.Ordinal);

        // Tres intentos separados ~150 ms: un bloqueo real cuesta esos reintentos, no un único intento.
        Assert.True(
            clock.Elapsed >= TimeSpan.FromMilliseconds(200),
            $"La comprobación falló en {clock.ElapsedMilliseconds} ms: no reintentó.");
    }

    /// <summary>
    /// Un archivo que no es un libro de Excel se informa como error de lectura en español llano, y no deja
    /// escapar una excepción interna del lector de paquetes.
    /// </summary>
    [Fact]
    public void A_file_that_is_not_a_workbook_reports_a_clear_reason_instead_of_an_internal_error()
    {
        string path = CorruptFile("danado.xlsx");

        WorkbookReadException listing = Assert.Throws<WorkbookReadException>(() => _reader.ListSheets(path));
        Assert.Contains("no es un libro de Excel válido o está dañado", listing.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("0x", listing.Message, StringComparison.Ordinal);

        WorkbookReadException reading = Assert.Throws<WorkbookReadException>(() => _reader.ReadSheet(path, "AGOSTO"));
        Assert.Contains("no es un libro de Excel válido o está dañado", reading.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// La tarjeta de lectura y completado muestra el motivo del error de lectura en vez de dejar caer la
    /// excepción en una tarea en segundo plano.
    /// </summary>
    [Fact]
    public async Task The_section_shows_a_message_instead_of_letting_the_read_error_escape()
    {
        using ConfigurationTestContext context = new();
        FillSettingsViewModel section = new(context.ConfigurationStore, new OpenXmlWorkbookReader(), TimeSpan.Zero);
        string path = CorruptFile("danado-en-la-tarjeta.xlsx");

        section.PlanillaFile.Value = path;
        await section.PlanillaFile.PendingValidation;
        await section.PendingSheetReload;

        Assert.True(section.PlanillaFile.IsValid);
        Assert.False(section.CanPickPlanillaSheet);
        Assert.Empty(section.PlanillaSheets);
        Assert.Contains("No se pudo leer el libro", section.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("no es un libro de Excel válido o está dañado", section.StatusMessage, StringComparison.Ordinal);
    }

    private string CorruptFile(string fileName)
    {
        string path = Path.Combine(_folder, fileName);
        File.WriteAllText(path, "esto no es un libro de Excel");

        return path;
    }

    /// <summary>Libro real generado con OpenXml, sin binarios en el repositorio.</summary>
    private string Workbook(string fileName, int dataRows)
    {
        string path = Path.Combine(_folder, fileName);

        using SpreadsheetDocument document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        WorkbookPart workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();
        Sheets sheets = workbookPart.Workbook.AppendChild(new Sheets());

        WorksheetPart worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        SheetData data = new();

        Row header = new() { RowIndex = 1 };
        header.Append(TextCell("A1", "CEDULA ASOCIADO"));
        header.Append(TextCell("B1", "# PÓLIZA"));
        header.Append(TextCell("C1", "CUOTA MENSUAL"));
        data.Append(header);

        for (uint rowIndex = 2; rowIndex < dataRows + 2; rowIndex++)
        {
            Row row = new() { RowIndex = rowIndex };
            row.Append(TextCell("A" + rowIndex, "1537628" + rowIndex));
            row.Append(TextCell("B" + rowIndex, "2314" + rowIndex));
            row.Append(new Cell
            {
                CellReference = "C" + rowIndex,
                DataType = CellValues.Number,
                CellValue = new CellValue("1476794.55"),
            });

            data.Append(row);
        }

        worksheetPart.Worksheet = new Worksheet(data);
        sheets.Append(new Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1U,
            Name = "AGOSTO 2026",
        });

        workbookPart.Workbook.Save();

        return path;
    }

    private static Cell TextCell(string reference, string text) => new()
    {
        CellReference = reference,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(text)),
    };
}
