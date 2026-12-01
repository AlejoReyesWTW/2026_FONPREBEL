using System.Globalization;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// Una fila del detalle lista para dibujar: los cinco datos de la planilla y la celda de la columna TOTAL.
/// </summary>
/// <param name="Total">Importe del grupo en la primera fila del grupo; vacío en las que cubre la celda combinada.</param>
public sealed record PdfLayoutRow(
    string RiesgoAsegurado,
    string Compania,
    string Concepto,
    string Poliza,
    string CuotaMensual,
    string Total);

/// <summary>
/// El documento ya resuelto en textos: qué dice el título, qué va en cada celda y cómo se combinan las
/// celdas de la columna TOTAL. Nada de esto depende de la librería que dibuja, así que se puede verificar
/// sin generar un archivo (§3, «El documento de la fase 3»).
/// </summary>
public sealed record PdfLayout(
    string Title,
    string MonthLabel,
    string CedulaLabel,
    string NameLabel,
    IReadOnlyList<string> ColumnHeaders,
    IReadOnlyList<PdfLayoutRow> DetailRows,
    string TotalsLabel,
    string GrandTotalText);

/// <summary>
/// Arma el contenido del PDF de la fase 3 a partir del documento del jubilado: los rótulos del §3, el mes
/// en mayúsculas, los importes en formato colombiano sin decimales y la combinación de celdas de la
/// columna TOTAL.
/// </summary>
public static class PdfReportLayout
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>Título del documento; el año del período se agrega al final y no se escribe a mano.</summary>
    public const string TitlePrefix = "REPORTE FACTURACIÓN MENSUAL FONPREBEL AÑO";

    /// <summary>Rótulo del mes del lote en el bloque de identificación.</summary>
    public const string MonthHeader = "MES";

    /// <summary>Rótulo de la cédula en el bloque de identificación.</summary>
    public const string CedulaHeader = "CÉDULA ASOCIADO";

    /// <summary>Rótulo del nombre en el bloque de identificación.</summary>
    public const string NameHeader = "NOMBRE ASOCIADO";

    /// <summary>Rótulo de la fila de cierre.</summary>
    public const string TotalsLabel = "TOTALES";

    /// <summary>Símbolo que precede a los importes, igual que en la planilla.</summary>
    public const string CurrencySymbol = "$";

    /// <summary>Los seis encabezados de la tabla de detalle.</summary>
    public static IReadOnlyList<string> ColumnHeaders { get; } =
    [
        "RIESGO ASEGURADO",
        "COMPAÑÍA",
        "CONCEPTO",
        "# PÓLIZA",
        "CUOTA MENSUAL",
        "TOTAL",
    ];

    /// <summary>Arma el contenido del documento del jubilado.</summary>
    public static PdfLayout From(PdfReportDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        List<PdfLayoutRow> detailRows = [];

        foreach (PdfReportGroup group in document.Groups)
        {
            for (int index = 0; index < group.Rows.Count; index++)
            {
                PdfReportRow row = group.Rows[index];

                bool first = index == 0;

                detailRows.Add(new PdfLayoutRow(
                    row.RiesgoAsegurado,
                    row.Compania,
                    row.Concepto,
                    PolizaOrConcepto(row),
                    Money(row.CuotaMensual),
                    first ? Money(group.Total) : string.Empty));
            }
        }

        return new PdfLayout(
            $"{TitlePrefix} {document.PeriodYear}",
            MonthLabel(document.PeriodMonth),
            document.Cedula,
            document.FullName,
            ColumnHeaders,
            detailRows,
            TotalsLabel,
            Money(document.GrandTotal));
    }

    /// <summary>
    /// Lo que va en la columna <c># PÓLIZA</c>: el número cuando la fila es de póliza y, cuando es un
    /// concepto sin póliza, el mismo texto del concepto —así lo pidió el analista, y evita una celda vacía
    /// que parece un dato que falta—.
    /// </summary>
    public static string PolizaOrConcepto(PdfReportRow row) =>
        string.IsNullOrWhiteSpace(row.Poliza) ? row.Concepto : row.Poliza;

    /// <summary>Nombre del mes del período en mayúsculas (§3, punto 2).</summary>
    public static string MonthLabel(int month)
    {
        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), month, "El mes del período va de 1 a 12.");
        }

        return Spanish.DateTimeFormat.GetMonthName(month).ToUpper(Spanish);
    }

    /// <summary>Importe en formato colombiano con separador de miles y sin decimales: <c>$ 3.654.736</c>.</summary>
    public static string Money(decimal value) => $"{CurrencySymbol} {value.ToString("N0", Spanish)}";
}
