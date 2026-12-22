using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// S154: qué es una hoja de insumo según lo que trae <b>adentro</b>. La BASE (el Excel anual con los importes) y
/// la PLANILLA que se rellena comparten columnas —las dos traen <c>CUOTA MENSUAL</c>—, así que el nombre del
/// archivo no alcanza: lo que las distingue es que la BASE trae importes en esa columna y la PLANILLA trae sus
/// columnas propias (<c>MES</c>, <c>TOTAL MENSUAL POLIZA</c>, <c>CELULAR</c> y <c>CORREO ELECTRONICO</c>).
/// </summary>
/// <param name="HasBaseColumns">Trae <c>CEDULA ASOCIADO</c>, <c># PÓLIZA</c> y <c>CUOTA MENSUAL</c>.</param>
/// <param name="HasQuotaAmounts">Alguna celda de <c>CUOTA MENSUAL</c> es un importe distinto de cero.</param>
/// <param name="HasPlanillaColumns">Trae las cuatro columnas propias de la planilla que se rellena.</param>
public sealed record InputSheetIdentity(bool HasBaseColumns, bool HasQuotaAmounts, bool HasPlanillaColumns)
{
    /// <summary>Es la hoja del Excel anual: trae cédula, póliza e importes, y no las columnas de la planilla.</summary>
    public bool IsAnnualBase => HasBaseColumns && HasQuotaAmounts && !HasPlanillaColumns;

    /// <summary>Es la planilla que se rellena: trae sus columnas propias, aunque ya tenga importes.</summary>
    public bool IsPlanilla => HasPlanillaColumns;
}

/// <summary>S154: qué es cada uno de los dos insumos configurados, mirando sólo el contenido de sus hojas.</summary>
public enum InputRolesVerdict
{
    /// <summary>El Consolidado 1 es la BASE con importes y el Consolidado 2 no es la BASE.</summary>
    Correct,

    /// <summary>La planilla que se rellena está en el Consolidado 1 y la BASE en el Consolidado 2.</summary>
    Swapped,

    /// <summary>El Consolidado 1 tiene la planilla y el Consolidado 2 no es la BASE.</summary>
    PlanillaAsConsolidated1,

    /// <summary>El Consolidado 2 tiene la BASE y el Consolidado 1 no es la planilla.</summary>
    BaseAsConsolidated2,

    /// <summary>El Consolidado 1 trae las columnas de la BASE pero ningún importe en <c>CUOTA MENSUAL</c>.</summary>
    BaseWithoutAmounts,

    /// <summary>Falta alguna hoja o no se pudo leer: no se puede afirmar de quién es cada archivo.</summary>
    Unverified,
}

/// <summary>S156: mes y año —si el nombre de la hoja lo trae— reconocidos en la pestaña del insumo.</summary>
/// <param name="Month">Número del mes, de 1 a 12.</param>
/// <param name="Year">Año de la pestaña; nulo si el nombre no lo trae.</param>
public sealed record SheetMonth(int Month, int? Year);

/// <summary>S156: qué dicen los nombres de las dos hojas sobre su mes.</summary>
public enum SheetMonthVerdict
{
    /// <summary>Las dos hojas son del mismo mes; si las dos traen año, también coincide.</summary>
    Same,

    /// <summary>Los meses no coinciden, o los dos años traídos no coinciden.</summary>
    Different,

    /// <summary>Algún nombre de hoja no dice un mes: no se puede comparar.</summary>
    Unverified,
}

/// <summary>S156: el mes reconocido en cada hoja y el veredicto de compararlos.</summary>
public sealed record SheetMonthsCheck(
    SheetMonthVerdict Verdict,
    SheetMonth? Consolidated1,
    SheetMonth? Consolidated2)
{
    /// <summary>Sin nada reconocido: es el estado de partida y el de una hoja que no dice el mes.</summary>
    public static SheetMonthsCheck None { get; } = new(SheetMonthVerdict.Unverified, null, null);
}

/// <summary>S154: lo que se pudo reconocer de cada hoja y el veredicto del par; una hoja ilegible llega nula.</summary>
/// <param name="Verdict">Veredicto de los dos insumos juntos.</param>
/// <param name="Consolidated1">Lo reconocido en la hoja del Consolidado 1; nulo si no se pudo leer.</param>
/// <param name="Consolidated2">Lo reconocido en la hoja del Consolidado 2; nulo si no se pudo leer.</param>
/// <param name="Months">S156: el mes de cada hoja según su nombre y si coinciden.</param>
public sealed record InputRolesCheck(
    InputRolesVerdict Verdict,
    InputSheetIdentity? Consolidated1,
    InputSheetIdentity? Consolidated2,
    SheetMonthsCheck? Months = null)
{
    /// <summary>Sin nada comprobado: es el estado de partida y el de una hoja que falta.</summary>
    public static InputRolesCheck None { get; } = new(InputRolesVerdict.Unverified, null, null, SheetMonthsCheck.None);
}

/// <summary>
/// S154: la comprobación por contenido de los dos insumos, compartida por Configuración y por Ejecución para que
/// las dos pantallas reconozcan lo mismo con el mismo código. Reutiliza el mapa de encabezados y la lectura de
/// importes que ya usa el resto del proceso: acá no se vuelve a decidir qué es un número ni dónde está una columna.
/// </summary>
public static class InputSheetRoles
{
    /// <summary>Columna que identifica la cédula en los dos insumos.</summary>
    public const string CedulaHeader = "CEDULA ASOCIADO";

    /// <summary>Columna que identifica la póliza en los dos insumos.</summary>
    public const string PolizaHeader = "# PÓLIZA";

    /// <summary>Columna donde la BASE trae el importe de cada póliza (Anexo A).</summary>
    public const string QuotaHeader = "CUOTA MENSUAL";

    /// <summary>Las columnas propias de la planilla que se rellena (Anexo B), en palabras para los avisos.</summary>
    public const string PlanillaColumnsText = "MES, TOTAL MENSUAL POLIZA, CELULAR y CORREO ELECTRONICO";

    private static readonly string[] BaseHeaders = [CedulaHeader, PolizaHeader, QuotaHeader];

    private static readonly string[] PlanillaHeaders =
        ["MES", "TOTAL MENSUAL POLIZA", "CELULAR", "CORREO ELECTRONICO"];

    /// <summary>
    /// S156: los doce meses que reconoce el nombre de una hoja, con la misma tabla del resto de la aplicación
    /// (<see cref="BatchFolderResolver.MonthFolders"/>): acá no se repite la lista.
    /// </summary>
    private static readonly Regex[] MonthPatterns =
    [
        .. BatchFolderResolver.MonthFolders.Select(
            name => new Regex($@"\b{name}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
    ];

    private static readonly Regex YearPattern =
        new(@"\b(?:19|20)\d{2}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Qué es la hoja, según sus encabezados y el contenido de la columna de la cuota.</summary>
    public static InputSheetIdentity Identify(WorkbookSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        ExcelColumnResolution baseColumns = ExcelColumnMap.Resolve(sheet.Headers, BaseHeaders);
        bool planillaColumns = ExcelColumnMap.Resolve(sheet.Headers, PlanillaHeaders).IsComplete;

        return new InputSheetIdentity(baseColumns.IsComplete, HasQuotaAmounts(sheet, baseColumns), planillaColumns);
    }

    /// <summary>
    /// Lee una hoja y la identifica; una hoja que no se puede leer no se inventa y llega nula. Cualquier fallo de
    /// lectura —libro dañado, hoja que no existe, archivo tomado— es «no se pudo comprobar», nunca una excepción
    /// que tumbe la pantalla ni un veredicto inventado.
    /// </summary>
    public static InputSheetIdentity? TryIdentify(IWorkbookReader reader, string path, string sheetName)
    {
        ArgumentNullException.ThrowIfNull(reader);

        try
        {
            return Identify(reader.ReadSheet(path, sheetName));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    /// La comprobación completa de los dos insumos: quién es cada uno, según el contenido de las dos hojas. Una
    /// hoja del Consolidado 1 que no se reconoce —no se pudo leer, o no trae ni las columnas de la BASE ni las de
    /// la planilla— no deja nada que comparar: el veredicto es «no se pudo comprobar» y no se lee el otro libro
    /// para nada, porque no cambiaría el aviso.
    /// </summary>
    public static InputRolesCheck Inspect(
        IWorkbookReader reader,
        string consolidated1Path,
        string consolidated1Sheet,
        string consolidated2Path,
        string consolidated2Sheet)
    {
        // S156: comparar los nombres de las hojas no necesita leer los libros, así que se hace siempre.
        SheetMonthsCheck months = CompareMonths(consolidated1Sheet, consolidated2Sheet);
        InputSheetIdentity? first = TryIdentify(reader, consolidated1Path, consolidated1Sheet);

        if (first is null || !(first.HasBaseColumns || first.IsPlanilla))
        {
            return new InputRolesCheck(InputRolesVerdict.Unverified, first, null, months);
        }

        InputSheetIdentity? second = TryIdentify(reader, consolidated2Path, consolidated2Sheet);

        return new InputRolesCheck(Judge(first, second), first, second, months);
    }

    /// <summary>
    /// S156: el mes que dice el nombre de una hoja («noviembre», «NOVIEMBRE», «noviembre 2026», «NOVIEMBRE 2026»,
    /// con o sin tildes y en cualquier combinación de mayúsculas y espacios) y el año si lo trae. Nulo cuando el
    /// nombre no dice ningún mes: no se inventa uno.
    /// </summary>
    public static SheetMonth? MonthOf(string? sheetName)
    {
        if (string.IsNullOrWhiteSpace(sheetName))
        {
            return null;
        }

        string normalized = NormalizeSheetName(sheetName);
        int month = Array.FindIndex(MonthPatterns, pattern => pattern.IsMatch(normalized)) + 1;

        if (month == 0)
        {
            return null;
        }

        Match year = YearPattern.Match(normalized);

        return new SheetMonth(
            month,
            year.Success ? int.Parse(year.Value, CultureInfo.InvariantCulture) : null);
    }

    /// <summary>
    /// S156: compara el mes de las dos hojas elegidas. Regla: mismo mes; el año sólo decide si las dos hojas lo
    /// traen y no coincide. Si algún nombre no dice un mes, no se puede comparar y queda «no se pudo comprobar».
    /// </summary>
    public static SheetMonthsCheck CompareMonths(string? consolidated1Sheet, string? consolidated2Sheet)
    {
        SheetMonth? first = MonthOf(consolidated1Sheet);
        SheetMonth? second = MonthOf(consolidated2Sheet);

        if (first is null || second is null)
        {
            return new SheetMonthsCheck(SheetMonthVerdict.Unverified, first, second);
        }

        bool sameMonth = first.Month == second.Month;
        bool yearsConflict = first.Year is int firstYear
            && second.Year is int secondYear
            && firstYear != secondYear;

        return new SheetMonthsCheck(
            sameMonth && !yearsConflict ? SheetMonthVerdict.Same : SheetMonthVerdict.Different,
            first,
            second);
    }

    /// <summary>
    /// S156: el nombre de la hoja en mayúsculas, sin tildes y con los espacios normalizados, para reconocer el mes
    /// sin depender de cómo lo escribió el analista.
    /// </summary>
    private static string NormalizeSheetName(string text)
    {
        string decomposed = text.Trim().Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);

        foreach (char character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>
    /// El veredicto del par configurado. Primero dice lo que de verdad reconoció —una planilla en el Consolidado 1
    /// o la BASE en el Consolidado 2— y sólo cuando no hay nada reconocible responde que no se pudo comprobar.
    /// </summary>
    public static InputRolesVerdict Judge(InputSheetIdentity? consolidated1, InputSheetIdentity? consolidated2)
    {
        bool firstIsPlanilla = consolidated1?.IsPlanilla == true;
        bool secondIsBase = consolidated2?.IsAnnualBase == true;

        if (firstIsPlanilla && secondIsBase)
        {
            return InputRolesVerdict.Swapped;
        }

        if (firstIsPlanilla)
        {
            return InputRolesVerdict.PlanillaAsConsolidated1;
        }

        if (secondIsBase)
        {
            return InputRolesVerdict.BaseAsConsolidated2;
        }

        if (consolidated1 is null || consolidated2 is null || !consolidated1.HasBaseColumns)
        {
            return InputRolesVerdict.Unverified;
        }

        return consolidated1.HasQuotaAmounts
            ? InputRolesVerdict.Correct
            : InputRolesVerdict.BaseWithoutAmounts;
    }

    /// <summary>
    /// Alguna celda de <c>CUOTA MENSUAL</c> es un importe: el cero cuenta como vacío (S56). Sin la columna no hay
    /// importe que leer. Es la misma regla que el chequeo de la hoja de la BASE ya usaba en Ejecución (S152).
    /// </summary>
    private static bool HasQuotaAmounts(WorkbookSheet sheet, ExcelColumnResolution baseColumns)
    {
        if (!baseColumns.IsComplete)
        {
            return false;
        }

        string header = baseColumns.Resolved[QuotaHeader];

        return sheet.Rows.Any(row => AmountText.TryParse(row.Value(header), out decimal amount) && amount != 0m);
    }
}
