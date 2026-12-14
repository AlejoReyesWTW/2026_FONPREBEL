using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Domain.ValueObjects;

namespace FonPrebel.Application.Services;

/// <summary>
/// Un jubilado con su documento listo para generar (§3, «El documento de la fase 3»): sus filas de la
/// PLANILLA, en el orden del archivo, agrupadas con la misma regla del total, y su nombre tal como está
/// escrito en la hoja.
/// </summary>
/// <param name="Cedula">Cédula normalizada sin puntos: es la contraseña del archivo (§2.11).</param>
/// <param name="FullName">Nombre del asociado en la PLANILLA.</param>
/// <param name="Groups">Grupos del detalle, en el orden de la planilla.</param>
/// <param name="Email">
/// Correo del jubilado tal como está en la columna <c>CORREO ELECTRÓNICO</c> de la PLANILLA (Anexo B.4); nulo
/// cuando la hoja no trae esa columna o la celda viene vacía (B1).
/// </param>
public sealed record PdfReportRetiree(
    string Cedula,
    string FullName,
    IReadOnlyList<PdfReportGroup> Groups,
    string? Email = null)
{
    /// <summary>El documento del jubilado para el período del lote.</summary>
    public PdfReportDocument Document(int periodYear, int periodMonth) =>
        new(periodYear, periodMonth, Cedula, FullName, Groups);
}

/// <summary>
/// Un jubilado que se queda sin documento y el motivo para la bitácora: §3 manda no generarlo cuando alguna
/// de sus filas quedó sin completar, y dejar el motivo donde el analista lo lea.
/// </summary>
/// <param name="Cedula">Cédula normalizada del jubilado.</param>
/// <param name="Rows">Cantidad de filas que la planilla le asigna.</param>
/// <param name="Reason">Motivo en español, con la fila y el dato que falta.</param>
public sealed record PdfReportWithoutDocument(string Cedula, int Rows, string Reason);

/// <summary>
/// Los documentos que salen de la PLANILLA ya escrita, en el orden del archivo, y los jubilados que se quedan
/// sin documento con su motivo.
/// </summary>
/// <param name="Retirees">Jubilados con documento, en el orden de la planilla.</param>
/// <param name="WithoutDocument">Jubilados sin documento, con el motivo para la bitácora.</param>
/// <param name="BlockingIssues">Motivos por los que no se puede armar ningún documento; vacío si se puede.</param>
public sealed record PdfReportDocumentSet(
    IReadOnlyList<PdfReportRetiree> Retirees,
    IReadOnlyList<PdfReportWithoutDocument> WithoutDocument,
    IReadOnlyList<string> BlockingIssues)
{
    /// <summary>Jubilados que la PLANILLA trae, tengan documento o no.</summary>
    public int Total => Retirees.Count + WithoutDocument.Count;

    /// <summary>La hoja no trae las columnas que el documento muestra: no hay nada que armar.</summary>
    public bool IsBlocked => BlockingIssues.Count > 0;

    /// <summary>El conjunto que no se puede armar, con sus motivos.</summary>
    public static PdfReportDocumentSet Blocked(IReadOnlyList<string> issues) => new([], [], issues);
}

/// <summary>
/// Arma los documentos de la fase 3 desde la hoja de la PLANILLA que la corrida acaba de escribir (T1, S12).
/// </summary>
/// <remarks>
/// <para>
/// El PDF no calcula nada: cada fila toma los seis valores tal como quedaron en la hoja —RIESGO ASEGURADO,
/// COMPAÑÍA, CONCEPTO, # PÓLIZA, CUOTA MENSUAL y el TOTAL del grupo—, y el total de cada grupo lo resuelve
/// <see cref="PdfReportGrouping"/>, que es la única pieza que conoce esa regla.
/// </para>
/// <para>
/// Un jubilado cuyas filas traen todos esos datos completos recibe su documento. Si a alguna le falta un dato
/// que el documento muestra, no se genera ninguno para él y el motivo queda en
/// <see cref="PdfReportWithoutDocument"/>: §3 no admite un documento a medias. Una fila de concepto —sin
/// número de póliza— no tiene ningún dato faltante: la columna <c># PÓLIZA</c> muestra el texto del concepto,
/// y el total de su grupo es el que el analista dejó escrito en la hoja.
/// </para>
/// <para>
/// La cédula, como en el cálculo del llenado, se arrastra cuando la celda viene vacía, así que las filas
/// agrupadas de un jubilado se leen sin repetir el número en cada una.
/// </para>
/// </remarks>
public static class PdfReportDocuments
{
    internal const string CedulaHeader = "CEDULA ASOCIADO";
    internal const string NameHeader = "NOMBRE ASOCIADO";
    internal const string RiesgoHeader = "RIESGO ASEGURADO";
    internal const string CompaniaHeader = "COMPAÑÍA";
    internal const string ConceptoHeader = "CONCEPTO";
    internal const string PolizaHeader = "# PÓLIZA";
    internal const string CuotaHeader = "CUOTA MENSUAL";
    internal const string TotalHeader = "TOTAL MENSUAL POLIZA";

    /// <summary>Anexo B.4: de esta columna sale el destino del correo de la fase 4; puede no estar en la hoja.</summary>
    internal const string EmailHeader = "CORREO ELECTRÓNICO";

    /// <summary>Las columnas que el documento muestra, además de la cédula y el nombre.</summary>
    private static readonly string[] Required =
    [
        CedulaHeader,
        NameHeader,
        RiesgoHeader,
        CompaniaHeader,
        ConceptoHeader,
        PolizaHeader,
        CuotaHeader,
        TotalHeader,
    ];

    /// <summary>
    /// Arma los documentos de la hoja escrita. Un jubilado sin datos completos no tiene documento y aparece en
    /// <see cref="PdfReportDocumentSet.WithoutDocument"/> con su motivo; la hoja sin las columnas necesarias
    /// se informa como bloqueada.
    /// </summary>
    /// <exception cref="ArgumentNullException">La hoja es nula.</exception>
    public static PdfReportDocumentSet From(WorkbookSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        ExcelColumnResolution columns = ExcelColumnMap.Resolve(sheet.Headers, Required);

        if (!columns.IsComplete)
        {
            return PdfReportDocumentSet.Blocked(
            [
                $"A la PLANILLA (hoja «{sheet.SheetName}») le faltan columnas que muestra el PDF: " +
                string.Join(", ", columns.Missing),
            ]);
        }

        Headers headers = new(
            columns.Resolved[CedulaHeader],
            columns.Resolved[NameHeader],
            columns.Resolved[RiesgoHeader],
            columns.Resolved[CompaniaHeader],
            columns.Resolved[ConceptoHeader],
            columns.Resolved[PolizaHeader],
            columns.Resolved[CuotaHeader],
            columns.Resolved[TotalHeader],
            EmailColumn(sheet));

        List<PdfReportRetiree> retirees = [];
        List<PdfReportWithoutDocument> withoutDocument = [];

        foreach (Block block in Blocks(sheet, headers))
        {
            List<PdfReportRow> rows = [];
            List<string> gaps = [];

            if (block.FullName.Length == 0)
            {
                gaps.Add($"la hoja no trae el {NameHeader}");
            }

            foreach (WorkbookRow row in block.Rows)
            {
                ReadRow(row, headers, gaps, rows);
            }

            PdfReportRetiree? retiree = gaps.Count == 0
                ? Build(block.Cedula, block.FullName, block.Email, rows, gaps)
                : null;

            if (retiree is not null)
            {
                retirees.Add(retiree);

                continue;
            }

            withoutDocument.Add(new PdfReportWithoutDocument(block.Cedula, block.Rows.Count, Reason(block.Cedula, gaps)));
        }

        return new PdfReportDocumentSet(retirees, withoutDocument, []);
    }

    /// <summary>Una fila del detalle: si le falta un dato que el documento muestra, queda anotado en el motivo.</summary>
    private static void ReadRow(WorkbookRow row, Headers headers, List<string> gaps, List<PdfReportRow> rows)
    {
        string riesgo = row.Value(headers.Riesgo).Trim();
        string compania = row.Value(headers.Compania).Trim();
        string concepto = row.Value(headers.Concepto).Trim();
        string poliza = row.Value(headers.Poliza).Trim();
        string cuota = row.Value(headers.Cuota).Trim();
        string totalText = row.Value(headers.Total).Trim();

        List<string> missing = [];

        if (riesgo.Length == 0)
        {
            missing.Add(RiesgoHeader);
        }

        if (compania.Length == 0)
        {
            missing.Add(CompaniaHeader);
        }

        if (concepto.Length == 0)
        {
            missing.Add(ConceptoHeader);
        }

        bool cuotaIsAmount = AmountText.TryParse(cuota, out decimal cuotaMensual);

        if (!cuotaIsAmount)
        {
            missing.Add(CuotaHeader);
        }

        decimal? total = null;

        if (totalText.Length > 0)
        {
            if (AmountText.TryParse(totalText, out decimal amount))
            {
                total = amount;
            }
            else
            {
                missing.Add(TotalHeader);
            }
        }

        if (missing.Count > 0)
        {
            gaps.Add($"la fila {row.RowNumber} no trae {Join(missing)}");

            return;
        }

        rows.Add(new PdfReportRow(riesgo, compania, concepto, poliza, cuotaMensual, total));
    }

    /// <summary>
    /// La columna del correo es opcional (B1): si la hoja no la trae, el correo de cada jubilado queda nulo y la
    /// fase 3 sigue igual que antes; no se inventa ni se bloquea la generación de los PDFs.
    /// </summary>
    private static string? EmailColumn(WorkbookSheet sheet)
    {
        ExcelColumnResolution email = ExcelColumnMap.Resolve(sheet.Headers, [EmailHeader]);

        return email.Resolved.TryGetValue(EmailHeader, out string? header) ? header : null;
    }

    /// <summary>
    /// Agrupa las filas del jubilado con la regla del documento. Un grupo sin total escrito no se inventa: el
    /// jubilado se queda sin documento y el motivo lo dice (lo detecta la agrupación, que es la dueña de la
    /// regla, en vez de repetirla acá).
    /// </summary>
    private static PdfReportRetiree? Build(
        string cedula,
        string fullName,
        string? email,
        List<PdfReportRow> rows,
        List<string> gaps)
    {
        try
        {
            return new PdfReportRetiree(cedula, fullName, PdfReportGrouping.Build(rows), email);
        }
        catch (InvalidOperationException)
        {
            gaps.Add($"ninguna de sus filas trae el {TotalHeader} de un grupo");

            return null;
        }
    }

    /// <summary>
    /// Las filas de cada cédula, conservando el orden de la planilla. Se toma **cada** fila cuya cédula
    /// coincide, aunque no estén seguidas: el bloque que la planilla trae intercalado sigue siendo un solo
    /// jubilado y un solo documento. La cédula se arrastra cuando viene vacía —la misma convención del cálculo
    /// del llenado— y una fila anterior a la primera cédula no se le puede asignar a nadie, así que se deja
    /// fuera.
    /// </summary>
    private static List<Block> Blocks(WorkbookSheet sheet, Headers headers)
    {
        List<string> order = [];
        Dictionary<string, List<WorkbookRow>> rowsByCedula = new(StringComparer.Ordinal);
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        Dictionary<string, string?> emails = new(StringComparer.Ordinal);
        string carried = string.Empty;

        foreach (WorkbookRow row in sheet.Rows)
        {
            string cell = row.Value(headers.Cedula).Trim();
            string cedula = cell.Length > 0 ? Cedula.Normalize(cell) : carried;

            if (cedula.Length == 0)
            {
                continue;
            }

            carried = cedula;

            if (!rowsByCedula.TryGetValue(cedula, out List<WorkbookRow>? rows))
            {
                rows = [];
                rowsByCedula[cedula] = rows;
                names[cedula] = string.Empty;
                emails[cedula] = null;
                order.Add(cedula);
            }

            if (names[cedula].Length == 0 && row.Has(headers.Name))
            {
                names[cedula] = row.Value(headers.Name).Trim();
            }

            if (emails[cedula] is null && headers.Email is not null && row.Has(headers.Email))
            {
                emails[cedula] = row.Value(headers.Email).Trim();
            }

            rows.Add(row);
        }

        return [.. order.Select(cedula => new Block(cedula, names[cedula], emails[cedula], rowsByCedula[cedula]))];
    }

    /// <summary>Motivo del jubilado sin documento, en una frase: nombra la cédula y lo que le falta.</summary>
    private static string Reason(string cedula, IReadOnlyList<string> gaps) =>
        $"La cédula {cedula} quedó sin documento porque {Join(gaps)}.";

    /// <summary>Lista en español: «a», «a y b», «a, b y c».</summary>
    private static string Join(IReadOnlyList<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} y {items[^1]}",
    };

    /// <summary>Las columnas ya resueltas contra los encabezados reales de la hoja.</summary>
    private sealed record Headers(
        string Cedula,
        string Name,
        string Riesgo,
        string Compania,
        string Concepto,
        string Poliza,
        string Cuota,
        string Total,
        string? Email);

    /// <summary>Las filas de un jubilado, en el orden de la planilla.</summary>
    private sealed record Block(string Cedula, string FullName, string? Email, List<WorkbookRow> Rows);
}
