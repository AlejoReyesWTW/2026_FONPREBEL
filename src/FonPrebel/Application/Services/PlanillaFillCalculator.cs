using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Application.Services;

/// <summary>
/// Calcula el plan de llenado del Consolidado 2 a partir del Consolidado 1 (Anexo H.5).
///
/// Reglas que aplica:
/// <list type="bullet">
/// <item>La planilla define qué se procesa: la aplicación nunca agrega filas (Anexo H.5.6).</item>
/// <item>Se agrupa por cédula y número de póliza; la cédula se arrastra cuando la celda viene vacía.</item>
/// <item>Solo son filas de póliza las que traen un número en <c># PÓLIZA</c> (Anexo H.5.1).</item>
/// <item>Los valores se asignan en el orden de aparición de cada grupo en el Consolidado 1.</item>
/// <item>Si la planilla trae una sola fila para una póliza que en el origen tiene varias, va la suma
/// (Anexo C.6).</item>
/// <item>Una fila sin dato en el origen se salta y se registra; no detiene el proceso (Anexo H.5.6).</item>
/// <item>Una celda con un valor distinto no se sobrescribe: se reporta como conflicto (Anexo H.5.5).</item>
/// </list>
///
/// La aritmética se hace con <see cref="decimal"/>, no con <c>double</c>, para que la suma no arrastre
/// el error de representación binaria que el archivo no tiene.
/// </summary>
public sealed class PlanillaFillCalculator : IPlanillaFillCalculator
{
    private const string CedulaHeader = "CEDULA ASOCIADO";
    private const string PolizaHeader = "# PÓLIZA";
    private const string CuotaHeader = "CUOTA MENSUAL";
    private const string TotalHeader = "TOTAL MENSUAL POLIZA";
    private const decimal AmountTolerance = 0.000001m;

    /// <inheritdoc />
    public PlanillaFillPlan Build(WorkbookSheet source, WorkbookSheet target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        ExcelColumnResolution sourceColumns = ExcelColumnMap.Resolve(
            source.Headers,
            [CedulaHeader, PolizaHeader, CuotaHeader]);

        ExcelColumnResolution targetColumns = ExcelColumnMap.Resolve(
            target.Headers,
            [CedulaHeader, PolizaHeader, CuotaHeader, TotalHeader]);

        List<string> issues = [];

        if (!sourceColumns.IsComplete)
        {
            issues.Add(
                $"Al Consolidado 1 (hoja \"{source.SheetName}\") le faltan columnas: {string.Join(", ", sourceColumns.Missing)}.");
        }

        if (!targetColumns.IsComplete)
        {
            issues.Add(
                $"Al Consolidado 2 (hoja \"{target.SheetName}\") le faltan columnas: {string.Join(", ", targetColumns.Missing)}.");
        }

        if (issues.Count > 0)
        {
            return PlanillaFillPlan.Blocked(issues);
        }

        Dictionary<string, List<string>> sourceIndex = IndexSource(
            source,
            sourceColumns.Resolved[CedulaHeader],
            sourceColumns.Resolved[PolizaHeader],
            sourceColumns.Resolved[CuotaHeader]);

        List<PolicyRow> policyRows = PolicyRowsOf(
            target,
            targetColumns.Resolved[CedulaHeader],
            targetColumns.Resolved[PolizaHeader],
            targetColumns.Resolved[CuotaHeader],
            targetColumns.Resolved[TotalHeader]);

        PlanillaFillPlanBuilder builder = new(
            targetColumns.Resolved[CuotaHeader],
            targetColumns.Resolved[TotalHeader]);

        int index = 0;

        while (index < policyRows.Count)
        {
            string key = Key(policyRows[index]);
            int end = index + 1;

            while (end < policyRows.Count && Key(policyRows[end]) == key)
            {
                end++;
            }

            builder.AddGroup(policyRows.GetRange(index, end - index), key, sourceIndex);
            index = end;
        }

        return builder.Build();
    }

    private static Dictionary<string, List<string>> IndexSource(
        WorkbookSheet source,
        string cedulaHeader,
        string polizaHeader,
        string cuotaHeader)
    {
        Dictionary<string, List<string>> index = new(StringComparer.Ordinal);
        string? lastCedula = null;

        foreach (WorkbookRow row in source.Rows)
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

            string key = lastCedula + "|" + poliza;

            if (!index.TryGetValue(key, out List<string>? quotas))
            {
                quotas = [];
                index[key] = quotas;
            }

            quotas.Add(row.Value(cuotaHeader).Trim());
        }

        return index;
    }

    private static List<PolicyRow> PolicyRowsOf(
        WorkbookSheet target,
        string cedulaHeader,
        string polizaHeader,
        string cuotaHeader,
        string totalHeader)
    {
        List<PolicyRow> rows = [];
        string? lastCedula = null;

        foreach (WorkbookRow row in target.Rows)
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

            rows.Add(new PolicyRow(
                row.RowNumber,
                lastCedula,
                poliza,
                row.Value(cuotaHeader).Trim(),
                row.Value(totalHeader).Trim()));
        }

        return rows;
    }

    private static string Key(PolicyRow row) => row.Cedula + "|" + row.Poliza;

    private static bool IsPolicyNumber(string value) =>
        value.Length > 0 && value.All(char.IsAsciiDigit);

    /// <summary>Fila de póliza del Consolidado 2, con lo que ya trae escrito.</summary>
    private sealed record PolicyRow(int RowNumber, string Cedula, string Poliza, string Cuota, string Total);

    /// <summary>Acumula el plan mientras recorre los grupos.</summary>
    private sealed class PlanillaFillPlanBuilder(string cuotaHeader, string totalHeader)
    {
        private readonly List<PlanillaFillValue> _values = [];
        private readonly List<PlanillaFillValue> _totals = [];
        private readonly List<PlanillaFillMerge> _merges = [];
        private readonly List<PlanillaFillSkip> _skipped = [];
        private readonly List<PlanillaFillConflict> _conflicts = [];

        public void AddGroup(List<PolicyRow> group, string key, Dictionary<string, List<string>> sourceIndex)
        {
            if (!sourceIndex.TryGetValue(key, out List<string>? quotas) || quotas.Count == 0)
            {
                foreach (PolicyRow row in group)
                {
                    _skipped.Add(new PlanillaFillSkip(
                        row.RowNumber,
                        $"No se encontró el dato de la fila {row.RowNumber} (cédula {row.Cedula}, póliza {row.Poliza}) en el Consolidado 1."));
                }

                return;
            }

            List<string> assigned = Assign(group, quotas);

            if (assigned.Count != group.Count)
            {
                foreach (PolicyRow row in group)
                {
                    _skipped.Add(new PlanillaFillSkip(
                        row.RowNumber,
                        $"La póliza {row.Poliza} de la cédula {row.Cedula} tiene {group.Count} fila(s) en la planilla y {quotas.Count} en el Consolidado 1: no hay forma de saber qué valor corresponde a cada fila."));
                }

                return;
            }

            List<PlanillaFillConflict> groupConflicts = [];

            for (int position = 0; position < group.Count; position++)
            {
                PolicyRow row = group[position];
                string value = assigned[position];

                if (row.Cuota.Length == 0)
                {
                    _values.Add(new PlanillaFillValue(row.RowNumber, cuotaHeader, value));
                }
                else if (!SameAmount(row.Cuota, value))
                {
                    groupConflicts.Add(new PlanillaFillConflict(row.RowNumber, cuotaHeader, row.Cuota, value));
                }
            }

            string? total = Total(assigned);

            if (total is null)
            {
                _skipped.Add(new PlanillaFillSkip(
                    group[0].RowNumber,
                    $"Los valores de la póliza {group[0].Poliza} de la cédula {group[0].Cedula} no son números: no se puede calcular el total."));
                _values.RemoveAll(value => group.Exists(row => row.RowNumber == value.RowNumber));

                return;
            }

            PolicyRow anchor = group[0];

            if (anchor.Total.Length == 0)
            {
                _totals.Add(new PlanillaFillValue(anchor.RowNumber, totalHeader, total));
            }
            else if (!SameAmount(anchor.Total, total))
            {
                groupConflicts.Add(new PlanillaFillConflict(anchor.RowNumber, totalHeader, anchor.Total, total));
            }

            if (groupConflicts.Count > 0)
            {
                _conflicts.AddRange(groupConflicts);
                _values.RemoveAll(value => group.Exists(row => row.RowNumber == value.RowNumber));
                _totals.RemoveAll(value => group.Exists(row => row.RowNumber == value.RowNumber));

                return;
            }

            if (group.Count > 1)
            {
                _merges.Add(new PlanillaFillMerge(anchor.RowNumber, group[^1].RowNumber, totalHeader));
            }
        }

        public PlanillaFillPlan Build() =>
            new(_values, _totals, _merges, _skipped, _conflicts, []);

        private static List<string> Assign(List<PolicyRow> group, List<string> quotas)
        {
            if (quotas.Count == group.Count)
            {
                return quotas;
            }

            if (group.Count == 1)
            {
                string? sum = Total(quotas);
                return sum is null ? [] : [sum];
            }

            return [];
        }

        private static string? Total(List<string> values)
        {
            decimal total = 0m;

            foreach (string value in values)
            {
                if (!TryParse(value, out decimal amount))
                {
                    return null;
                }

                total += amount;
            }

            return total.ToString(CultureInfo.InvariantCulture);
        }

        private static bool SameAmount(string left, string right)
        {
            if (TryParse(left, out decimal a) && TryParse(right, out decimal b))
            {
                // Tolerancia de una millonésima de peso: el resultado en caché de una fórmula lo calculó
                // Excel en coma flotante de doble precisión, y compararlo exacto contra una suma decimal
                // marca diferencias en la decimoquinta cifra que no existen como diferencia de dinero.
                return Math.Abs(a - b) <= AmountTolerance;
            }

            return string.Equals(left, right, StringComparison.Ordinal);
        }

        private static bool TryParse(string value, out decimal amount) =>
            decimal.TryParse(
                value,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out amount);
    }
}
