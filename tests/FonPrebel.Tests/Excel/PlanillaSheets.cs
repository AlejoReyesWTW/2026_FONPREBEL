using FonPrebel.Application.Interfaces;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// Hojas de prueba del cálculo del llenado (Anexo H.5): la BASE y la PLANILLA armadas en memoria, con los
/// encabezados reales y la numeración real de filas —la fila 1 es la de los encabezados—.
/// </summary>
internal static class PlanillaSheets
{
    internal static readonly string[] SourceHeaders =
    [
        "RAMO", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
        "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL",
    ];

    internal static readonly string[] TargetHeaders =
    [
        "MES", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
        "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL", "TOTAL MENSUAL POLIZA",
    ];

    /// <summary>La BASE: la hoja de la que salen los valores.</summary>
    internal static WorkbookSheet Source(params Dictionary<string, string>[] rows) =>
        new("AGOSTO", SourceHeaders, Rows(rows));

    /// <summary>La PLANILLA: la hoja que se completa.</summary>
    internal static WorkbookSheet Target(params Dictionary<string, string>[] rows) =>
        new("AGOSTO 2026", TargetHeaders, Rows(rows));

    /// <summary>Fila de póliza o de concepto, con la cuota y el total sólo cuando la prueba los escribe.</summary>
    internal static Dictionary<string, string> Row(string cedula, string poliza, string cuota, string? total = null)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal)
        {
            ["CEDULA ASOCIADO"] = cedula,
            ["# PÓLIZA"] = poliza,
        };

        if (cuota.Length > 0)
        {
            values["CUOTA MENSUAL"] = cuota;
        }

        if (!string.IsNullOrEmpty(total))
        {
            values["TOTAL MENSUAL POLIZA"] = total;
        }

        return values;
    }

    /// <summary>Las filas con su número real: la primera fila de datos es la 2.</summary>
    private static List<WorkbookRow> Rows(IReadOnlyList<Dictionary<string, string>> rows)
    {
        List<WorkbookRow> result = [];

        for (int index = 0; index < rows.Count; index++)
        {
            result.Add(new WorkbookRow(index + 2, rows[index]));
        }

        return result;
    }
}
