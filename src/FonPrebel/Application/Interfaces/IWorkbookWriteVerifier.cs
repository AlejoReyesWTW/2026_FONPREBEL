namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Verificación después de escribir (Anexo H.7, tarea A31): relee el libro recién escrito y comprueba, contra
/// el plan y contra el original, que esté lo planeado y que no haya cambiado nada más.
///
/// Se ejecuta siempre antes de reemplazar el original; si algo no coincide, el original no se reemplaza.
/// </summary>
public interface IWorkbookWriteVerifier
{
    /// <summary>
    /// Compara el archivo escrito con el plan y con el original. No lanza por diferencias: las devuelve en
    /// <see cref="WorkbookVerification.Failures"/>, en español y diciendo qué celda o combinación falló.
    /// </summary>
    WorkbookVerification Verify(
        string writtenPath,
        string originalPath,
        WorkbookSheet target,
        PlanillaFillPlan plan);
}

/// <summary>
/// Resultado de la verificación. Los conteos son de lo que se comprobó y coincidió; <see cref="Failures"/>
/// queda vacío sólo cuando todo coincide.
/// </summary>
public sealed record WorkbookVerification(int Cells, int Formulae, int Merges, IReadOnlyList<string> Failures)
{
    /// <summary>Indica si la escritura se puede dar por buena.</summary>
    public bool Succeeded => Failures.Count == 0;

    /// <summary>Línea única de éxito de la verificación, con los tres conteos.</summary>
    public string Summary =>
        $"Verificado: {Cells} celdas, {Formulae} fórmulas y {Merges} combinaciones coinciden con lo planeado.";
}
