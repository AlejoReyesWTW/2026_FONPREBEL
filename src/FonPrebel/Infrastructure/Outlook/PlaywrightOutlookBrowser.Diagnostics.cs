using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r18 (spec 0.38, S90/T38): diagnóstico del redactor y cierre del compositor cuando el envío falla.
/// Vive aparte de <c>PlaywrightOutlookBrowser.Send.cs</c> para respetar el límite de líneas de S2.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    // Sólo atributos y textos cortos de controles: nunca lee value, innerText de campos editables ni el cuerpo,
    // así que no arrastra destinatarios, asunto, cuerpo, códigos ni contraseñas a la bitácora. S108/T56 suma los
    // atributos del control de archivo (accept/multiple) y la identidad estructural de botones y opciones del
    // menú del clip (data-automationid, id de Outlook, texto corto), que es lo que dice qué control vio el envío.
    private const string ControlLabelsScript = """
        () => {
          const nodes = Array.from(document.querySelectorAll(
            'button, [role="button"], [role="menuitem"], input, textarea, select, [contenteditable="true"], [role="textbox"], [role="combobox"]'
          )).slice(0, 160);
          const labels = [];
          for (const el of nodes) {
            const tag = (el.tagName || '').toLowerCase();
            const role = (el.getAttribute('role') || '').toLowerCase();
            const type = (el.getAttribute('type') || '').toLowerCase();
            const add = function (value) {
              if (typeof value !== 'string') return;
              const text = value.replace(/\s+/g, ' ').trim();
              if (text.length > 0 && text.length <= 120 && !text.includes('@')) labels.push(text);
            };
            add(el.getAttribute('aria-label'));
            add(el.getAttribute('placeholder'));
            if (tag === 'input' && type === 'file') {
              add('adjunto accept=' + (el.getAttribute('accept') || '(vacío)'));
              add(el.hasAttribute('multiple') ? 'adjunto multiple' : 'adjunto simple');
              add(el.getAttribute('title'));
            }
            if (tag === 'button' || role === 'button' || role === 'menuitem') {
              add(el.getAttribute('title'));
              const automation = el.getAttribute('data-automationid');
              if (automation) add('control=' + automation);
              if (el.id) add('id=' + String(el.id).slice(0, 60));
              if (!el.hasAttribute('aria-label')) {
                const text = (el.textContent || '').replace(/\s+/g, ' ').trim();
                if (text.length > 0 && text.length <= 60 && !text.includes('@')) labels.push(text);
              }
            }
          }
          return labels;
        }
        """;

    private readonly Serilog.ILogger? _logger;

    /// <summary>
    /// S172: conductor de Playwright que la apertura usa en vez del real, para las pruebas del ciclo de vida
    /// del contexto propio. Nulo usa <see cref="Playwright.CreateAsync"/>, el camino de siempre.
    /// </summary>
    internal IPlaywright? PlaywrightOverride { get; set; }

    /// <summary>Constructor de prueba: usa una página de Playwright ya preparada y tiempos cortos.</summary>
    internal PlaywrightOutlookBrowser(
        string profileDirectory,
        IPage page,
        Serilog.ILogger? logger = null,
        TimeSpan? stepTimeout = null,
        TimeSpan? pollInterval = null,
        TimeSpan? hostSettle = null)
        : this(profileDirectory)
    {
        _page = page;
        _logger = logger;
        _sendStepTimeout = stepTimeout ?? StepTimeout;
        _sendPollInterval = pollInterval ?? PollInterval;
        _gateStepTimeout = stepTimeout ?? StepTimeout;
        _hostSettleTime = hostSettle ?? HostSettleTime;
    }

    /// <summary>
    /// §2.30 r18 (S90): deja en errores.log la pantalla que vio el envío cuando faltó el botón de redactar o un
    /// campo del redactor: título, dirección saneada y etiquetas visibles, sin contenido del correo.
    /// </summary>
    private async Task LogSendDiagnosticAsync(string reason, OutlookEmailMessage message)
    {
        string? title = null;
        string? url = null;
        string[] labels = [];

        try
        {
            IPage page = RequirePage();
            url = page.Url;
            title = await page.TitleAsync().ConfigureAwait(false);
            labels = await page.EvaluateAsync<string[]>(ControlLabelsScript).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception) || exception is InvalidOperationException)
        {
            // La ventana pudo cerrarse o navegar mientras se leía: queda el diagnóstico con lo que sí se leyó.
        }

        OutlookScreenSnapshot snapshot = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            RedactSendContent(title, message),
            url,
            labels.Where(label => !ContainsSendContent(label, message)));
        // S109/T57: el compositor vive al final del DOM y el barrido de etiquetas se corta a 160 nodos, así que
        // el error lleva además un resumen enfocado y saneado del Asunto, Enviar, overlays y controles.
        string composer = await BuildComposerDiagnosticAsync(message).ConfigureAwait(false);
        Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;

        logger.Error(
            "Envío de correo detenido en Outlook web: {Motivo:l}. Pantalla: título «{Titulo:l}», dirección {Direccion:l}; etiquetas visibles: {Etiquetas:l}. Compositor: {Compositor:l}.",
            reason,
            snapshot.Title,
            snapshot.Url,
            snapshot.FormatLabels(),
            composer);
    }

    /// <summary>Quita del título cualquier texto escrito en el correo y cualquier dirección de correo.</summary>
    private static string RedactSendContent(string? text, OutlookEmailMessage message)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string result = Regex.Replace(text, @"[^\s@]+@[^\s@]+\.[^\s@]+", "(correo omitido)");

        foreach (string sensitive in SendContent(message))
        {
            result = result.Replace(sensitive, "(contenido omitido)", StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    private static bool ContainsSendContent(string label, OutlookEmailMessage message) =>
        SendContent(message).Any(sensitive => label.Contains(sensitive, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> SendContent(OutlookEmailMessage message)
    {
        IEnumerable<string> values = [message.To, .. message.Cc, message.Subject, message.Body];

        return values
            .Select(value => value?.Trim() ?? string.Empty)
            .Where(value => value.Length >= 3);
    }

    /// <summary>
    /// S93/T41 (R4-001): fallo posterior a pulsar «Enviar». El envío pudo ser aceptado, así que no se pulsa
    /// Descartar: se registra el diagnóstico y se recupera la bandeja para el siguiente destinatario.
    /// </summary>
    private async Task<OutlookSendResult> FailSendAfterSendAsync(
        OutlookEmailMessage message,
        string reason,
        CancellationToken cancellationToken)
    {
        if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
        {
            return OutlookSendResult.SessionExpired();
        }

        await LogSendDiagnosticAsync(reason, message).ConfigureAwait(false);
        await RecoverMailboxAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return OutlookSendResult.Failed(reason);
    }

    /// <summary>
    /// §2.30 r8, r17, S90 y S95/T43: cierra o descarta el compositor abierto tras un fallo previo a Enviar.
    /// Verifica que se haya cerrado; si tras Descartar/Escape hay un diálogo de confirmación visible, pulsa su
    /// botón una vez; si sigue abierto, recupera la bandeja en el host actual. Nunca cambia el motivo original.
    /// </summary>
    private async Task DiscardComposerAsync()
    {
        try
        {
            if (!await IsComposerOpenAsync().ConfigureAwait(false))
            {
                return;
            }

            await CloseWaitToSendDialogAsync().ConfigureAwait(false);
            await ClickFirstVisibleAsync(OutlookComposerSelectors.DiscardButtons).ConfigureAwait(false);
            await Task.Delay(_sendPollInterval).ConfigureAwait(false);

            // S110/T58: el diálogo de confirmación del descarte se confirma DENTRO del diálogo (con Escape de
            // segundo intento) y se verifica que el diálogo y su fondo desaparecieran.
            bool confirmed = await IsComposerOpenAsync().ConfigureAwait(false)
                && await TryConfirmDiscardDialogAsync().ConfigureAwait(false);

            if (confirmed)
            {
                await Task.Delay(_sendPollInterval).ConfigureAwait(false);
            }

            if (!confirmed && await IsComposerOpenAsync().ConfigureAwait(false))
            {
                await RequirePage().Keyboard.PressAsync("Escape").ConfigureAwait(false);
                await Task.Delay(_sendPollInterval).ConfigureAwait(false);
            }

            if (!confirmed && await IsComposerOpenAsync().ConfigureAwait(false))
            {
                await TryConfirmDiscardDialogAsync().ConfigureAwait(false);
            }

            for (int attempt = 0; attempt < 6 && await IsComposerOpenAsync().ConfigureAwait(false); attempt++)
            {
                await Task.Delay(_sendPollInterval).ConfigureAwait(false);
            }

            if (await IsComposerOpenAsync().ConfigureAwait(false))
            {
                await RecoverMailboxAsync().ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // El compositor pudo cerrarse o la ventana cambiar: el fallo original manda y no se enmascara.
        }
    }

    /// <summary>
    /// S95/T43 y S110/T58: si hay un diálogo modal visible del compositor, pulsa su botón de confirmación
    /// DENTRO del diálogo (nunca un «OK» suelto de la página) y, si el clic no cierra el diálogo, pulsa Escape
    /// como segundo intento. Devuelve verdadero sólo si el diálogo y su fondo desaparecieron.
    /// </summary>
    private async Task<bool> TryConfirmDiscardDialogAsync() =>
        await AnyComposerDialogVisibleAsync().ConfigureAwait(false)
        && await CloseComposerDialogsAsync().ConfigureAwait(false);

    /// <summary>
    /// S101/T49: pulsa el primer control visible entre TODAS las coincidencias de cada selector, no solo la
    /// primera del DOM (puede haber un OK oculto antes del botón visible del diálogo).
    /// </summary>
    private async Task<bool> ClickFirstVisibleMatchAsync(string[] selectors)
    {
        IPage page = RequirePage();

        foreach (string selector in selectors)
        {
            try
            {
                ILocator all = page.Locator(selector);
                int count = await all.CountAsync().ConfigureAwait(false);

                for (int index = 0; index < Math.Min(count, 40); index++)
                {
                    ILocator candidate = all.Nth(index);

                    if (!await candidate.IsVisibleAsync().ConfigureAwait(false))
                    {
                        continue;
                    }

                    await candidate.ClickAsync(
                        new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);

                    return true;
                }
            }
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // Otro candidato: se prueba el siguiente selector.
            }
        }

        return false;
    }

    /// <summary>Dice si el compositor sigue abierto por alguno de sus controles reconocibles.</summary>
    private async Task<bool> IsComposerOpenAsync() =>
        await AnyVisibleAsync(OutlookComposerSelectors.SubjectFields).ConfigureAwait(false)
        || await AnyVisibleAsync(OutlookComposerSelectors.ToFields).ConfigureAwait(false)
        || await AnyVisibleAsync(OutlookComposerSelectors.BodyFields).ConfigureAwait(false)
        || await AnyVisibleSendButtonAsync().ConfigureAwait(false);

    /// <summary>
    /// S174 (spec 0.67): qué se vio en la ventana cuando la pantalla no se reconoce —título de la página,
    /// sólo el dominio de la dirección y el primer control reconocible, o «ninguno de los marcadores
    /// esperados»—. Corto y seguro: sin correos (enmascarados), sin rutas del usuario y sin la contraseña;
    /// es el texto que la bitácora y el mini-log le muestran al analista.
    /// </summary>
    /// <param name="title">Título de la página, tal como se leyó; puede venir vacío.</param>
    /// <param name="url">Dirección de la página, ya saneada (host y ruta) o cruda.</param>
    /// <param name="seen">
    /// Primer control reconocible que se vio, con su nombre corto (por ejemplo «Comenzar»); nulo o vacío
    /// cuando no se vio ninguno de los marcadores esperados.
    /// </param>
    internal static string DescribeSeenScreen(string? title, string? url, string? seen)
    {
        string cleanTitle = CleanSeenTitle(title);
        string titlePart = cleanTitle.Length == 0 ? string.Empty : $"título «{cleanTitle}», ";
        string seenPart = string.IsNullOrWhiteSpace(seen)
            ? "ninguno de los marcadores esperados"
            : $"se vio «{seen.Trim()}»";

        return $"{titlePart}sitio {HostOnly(url)}, {seenPart}";
    }

    /// <summary>S174: el título del diagnóstico queda corto, sin correos y sin rutas del usuario.</summary>
    private static string CleanSeenTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        string masked = OutlookSessionAccountRules.MaskEmails(title)
            .Replace("/", " ", StringComparison.Ordinal);

        // Un título con barras invertidas parece una ruta del usuario: no se escribe, se descarta entera.
        if (masked.Contains('\\', StringComparison.Ordinal))
        {
            return string.Empty;
        }

        masked = Regex.Replace(masked.Trim(), @"\s+", " ");

        return masked.Length <= 60 ? masked : masked[..59] + "…";
    }

    /// <summary>S174: sólo el dominio de la dirección; sin esquema, sin ruta, sin consulta ni fragmento.</summary>
    internal static string HostOnly(string? url)
    {
        string trimmed = (url ?? string.Empty).Trim();

        int cut = trimmed.IndexOfAny(['?', '#']);

        if (cut >= 0)
        {
            trimmed = trimmed[..cut];
        }

        // El esquema sale primero (https://…, edge://…), así que el dominio es lo que sigue hasta la barra.
        System.Text.RegularExpressions.Match scheme = System.Text.RegularExpressions.Regex.Match(
            trimmed,
            "^([a-zA-Z][a-zA-Z0-9+.\\-]*):\\/\\/");
        string prefix = scheme.Success ? scheme.Groups[1].Value + "://" : string.Empty;
        string body = scheme.Success ? trimmed[(scheme.Index + scheme.Length)..] : trimmed;

        int slash = body.IndexOf('/');
        string candidate = slash >= 0 ? body[..slash] : body;

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return "(sin dirección)";
        }

        return candidate.Contains('.', StringComparison.Ordinal) ? candidate : prefix + candidate;
    }

    /// <summary>Título de la página, tolerando el fallo de una ventana que se cierra o navega: cadena vacía.</summary>
    private async Task<string> SafeTitleAsync()
    {
        try
        {
            string? title = await RequirePage().TitleAsync().ConfigureAwait(false);

            return title ?? string.Empty;
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception)
            || exception is InvalidOperationException)
        {
            return string.Empty;
        }
    }
}
