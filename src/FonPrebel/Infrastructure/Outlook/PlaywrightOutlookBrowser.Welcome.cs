using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S169 (T116, spec 0.63) y S174 (T121, spec 0.67): el cierre automático de la primera pantalla de Edge —la
/// de bienvenida e importación de ajustes de otro navegador— y el reconocimiento de la bienvenida cuando la
/// ventana quedó en ella tras abrir Outlook (por ejemplo después del descarte de la sesión). Vive aparte de
/// <c>PlaywrightOutlookBrowser.cs</c> para respetar el límite de líneas de S2, como el resto de las
/// parciales del navegador. La regla es la del resto del código de Outlook: selectores reales del DOM (id
/// estable, <c>aria-label</c>, texto visible, dirección y título) probados en orden; si el botón de no
/// importar no aparece, no se inventa nada y la apertura continúa — nunca queda esperando a una persona.
/// Best-effort: un fallo de lectura aquí no puede enmascarar la apertura.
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

    /// <summary>
    /// S174: los controles que delatan qué se vio cuando la pantalla no se reconoce —la bienvenida de
    /// Edge y, por si acaso, los campos del ingreso—. Cortos y sin datos: es lo que llega al diagnóstico.
    /// </summary>
    private static readonly (string Label, string Selector)[] SeenControls =
    [
        ("el botón Comenzar", "button:has-text(\"Comenzar\")"),
        ("el botón Get started", "button:has-text(\"Get started\")"),
        ("el botón Empezar", "button:has-text(\"Empezar\")"),
        ("el botón Personalizar", "button:has-text(\"Personalizar\")"),
        ("el botón No ahora", "[aria-label=\"No ahora\"]"),
        ("el botón Not now", "[aria-label=\"Not now\"]"),
        ("el campo de la cuenta", "#i0116"),
        ("el campo de la contraseña", "#i0118"),
    ];

    /// <summary>S174: los selectores de los controles propios de la pantalla de bienvenida de Edge.</summary>
    private static readonly string[] EdgeWelcomeSelectors =
        SeenControls.Take(4).Select(control => control.Selector).ToArray();

    /// <summary>S174: fragmentos de la dirección que identifican la pantalla de bienvenida de Edge.</summary>
    private static readonly string[] EdgeWelcomeUrlHints = ["edge://welcome", "edge://first-run", "/welcome"];

    /// <summary>S174: fragmentos del título que identifican la pantalla de bienvenida de Edge.</summary>
    private static readonly string[] EdgeWelcomeTitleHints = ["bienvenid", "welcome"];

    /// <summary>
    /// S174: cola de la apertura —cierra la bienvenida si está a la vista, espera a que la ventana diga algo
    /// reconocible y, si queda sin reconocer, reconoce y cierra la bienvenida de Edge por su DOM real y
    /// vuelve a navegar a Outlook, para que el ingreso aparezca de verdad. El camino del descarte (S166) y
    /// cualquier otra re-apertura pasan por acá.
    /// </summary>
    internal async Task OpenTailAsync(CancellationToken cancellationToken)
    {
        await TryDismissWelcomeScreenAsync(cancellationToken).ConfigureAwait(false);

        OutlookBrowserGate gate = await WaitForGateAsync(cancellationToken).ConfigureAwait(false);

        if (gate != OutlookBrowserGate.Unknown)
        {
            return;
        }

        if (!await IsEdgeWelcomeScreenAsync().ConfigureAwait(false))
        {
            await RecordUnrecognizedScreenAsync(cancellationToken).ConfigureAwait(false);

            return;
        }

        Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;
        logger.Information(
            "Sesión de Outlook: la ventana quedó en la pantalla de bienvenida de Edge; la aplicación la cierra " +
            "sola y vuelve a abrir Outlook.");

        await TryDismissWelcomeScreenAsync(cancellationToken).ConfigureAwait(false);
        await NavigateToOutlookAsync(cancellationToken).ConfigureAwait(false);
        await TryDismissWelcomeScreenAsync(cancellationToken).ConfigureAwait(false);
        await WaitForGateAsync(cancellationToken).ConfigureAwait(false);
        await RecordUnrecognizedScreenAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// S174: ¿lo que se ve es la pantalla de bienvenida de Edge? Se decide por su DOM real —la dirección
    /// (edge://welcome, edge://first-run), el título y los botones propios de la bienvenida— y no por
    /// suposiciones, igual que el resto del reconocimiento de pantallas.
    /// </summary>
    private async Task<bool> IsEdgeWelcomeScreenAsync()
    {
        string url = RequirePage().Url ?? string.Empty;

        if (EdgeWelcomeUrlHints.Any(fragment => url.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        string title = await SafeTitleAsync().ConfigureAwait(false);

        if (EdgeWelcomeTitleHints.Any(fragment => title.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return await AnyVisibleAsync(EdgeWelcomeSelectors).ConfigureAwait(false);
    }

    /// <summary>
    /// S174: vuelve a navegar a Outlook web desde la pantalla en que quedó la ventana. Un fallo de
    /// navegación —la bienvenida pudo cerrarse sola o cambiar— no enmascara el flujo: la apertura sigue.
    /// </summary>
    private async Task NavigateToOutlookAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RequirePage()
                .GotoAsync(OutlookMailUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded })
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception)
            || exception is InvalidOperationException)
        {
            // La bienvenida pudo cerrarse o navegar mientras se iba a Outlook: el flujo sigue.
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// S174: cuando la pantalla quedó sin reconocer, deja en la instantánea del diagnóstico opcional
    /// (título, dirección y controles visibles reconocibles) lo que se vio: es lo que la bitácora y el
    /// mini-log le dicen al analista sin correos, sin rutas y sin secretos.
    /// </summary>
    private async Task RecordUnrecognizedScreenAsync(CancellationToken cancellationToken)
    {
        try
        {
            string title = await SafeTitleAsync().ConfigureAwait(false);
            string[] labels = await VisibleSeenLabelsAsync().ConfigureAwait(false);

            LastScreen = OutlookScreenSnapshot.Create(
                OutlookBrowserGate.Unknown,
                title,
                RequirePage().Url,
                labels);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception)
            || exception is InvalidOperationException)
        {
            // La ventana pudo cerrarse o navegar mientras se leía: queda el diagnóstico anterior.
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>S174: los controles delatan de <see cref="SeenControls"/> que están visibles en este momento.</summary>
    private async Task<string[]> VisibleSeenLabelsAsync()
    {
        List<string> labels = [];

        foreach ((string label, string selector) in SeenControls)
        {
            if (await AnyVisibleAsync([selector]).ConfigureAwait(false))
            {
                labels.Add(label);
            }
        }

        return [.. labels];
    }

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
