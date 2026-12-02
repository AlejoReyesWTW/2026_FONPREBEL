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
/// <item>Una celda con un valor distinto no se sobrescribe: ese grupo se deja intacto y se informa (Anexo H.5.5).</item>
/// <item>En una fila de póliza el cero cuenta como vacío y se completa con la BASE (S56); en una fila de
/// concepto el cero no se toca.</item>
/// </list>
///
/// Un grupo con cualquier incongruencia se deja entero sin tocar y la corrida sigue con el siguiente (S55): el
/// plan no lo incluye y lo informa en <see cref="PlanillaFillPlan.UntouchedGroups"/> con su fila, su cédula, su
/// póliza y su motivo.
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

    /// <summary>
    /// Motivo de una fila que no se completa porque su celda trae una fórmula guardada como texto. Es el caso
    /// real de la fila 212 de AGOSTO 2026, donde Excel muestra el texto <c>'=27711*2'</c> y no un número.
    /// </summary>
    internal const string TextFormulaReason =
        "La celda tiene una fórmula guardada como texto; hay que convertirla en número antes de continuar";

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
                $"A la BASE (hoja «{source.SheetName}») le faltan columnas: {string.Join(", ", sourceColumns.Missing)}");
        }

        if (!targetColumns.IsComplete)
        {
            issues.Add(
                $"A la PLANILLA (hoja «{target.SheetName}») le faltan columnas: {string.Join(", ", targetColumns.Missing)}");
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
            targetColumns.Resolved[TotalHeader],
            source.SheetName);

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

    /// <summary>
    /// Indica si la celda cuenta como vacía en una fila de póliza: sin valor o con un cero (S56). El cero de
    /// una póliza es un faltante, no un importe; el de una fila de concepto ni siquiera se mira, porque esa
    /// fila no entra al cruce.
    /// </summary>
    private static bool IsZero(string value) =>
        value.Length > 0 && AmountText.TryParse(value, out decimal amount) && amount == 0m;

    private static bool IsPolicyNumber(string value) =>
        value.Length > 0 && value.All(char.IsAsciiDigit);

    /// <summary>Fila de póliza del Consolidado 2, con lo que ya trae escrito.</summary>
    private sealed record PolicyRow(int RowNumber, string Cedula, string Poliza, string Cuota, string Total);

    /// <summary>Acumula el plan mientras recorre los grupos.</summary>
    /// <remarks>
    /// Los motivos van a la bitácora tal como se leen (S54): nombran la BASE y la PLANILLA, no «el Consolidado 1»
    /// ni «el Consolidado 2», y no terminan en punto porque la línea que los envuelve agrega el suyo.
    /// </remarks>
    private sealed class PlanillaFillPlanBuilder(string cuotaHeader, string totalHeader, string sourceSheetName)
    {
        private readonly List<PlanillaFillValue> _values = [];
        private readonly List<PlanillaFillValue> _totals = [];
        private readonly List<PlanillaFillMerge> _merges = [];
        private readonly List<PlanillaFillSkip> _skipped = [];
        private readonly List<PlanillaFillConflict> _conflicts = [];
        private readonly List<PlanillaFillUntouchedGroup> _untouched = [];
        private int _groups;

        public void AddGroup(List<PolicyRow> group, string key, Dictionary<string, List<string>> sourceIndex)
        {
            _groups++;

            bool textFormula = group.Exists(row =>
                AmountText.IsTextFormula(row.Cuota) || AmountText.IsTextFormula(row.Total));

            if (!sourceIndex.TryGetValue(key, out List<string>? quotas) || quotas.Count == 0)
            {
                LeaveUntouched(
                    group,
                    textFormula
                        ? TextFormulaReason
                        : $"No se encontró esta fila en la hoja «{sourceSheetName}» de la BASE (cédula {group[0].Cedula}, póliza {group[0].Poliza})");

                return;
            }

            if (textFormula || quotas.Exists(AmountText.IsTextFormula))
            {
                LeaveUntouched(group, TextFormulaReason);

                return;
            }

            List<string> assigned = Assign(group, quotas);

            if (assigned.Count != group.Count)
            {
                LeaveUntouched(
                    group,
                    $"La póliza {group[0].Poliza} de la cédula {group[0].Cedula} tiene {group.Count} fila(s) en la PLANILLA y {quotas.Count} en la BASE: no hay forma de saber qué valor corresponde a cada fila");

                return;
            }

            List<PlanillaFillConflict> groupConflicts = [];
            List<PlanillaFillValue> groupValues = [];

            for (int position = 0; position < group.Count; position++)
            {
                PolicyRow row = group[position];
                string value = assigned[position];

                if (row.Cuota.Length == 0)
                {
                    groupValues.Add(new PlanillaFillValue(row.RowNumber, cuotaHeader, value));
                }
                else if (!AmountText.SameAmount(row.Cuota, value))
                {
                    if (IsZero(row.Cuota))
                    {
                        groupValues.Add(new PlanillaFillValue(row.RowNumber, cuotaHeader, value));
                    }
                    else
                    {
                        groupConflicts.Add(new PlanillaFillConflict(row.RowNumber, cuotaHeader, row.Cuota, value));
                    }
                }
            }

            string? total = Total(assigned);

            if (total is null)
            {
                LeaveUntouched(
                    group,
                    $"Los valores de la póliza {group[0].Poliza} de la cédula {group[0].Cedula} no son números: no se puede calcular el total");

                return;
            }

            PolicyRow anchor = group[0];

            // El total se escribe cuando la celda está vacía o en cero; si difiere con otro valor es una
            // incongruencia que deja el grupo entero sin tocar (S55).
            bool totalChanges = anchor.Total.Length == 0 || IsZero(anchor.Total);

            if (!totalChanges && !AmountText.SameAmount(anchor.Total, total))
            {
                groupConflicts.Add(new PlanillaFillConflict(anchor.RowNumber, totalHeader, anchor.Total, total));
            }

            if (groupConflicts.Count > 0)
            {
                string reason = groupConflicts.Count == 1
                    ? "La PLANILLA ya trae escrito otro valor en este grupo"
                    : $"La PLANILLA ya trae escrito otro valor en {groupConflicts.Count} celdas de este grupo";

                _conflicts.AddRange(groupConflicts);
                _untouched.Add(new PlanillaFillUntouchedGroup(
                    group[0].RowNumber, group[0].Cedula, group[0].Poliza, group.Count, reason));

                return;
            }

            // «Escrito» —alguna cuota o el total cambian— decide una sola vez las tres escrituras del grupo.
            bool written = groupValues.Count > 0 || totalChanges;

            if (!written)
            {
                return;
            }

            _values.AddRange(groupValues);
            // A85: un grupo que se escribe lleva siempre su total como fórmula con el resultado en caché, aunque
            // la celda ya tuviera el número correcto escrito como valor. Un total congelado deja de responder
            // cuando alguien cambia una cuota a mano.
            _totals.Add(new PlanillaFillValue(anchor.RowNumber, totalHeader, total));

            if (group.Count > 1)
            {
                _merges.Add(new PlanillaFillMerge(anchor.RowNumber, group[^1].RowNumber, totalHeader));
            }
        }

        public PlanillaFillPlan Build() =>
            new(_values, _totals, _merges, _skipped, _conflicts, [])
            {
                Groups = _groups,
                UntouchedGroups = _untouched,
            };

        /// <summary>
        /// Deja el grupo entero sin tocar: registra cada fila sin completar para la bitácora y el grupo con su
        /// fila, su cédula, su póliza y su motivo (S55).
        /// </summary>
        private void LeaveUntouched(List<PolicyRow> group, string reason)
        {
            AddSkips(group, reason);
            _untouched.Add(new PlanillaFillUntouchedGroup(
                group[0].RowNumber,
                group[0].Cedula,
                group[0].Poliza,
                group.Count,
                reason));
        }

        /// <summary>Registra una fila del grupo sin completar, con el motivo que la bitácora muestra.</summary>
        private void AddSkips(List<PolicyRow> group, string reason)
        {
            foreach (PolicyRow row in group)
            {
                _skipped.Add(new PlanillaFillSkip(row.RowNumber, reason));
            }
        }

        private static List<string> Assign(List<PolicyRow> group, List<string> quotas)
        {
            if (quotas.Count == group.Count)
            {
                // El valor se escribe como número, no como el texto original: «48.699,20» dentro de una celda
                // numérica estaría corrupto (A73).
                return [.. quotas.Select(AmountText.Canonical)];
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
                if (!AmountText.TryParse(value, out decimal amount))
                {
                    return null;
                }

                total += amount;
            }

            return total.ToString(CultureInfo.InvariantCulture);
        }
    }
}
