using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// La BASE y la PLANILLA de las pruebas del orden de la hoja y de la validación del paquete (A88): la BASE trae
/// tres grupos de póliza —uno de cuatro filas, uno de dos y uno de una— y la PLANILLA los mismos grupos con la
/// cuota y el total vacíos, como los deja el analista. El plan lo arma la calculadora de verdad.
/// </summary>
internal static class SchemaFixtures
{
    internal const string BaseSheet = "AGOSTO";
    internal const string PlanillaSheet = "AGOSTO 2026";
    internal const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    internal const string FileName = "PLANILLA DE COBROS 2026.xlsx";

    /// <summary>La BASE: cuatro filas para la póliza 23147, dos para la 23148 y una para la 999.</summary>
    internal static string CreateBase(string folder) => WorkbookFile.Create(
        Path.Combine(folder, BaseFileName),
        SheetPlan.With(
            BaseSheet,
            BaseRow(2, "15376284", "23147", "795060"),
            BaseRow(3, "15376284", "23147", "795060"),
            BaseRow(4, "15376284", "23147", "1114470"),
            BaseRow(5, "15376284", "23147", "1200000"),
            BaseRow(6, "15376284", "23148", "5000"),
            BaseRow(7, "15376284", "23148", "5000"),
            BaseRow(8, "87654321", "999", "1234")));

    /// <summary>Crea la PLANILLA con las combinaciones indicadas y deja que la prueba ajuste la hoja.</summary>
    internal static string CreatePlanilla(
        string folder,
        Action<WorkbookPart, string, Worksheet>? decorate,
        params string[] merges) =>
        WorkbookFile.Create(
            Path.Combine(folder, FileName),
            decorate,
            SheetPlan
                .With(
                    PlanillaSheet,
                    PolicyRow(5, "15376284", "23147"),
                    PolicyRow(6, "15376284", "23147"),
                    PolicyRow(7, "15376284", "23147"),
                    PolicyRow(8, "15376284", "23147"),
                    PolicyRow(9, "15376284", "23148"),
                    PolicyRow(10, "15376284", "23148"),
                    PolicyRow(11, "87654321", "999"))
                .Merged(merges));

    /// <summary>
    /// Los hermanos que el esquema de la hoja pone después de <c>mergeCells</c>, agregados al final de la hoja:
    /// el filtro automático, la guía de pronunciación, el formato condicional y los vínculos.
    /// </summary>
    internal static void AppendSchemaSiblings(Worksheet worksheet)
    {
        worksheet.Append(new AutoFilter { Reference = "A1:I11" });
        worksheet.Append(new PhoneticProperties { FontId = 0, Type = PhoneticValues.Hiragana });
        worksheet.Append(ConditionalFormattingOf("I5:I11"));
        worksheet.Append(new Hyperlinks(new Hyperlink { Reference = "A1", Location = "AGOSTO 2026!A1" }));
    }

    /// <summary>
    /// Un paquete fuera de esquema que la escritura no corrige: los vínculos quedan antes del formato
    /// condicional, y <c>mergeCells</c> después del formato condicional.
    /// </summary>
    internal static void AppendSchemaSiblingsOutOfOrder(Worksheet worksheet)
    {
        worksheet.Append(new Hyperlinks(new Hyperlink { Reference = "A1", Location = "AGOSTO 2026!A1" }));
        worksheet.Append(ConditionalFormattingOf("I5:I11"));
    }

    /// <summary>Estilos mínimos para que <c>phoneticPr</c> tenga a qué apuntar con su <c>fontId</c>.</summary>
    internal static void AddStyles(WorkbookPart workbookPart)
    {
        if (workbookPart.WorkbookStylesPart is not null)
        {
            return;
        }

        WorkbookStylesPart stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
        stylesPart.Stylesheet = new Stylesheet(new Fonts(new Font()) { Count = 1 });
    }

    /// <summary>Formato condicional con una regla, que es lo mínimo que el esquema acepta.</summary>
    internal static ConditionalFormatting ConditionalFormattingOf(string reference) =>
        new(new ConditionalFormattingRule { Type = ConditionalFormatValues.CellIs, Priority = 1 })
        {
            SequenceOfReferences = new ListValue<StringValue> { InnerText = reference },
        };

    /// <summary>Fila de póliza de la PLANILLA: cuota y total vacíos, como los deja el analista.</summary>
    private static RowPlan PolicyRow(uint row, string cedula, string poliza) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("F", "CUOTA MENSUAL"),
        CellPlan.Text("G", poliza));

    /// <summary>Fila de la BASE con lo único que la aplicación lee: cédula, póliza y cuota.</summary>
    private static RowPlan BaseRow(uint row, string cedula, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));
}
