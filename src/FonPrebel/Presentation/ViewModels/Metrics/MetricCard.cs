using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels.Metrics;

/// <summary>
/// Una tarjeta del tablero de Métricas (ficha V5, §2.22): un número grande, su etiqueta y, cuando la
/// tarjeta lo necesita, líneas de detalle con su propio contador.
/// </summary>
/// <remarks>
/// Es inmutable a propósito: cada refresco arma tarjetas nuevas a partir de los contadores leídos de
/// SQLite, así la pantalla nunca muestra un valor que no venga de la base. <see cref="Note"/> es la
/// explicación de una tarjeta pendiente, que va debajo de los contadores y con ajuste de línea.
/// </remarks>
public sealed record MetricCard(
    string Title,
    SymbolRegular Icon,
    string Value,
    string Caption,
    IReadOnlyList<MetricDetail> Details,
    bool IsPending = false,
    string? Note = null)
{
    /// <summary>Verdadero cuando la tarjeta tiene detalle que se puede desplegar debajo (S120).</summary>
    public bool HasDetail => Details.Count > 0 || !string.IsNullOrWhiteSpace(Note);

    /// <summary>
    /// Título del detalle desplegable: dice a qué tarjeta pertenece, para que el bloque se entienda sin mirar la
    /// tarjeta de arriba (S129).
    /// </summary>
    public string DetailTitle => $"Detalle de: {Title}";
}

/// <summary>Una línea de detalle de una tarjeta: etiqueta corta y su contador ya formateado.</summary>
public sealed record MetricDetail(string Label, string Value);
