namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S169 (T116, spec 0.63): el cierre automático de la primera pantalla de Edge —la de bienvenida e
/// importación de ajustes de otro navegador—. Vive aparte de <c>PlaywrightOutlookBrowser.cs</c> para
/// respetar el límite de líneas de S2, como el resto de las parciales del navegador. La regla es la
/// del resto del código de Outlook: selectores reales del DOM (id estable, texto visible) probados en
/// orden; si el botón de no importar no aparece, no se inventa nada y la apertura continúa — nunca
/// queda esperando a una persona. Best-effort: un fallo de lectura aquí no puede enmascarar la
/// apertura.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>
    /// El botón de «no importar» de la primera pantalla de Edge, en español y en inglés. Los id
    /// estables van primero; después los textos visibles de las variantes que ha mostrado Edge.
    /// </summary>
    private static readonly string[] SkipImportSelectors =
    [
        "#no thanks",
        "#noThanks",
        "[aria-label=\"No ahora\"]",
        "[aria-label=\"Not now\"]",
        "button:has-text(\"No ahora\")",
        "button:has-text(\"Not now\")",
        "button:has-text(\"Omitir\")",
        "button:has-text(\"Skip\")",
        "button:has-text(\"Más tarde\")",
        "button:has-text(\"Later\")",
    ];

    /// <summary>Cierra la pantalla de bienvenida de Edge si está a la vista y sigue la apertura.</summary>
    private async Task TryDismissWelcomeScreenAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ClickFirstVisibleAsync(SkipImportSelectors).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception)
            || exception is InvalidOperationException)
        {
            // La pantalla pudo cerrarse o navegar mientras se buscaba el botón: la apertura sigue.
        }

        cancellationToken.ThrowIfCancellationRequested();
    }
}
