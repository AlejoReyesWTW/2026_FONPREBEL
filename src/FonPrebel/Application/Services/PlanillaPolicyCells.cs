using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Application.Services;

/// <summary>
/// §2.24 (spec 0.25) «La PLANILLA tiene que llegar vacía en las dos columnas que se llenan»: cuenta las filas de
/// póliza que ya traen un importe escrito en <c>CUOTA MENSUAL</c> o en <c>TOTAL MENSUAL POLIZA</c>.
/// </summary>
/// <remarks>
/// <para>
/// Es una lectura, no una corrección: no toca el archivo ni intenta adivinar si el valor que ya está es el
/// correcto. Si una celda de póliza trae algo, se avisa antes de empezar, porque el sistema no reemplaza los
/// valores establecidos y con las celdas llenas no puede calcular los totales.
/// </para>
/// <para>
/// Qué es una fila de póliza y cuándo una celda cuenta como vacía se decide con las mismas reglas del Anexo H.5:
/// la fila es de póliza cuando <c># PÓLIZA</c> trae un número, la cédula se arrastra cuando la celda viene vacía
/// y un cero cuenta como vacío porque en una póliza es un faltante y no un importe (S56).
/// </para>
/// </remarks>
public static class PlanillaPolicyCells
{
    private const string CedulaHeader = "CEDULA ASOCIADO";
    private const string PolizaHeader = "# PÓLIZA";
    private const string CuotaHeader = "CUOTA MENSUAL";
    private const string TotalHeader = "TOTAL MENSUAL POLIZA";

    /// <summary>
    /// Filas de póliza de la hoja que ya traen un importe escrito en las dos columnas que el sistema llena. Una
    /// hoja sin esas columnas devuelve cero: el plan de llenado lo reporta al empezar, no este aviso.
    /// </summary>
    public static int CountFilled(WorkbookSheet planilla)
    {
        ArgumentNullException.ThrowIfNull(planilla);

        ExcelColumnResolution columns = ExcelColumnMap.Resolve(
            planilla.Headers,
            [CedulaHeader, PolizaHeader, CuotaHeader, TotalHeader]);

        if (!columns.IsComplete)
        {
            return 0;
        }

        string cedulaHeader = columns.Resolved[CedulaHeader];
        string polizaHeader = columns.Resolved[PolizaHeader];
        string cuotaHeader = columns.Resolved[CuotaHeader];
        string totalHeader = columns.Resolved[TotalHeader];

        int filled = 0;
        string? lastCedula = null;

        foreach (WorkbookRow row in planilla.Rows)
        {
            if (row.Has(cedulaHeader))
            {
                lastCedula = row.Value(cedulaHeader).Trim();
            }

            string poliza = row.Value(polizaHeader).Trim();

            if (lastCedula is null || !IsPolicyNumber(poliza))
            {
                continue;
            }

            if (HasAmount(row.Value(cuotaHeader)) || HasAmount(row.Value(totalHeader)))
            {
                filled++;
            }
        }

        return filled;
    }

    /// <summary>Una celda con algo escrito que no sea cero: un importe, o texto que habría que revisar.</summary>
    private static bool HasAmount(string value)
    {
        string trimmed = value.Trim();

        if (trimmed.Length == 0)
        {
            return false;
        }

        return !(AmountText.TryParse(trimmed, out decimal amount) && amount == 0m);
    }

    private static bool IsPolicyNumber(string value) =>
        value.Length > 0 && value.All(char.IsAsciiDigit);
}
