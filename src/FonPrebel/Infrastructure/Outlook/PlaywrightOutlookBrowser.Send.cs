using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r7-r12 (spec 0.31, S67): el envío de un correo individual por Outlook web. Vive aparte de
/// <c>PlaywrightOutlookBrowser.cs</c> para respetar el límite de líneas de S2.
/// </summary>
/// <remarks>
/// <para>
/// <b>Los selectores de este archivo son los candidatos tolerantes a español e inglés de Outlook web y quedan
/// pendientes de confirmar en la primera corrida real</b>: Outlook cambia sus atributos con el idioma y con el
/// flujo de Microsoft, así que cada paso prueba varios candidatos en orden y el primero visible es el que usa.
/// </para>
/// <para>
/// El correo se arma con el destinatario, el asunto, el cuerpo y el PDF adjunto
/// (<see cref="OutlookEmailMessage.AttachmentPath"/>, que sale de <c>BatchRecipient.PdfPath</c>). Después de
/// pulsar «Enviar» se espera a que el compositor se cierre: sólo entonces se devuelve «enviado». Si aparece la
/// pantalla de ingreso se devuelve <see cref="OutlookSendOutcome.SessionExpired"/>; si un paso no se encuentra,
/// <see cref="OutlookSendOutcome.Failed"/> con su motivo, sin secretos ni contenido del correo.
/// </para>
/// </remarks>
public sealed partial class PlaywrightOutlookBrowser
{
    // Pantalla de ingreso: la misma que usa el motor de sesión (T12), incluida la «Selección de la cuenta»
    // de Microsoft, que también significa que no hay sesión (T21, §2.30 r16).
    private static readonly string[] LoginMarkers =
    [
        .. AccountFields,
        .. PasswordFields,
        .. OutlookAccountChooser.PageSelectors,
    ];

    // Botón de nuevo mensaje: «New email» (Outlook en inglés, el de la captura), «Nuevo correo
    // electrónico» y los demás nombres de siempre en inglés y en español. Es un array para admitir
    // cualquiera de las variantes de la página real.
    private static readonly string[] NewMessageButtons =
    [
        "[data-automationid=\"newMessageButton\"]",
        "[data-automationid=\"NewMessageButton\"]",
        "[aria-label=\"New email\"]",
        "[aria-label=\"New message\"]",
        "[aria-label=\"New mail\"]",
        "[aria-label=\"Nuevo correo electrónico\"]",
        "[aria-label=\"Nuevo correo\"]",
        "[aria-label=\"Nuevo mensaje\"]",
        "[aria-label=\"Redactar\"]",
        "[aria-label=\"Compose\"]",
        "[role=\"button\"][aria-label=\"New email\"]",
        "[role=\"button\"][aria-label=\"Nuevo correo\"]",
        "button:has-text(\"New email\")",
        "button:has-text(\"New message\")",
        "button:has-text(\"Nuevo mensaje\")",
        "button:has-text(\"Nuevo correo\")",
        "button:has-text(\"Redactar\")",
    ];

    // Campo «Para» / «To»: en Outlook web es un cuadro editable dentro del compositor.
    private static readonly string[] ToFields =
    [
        "input[aria-label=\"Para\"]",
        "input[aria-label=\"To\"]",
        "input[placeholder=\"Para\"]",
        "input[placeholder=\"To\"]",
        "[role=\"textbox\"][aria-label=\"To\"]",
        "[role=\"textbox\"][aria-label=\"Para\"]",
        "[role=\"combobox\"][aria-label=\"To\"]",
        "[contenteditable=\"true\"][aria-label=\"To\"]",
        "[contenteditable=\"true\"][aria-label=\"Para\"]",
        "[aria-label=\"Para\"] [contenteditable=\"true\"]",
        "[aria-label=\"To\"] [contenteditable=\"true\"]",
        "[data-automationid=\"toField\"] input",
        "[data-automationid=\"toField\"] [contenteditable=\"true\"]",
    ];

    // Botón que muestra el campo Cc en el compositor: «Cc», «Copia» o «Mostrar Cc» / «Show Cc».
    private static readonly string[] CcButtons =
    [
        "[data-automationid=\"ccButton\"]",
        "[data-automationid=\"showCcButton\"]",
        "button[aria-label=\"Cc\"]",
        "button[aria-label=\"Copia\"]",
        "button[aria-label=\"Mostrar Cc\"]",
        "button[aria-label=\"Mostrar copia\"]",
        "button[aria-label=\"Show Cc\"]",
        "[aria-label=\"Cc\"]",
        "[aria-label=\"Copia\"]",
        "button:has-text(\"Cc\")",
        "button:has-text(\"Copia\")",
    ];

    // Campo «Cc» / «Copia»: cuadro editable que aparece al abrir la copia en el compositor.
    private static readonly string[] CcFields =
    [
        "input[aria-label=\"Cc\"]",
        "input[aria-label=\"Copia\"]",
        "input[placeholder=\"Cc\"]",
        "input[placeholder=\"Copia\"]",
        "[role=\"textbox\"][aria-label=\"Cc\"]",
        "[role=\"textbox\"][aria-label=\"Copia\"]",
        "[role=\"combobox\"][aria-label=\"Cc\"]",
        "[contenteditable=\"true\"][aria-label=\"Cc\"]",
        "[contenteditable=\"true\"][aria-label=\"Copia\"]",
        "[data-automationid=\"ccField\"] input",
        "[data-automationid=\"ccField\"] [contenteditable=\"true\"]",
        "[data-automationid=\"ccInput\"]",
        "[aria-label=\"Cc\"] input",
        "[aria-label=\"Cc\"] [contenteditable=\"true\"]",
        "[aria-label=\"Copia\"] input",
        "[aria-label=\"Copia\"] [contenteditable=\"true\"]",
    ];

    // Campo «Asunto» / «Subject».
    private static readonly string[] SubjectFields =
    [
        "input[aria-label=\"Asunto\"]",
        "input[aria-label=\"Subject\"]",
        "input[placeholder=\"Asunto\"]",
        "input[placeholder=\"Subject\"]",
        "input[placeholder=\"Add a subject\"]",
        "input[placeholder=\"Agregar un asunto\"]",
        "[aria-label=\"Add a subject\"]",
        "[aria-label=\"Agregar un asunto\"]",
        "[data-automationid=\"subjectInput\"]",
    ];

    // Cuerpo del mensaje: el editor editable del compositor.
    private static readonly string[] BodyFields =
    [
        "[aria-label=\"Cuerpo del mensaje\"]",
        "[aria-label=\"Message body\"]",
        "[role=\"textbox\"][aria-label=\"Message body\"]",
        "[role=\"textbox\"][aria-label=\"Cuerpo del mensaje\"]",
        "[contenteditable=\"true\"][aria-label=\"Message body\"]",
        "[contenteditable=\"true\"][aria-label=\"Cuerpo del mensaje\"]",
        "[data-automationid=\"editor\"]",
        "[role=\"textbox\"][contenteditable=\"true\"]",
        "[contenteditable=\"true\"][role=\"textbox\"]",
    ];

    // Botón de adjuntar: se usa cuando el input de archivo no está todavía en la página.
    private static readonly string[] AttachButtons =
    [
        "button[aria-label=\"Adjuntar archivo\"]",
        "button[aria-label=\"Attach file\"]",
        "button[aria-label=\"Adjuntar archivos\"]",
        "button[aria-label=\"Attach\"]",
        "[title=\"Adjuntar archivo\"]",
        "[title=\"Attach file\"]",
    ];

    // Botón «Enviar» / «Send» del compositor.
    private static readonly string[] SendButtons =
    [
        "button[aria-label=\"Enviar\"]",
        "button[aria-label=\"Send\"]",
        "[role=\"button\"][aria-label=\"Send\"]",
        "[role=\"button\"][aria-label=\"Enviar\"]",
        "button:has-text(\"Enviar\")",
        "button:has-text(\"Send\")",
        "[data-automationid=\"splitButtonPrimaryButton\"]",
        "[data-automationid=\"sendButton\"]",
    ];

    /// <inheritdoc />
    public async Task<OutlookSendResult> SendEmailAsync(
        OutlookEmailMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(message.AttachmentPath))
        {
            return OutlookSendResult.Failed("El PDF adjunto del jubilado no está en su ruta.");
        }

        try
        {
            if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
            {
                return OutlookSendResult.SessionExpired();
            }

            // La bandeja puede tardar en pintar la cinta: se espera el botón de redactar antes de rendirse.
            // Sin esta espera, con la bandeja apenas apareciendo, el primer clic fallaba y se repetía el
            // mismo fallo en todos los destinatarios de la tanda.
            if (!await WaitVisibleAsync(NewMessageButtons, cancellationToken).ConfigureAwait(false)
                || !await ClickFirstVisibleAsync(NewMessageButtons).ConfigureAwait(false))
            {
                return await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false)
                    ? OutlookSendResult.SessionExpired()
                    : OutlookSendResult.Failed("No se encontró el botón «Nuevo mensaje» en Outlook web.");
            }

            if (!await WaitVisibleAsync(SubjectFields, cancellationToken).ConfigureAwait(false))
            {
                return await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false)
                    ? OutlookSendResult.SessionExpired()
                    : OutlookSendResult.Failed("Outlook no abrió el compositor del correo.");
            }

            if (!await FillFirstVisibleAsync(ToFields, message.To).ConfigureAwait(false))
            {
                return await LoginOrFailedAsync("No se encontró el campo «Para» del correo.").ConfigureAwait(false);
            }

            // Se confirma el destinatario para que Outlook lo resuelva antes de seguir.
            await ActOnFirstVisibleAsync(ToFields, locator => locator.PressAsync("Enter")).ConfigureAwait(false);

            // §2.30 r17: con copia configurada se abre y se llena el campo Cc; sin copia no se toca.
            if (message.Cc.Count > 0 && !await AddCcAsync(message, cancellationToken).ConfigureAwait(false))
            {
                return await LoginOrFailedAsync(EmailSendText.CcFailureReason).ConfigureAwait(false);
            }

            if (!await FillFirstVisibleAsync(SubjectFields, message.Subject).ConfigureAwait(false))
            {
                return await LoginOrFailedAsync("No se encontró el campo «Asunto» del correo.").ConfigureAwait(false);
            }

            if (!await FillFirstVisibleAsync(BodyFields, message.Body).ConfigureAwait(false))
            {
                return await LoginOrFailedAsync("No se encontró el cuerpo del correo.").ConfigureAwait(false);
            }

            if (!await AttachFileAsync(message.AttachmentPath, cancellationToken).ConfigureAwait(false))
            {
                return await LoginOrFailedAsync("No se encontró el campo para adjuntar el PDF en Outlook.").ConfigureAwait(false);
            }

            if (!await ClickFirstVisibleAsync(SendButtons).ConfigureAwait(false))
            {
                return await LoginOrFailedAsync("No se encontró el botón «Enviar» de Outlook.").ConfigureAwait(false);
            }

            return await WaitForComposerClosedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PlaywrightException)
        {
            if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
            {
                return OutlookSendResult.SessionExpired();
            }

            // B3: el motivo que sale de aquí va a la pantalla, a la base y a la bitácora de errores, así que nunca
            // arrastra el texto de la excepción de Playwright ni lo tecleado en el compositor (§2.29 r3).
            return OutlookSendResult.Failed(EmailSendText.SendFailureReason);
        }
    }

    /// <summary>Primero el ingreso (sesión vencida) y, si no es eso, el fracaso con el motivo del paso que faltó.</summary>
    private async Task<OutlookSendResult> LoginOrFailedAsync(string reason) =>
        await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false)
            ? OutlookSendResult.SessionExpired()
            : OutlookSendResult.Failed(reason);

    /// <summary>Espera a que uno de los selectores esté visible, o a que venza el plazo del paso.</summary>
    private async Task<bool> WaitVisibleAsync(string[] selectors, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(StepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(selectors).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// §2.30 r17: abre el campo Cc con su botón si hace falta y escribe las direcciones separadas por
    /// <c>;</c>. Devuelve falso si el botón no se puede pulsar o el campo no se puede llenar.
    /// </summary>
    private async Task<bool> AddCcAsync(OutlookEmailMessage message, CancellationToken cancellationToken)
    {
        if (!await AnyVisibleAsync(CcFields).ConfigureAwait(false))
        {
            if (!await ClickFirstVisibleAsync(CcButtons).ConfigureAwait(false)
                || !await WaitVisibleAsync(CcFields, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        if (!await FillFirstVisibleAsync(CcFields, string.Join("; ", message.Cc)).ConfigureAwait(false))
        {
            return false;
        }

        await ActOnFirstVisibleAsync(CcFields, locator => locator.PressAsync("Enter")).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// §2.30 r7 y r9: adjunta el PDF con <c>SetInputFilesAsync</c> sobre el input de archivo de Outlook. Si el
    /// input aún no está en la página, pulsa el botón de adjuntar y lo vuelve a buscar.
    /// </summary>
    private async Task<bool> AttachFileAsync(string attachmentPath, CancellationToken cancellationToken)
    {
        IPage page = RequirePage();

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ILocator inputs = page.Locator("input[type=\"file\"]");

            if (await inputs.CountAsync().ConfigureAwait(false) > 0)
            {
                await inputs.First.SetInputFilesAsync(attachmentPath).ConfigureAwait(false);

                return true;
            }

            if (attempt == 1)
            {
                await ClickFirstVisibleAsync(AttachButtons).ConfigureAwait(false);
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        return false;
    }

    /// <summary>§2.30 r7: espera a que el compositor se cierre; sólo ahí se da el correo por enviado.</summary>
    private async Task<OutlookSendResult> WaitForComposerClosedAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(StepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
            {
                return OutlookSendResult.SessionExpired();
            }

            if (!await AnyVisibleAsync(SubjectFields).ConfigureAwait(false))
            {
                return OutlookSendResult.Sent;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return OutlookSendResult.Failed("Outlook no cerró el compositor: no se pudo confirmar el envío.");
    }
}
