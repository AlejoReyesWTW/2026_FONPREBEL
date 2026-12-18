using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Metrics;

/// <summary>
/// Una entrada del selector de lote de la ficha V5: "Todos los lotes" o un lote concreto.
/// </summary>
/// <remarks>
/// <see cref="BatchId"/> nulo es el alcance global. El selector no guarda contadores: al cambiar de entrada
/// la pantalla vuelve a leer la base, así no hay dos fuentes de verdad.
/// </remarks>
public sealed record BatchFilterOption(int? BatchId, string Code, string Display)
{
    /// <summary>Etiqueta de la entrada global, que es la que se muestra al abrir la sección.</summary>
    public const string AllBatchesDisplay = "Todos los lotes";

    /// <summary>Entrada global: no filtra por ningún lote.</summary>
    public static BatchFilterOption AllBatches { get; } = new(null, string.Empty, AllBatchesDisplay);

    /// <summary>Arma las entradas del selector: primero la global y después cada lote guardado.</summary>
    public static IReadOnlyList<BatchFilterOption> ComputeOptions(IReadOnlyList<BatchSummary> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);

        List<BatchFilterOption> options = new(batches.Count + 1) { AllBatches };

        foreach (BatchSummary batch in batches)
        {
            options.Add(new BatchFilterOption(
                batch.BatchId,
                batch.Code,
                $"{batch.Code} · {BatchStatusText.For(batch.Status)}"));
        }

        return options;
    }
}

/// <summary>
/// Una entrada del selector de periodo de Métricas (S129, spec 0.45): «Todos los periodos» o un año y mes con
/// lotes registrados. El periodo no guarda contadores: sólo acota el alcance de la consulta a la base.
/// </summary>
public sealed record PeriodFilterOption(int? Year, int? Month, string Display)
{
    /// <summary>Etiqueta de la entrada global: sin filtro de periodo.</summary>
    public const string AllPeriodsDisplay = "Todos los periodos";

    /// <summary>Entrada global: no filtra por periodo, el tablero queda acumulado del histórico completo.</summary>
    public static PeriodFilterOption AllPeriods { get; } = new(null, null, AllPeriodsDisplay);

    private static readonly string[] MonthNames =
    [
        "Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio",
        "Julio", "Agosto", "Septiembre", "Octubre", "Noviembre", "Diciembre",
    ];

    /// <summary>
    /// Arma las entradas del selector: primero la global y después cada periodo con lotes registrados, del más
    /// nuevo al más viejo. Un mes sin lotes no se ofrece porque no tendría nada que mostrar.
    /// </summary>
    public static IReadOnlyList<PeriodFilterOption> ComputeOptions(IReadOnlyList<BatchSummary> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);

        List<PeriodFilterOption> options = new() { AllPeriods };

        foreach ((int Year, int Month) period in batches
            .Select(batch => (Year: batch.PeriodYear, Month: batch.PeriodMonth))
            .Distinct()
            .OrderByDescending(period => period.Year)
            .ThenByDescending(period => period.Month))
        {
            options.Add(new PeriodFilterOption(
                period.Year,
                period.Month,
                $"{MonthName(period.Month)} {period.Year}"));
        }

        return options;
    }

    /// <summary>Lotes del periodo elegido; todos cuando no hay filtro de periodo.</summary>
    public IReadOnlyList<BatchSummary> Apply(IReadOnlyList<BatchSummary> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);

        return Year is int year
            ? batches
                .Where(batch => batch.PeriodYear == year && (Month is not int month || batch.PeriodMonth == month))
                .ToArray()
            : batches;
    }

    private static string MonthName(int month) =>
        month >= 1 && month <= MonthNames.Length ? MonthNames[month - 1] : $"Mes {month}";
}

/// <summary>
/// Rótulo visible de los estados del lote y de la ejecución (Anexo F.3). Los nombres del enum son los
/// literales del spec y quedan en español porque los ve el analista; acá sólo se presentan legibles.
/// </summary>
internal static class BatchStatusText
{
    /// <summary>Rótulo visible del estado.</summary>
    public static string For(BatchStatus status) => status switch
    {
        BatchStatus.LISTO => "Listo",
        BatchStatus.EJECUTANDO => "En ejecución",
        BatchStatus.PAUSADO_POR_INCONSISTENCIA => "Pausado por inconsistencia",
        BatchStatus.VALIDANDO_RECUPERACION => "Validando recuperación",
        BatchStatus.LISTO_PARA_REANUDAR => "Listo para reanudar",
        BatchStatus.COMPLETADO => "Completado",
        BatchStatus.CANCELADO => "Cancelado",
        BatchStatus.CANCELADO_POR_ANALISTA => "Cancelado por el analista",
        BatchStatus.TERMINADO_POR_ANALISTA => "Terminado por el analista",
        _ => status.ToString(),
    };
}
