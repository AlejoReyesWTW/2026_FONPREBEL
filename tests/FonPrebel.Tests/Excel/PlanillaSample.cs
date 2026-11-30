using System.IO;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// La PLANILLA de prueba con la forma del archivo real: encabezados por nombre, una fila de concepto que no
/// se toca, un grupo de póliza de tres filas en las filas 5 a 7, una fórmula que ya existía, una combinación
/// que ya existía y una segunda hoja que no se toca nunca.
/// </summary>
internal static class PlanillaSample
{
    internal const string FileName = "PLANILLA DE COBROS 2026.xlsx";

    internal const string SheetName = "AGOSTO 2026";

    internal const string OtherSheet = "NOTAS";

    /// <summary>Combinación que ya existía en la hoja y no se debe deshacer ni repetir.</summary>
    internal const string ExistingMerge = "A20:A25";

    /// <summary>Fórmula que ya existía en la hoja: su texto y su resultado en caché no cambian.</summary>
    internal const string ExistingFormulaCell = "K4";

    internal const string ExistingFormula = "H4*2";

    internal const string ExistingFormulaCached = "2000";

    /// <summary>Crea el libro de prueba en la carpeta indicada y devuelve su ruta.</summary>
    /// <param name="folder">Carpeta donde se crea el libro.</param>
    /// <param name="existingMerge">Combinación que ya existía en la hoja.</param>
    internal static string Create(string folder, string existingMerge = ExistingMerge)
    {
        string path = Path.Combine(folder, FileName);

        return WorkbookFile.Create(
            path,
            SheetPlan
                .With(
                    SheetName,
                    ConceptRow(),
                    PolicyRow(5),
                    PolicyRow(6),
                    PolicyRow(7))
                .Merged(existingMerge),
            SheetPlan.With(
                OtherSheet,
                RowPlan.At(2, CellPlan.Text("A", "NOTA"), CellPlan.Text("B", "esta hoja no se toca")),
                RowPlan.At(3, CellPlan.Text("A", "CONTROL"), CellPlan.Formula("C", "1+1", "2"))));
    }

    /// <summary>
    /// El mismo libro con una fórmula guardada como texto en la cuota del grupo: el caso real de la fila 212
    /// de AGOSTO 2026, donde Excel muestra el texto y no el resultado.
    /// </summary>
    internal static string CreateWithTextFormula(string folder)
    {
        string path = Path.Combine(folder, FileName);

        return WorkbookFile.Create(
            path,
            SheetPlan
                .With(
                    SheetName,
                    ConceptRow(),
                    RowPlan.At(
                        5,
                        CellPlan.Text("A", "JUBILADOS"),
                        CellPlan.Text("B", "15376284"),
                        CellPlan.Text("C", "PEREZ, ANA"),
                        CellPlan.Text("D", "RIESGO ASEGURADO"),
                        CellPlan.Text("E", "COMPAÑÍA DE SEGUROS"),
                        CellPlan.Text("F", "CUOTA MENSUAL"),
                        CellPlan.Text("G", "23147"),
                        CellPlan.Text("H", "=27711*2")))
                .Merged(ExistingMerge));
    }

    /// <summary>La fila de concepto: no es póliza, tiene su cuota escrita y no se toca nunca.</summary>
    private static RowPlan ConceptRow() => RowPlan.At(
        4,
        CellPlan.Text("A", "JUBILADOS"),
        CellPlan.Text("B", "15376284"),
        CellPlan.Text("C", "PEREZ, ANA"),
        CellPlan.Text("D", "RIESGO ASEGURADO"),
        CellPlan.Text("E", "COMPAÑÍA DE SEGUROS"),
        CellPlan.Text("F", "CUOTA ADMINISTRACION"),
        CellPlan.Number("H", "1000"),
        CellPlan.Formula("K", ExistingFormula, ExistingFormulaCached));

    /// <summary>
    /// El plan que produce la calculadora para este libro: tres cuotas y el total del grupo en una sola celda
    /// combinada (Anexo C).
    /// </summary>
    internal static PlanillaFillPlan Plan() => new(
        [
            new PlanillaFillValue(5, "CUOTA MENSUAL", "795060"),
            new PlanillaFillValue(6, "CUOTA MENSUAL", "795060"),
            new PlanillaFillValue(7, "CUOTA MENSUAL", "1114470"),
        ],
        [new PlanillaFillValue(5, "TOTAL MENSUAL POLIZA", "2704590")],
        [new PlanillaFillMerge(5, 7, "TOTAL MENSUAL POLIZA")],
        [],
        [],
        []);

    /// <summary>Fila de póliza del grupo: la cuota y el total están vacíos en el archivo.</summary>
    private static RowPlan PolicyRow(uint row) => RowPlan.At(
        row,
        CellPlan.Text("A", "JUBILADOS"),
        CellPlan.Text("B", "15376284"),
        CellPlan.Text("C", "PEREZ, ANA"),
        CellPlan.Text("D", "RIESGO ASEGURADO"),
        CellPlan.Text("E", "COMPAÑÍA DE SEGUROS"),
        CellPlan.Text("F", "CUOTA MENSUAL"),
        CellPlan.Text("G", "23147"));
}
