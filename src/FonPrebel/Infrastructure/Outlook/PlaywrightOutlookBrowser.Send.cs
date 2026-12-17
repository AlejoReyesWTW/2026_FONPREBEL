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
    private readonly TimeSpan _sendStepTimeout = StepTimeout;
    private readonly TimeSpan _sendPollInterval = PollInterval;

    // Pantalla de ingreso: la misma que usa el motor de sesión (T12), incluida la «Selección de la cuenta»
    // de Microsoft, que también significa que no hay sesión (T21, §2.30 r16).
    private static readonly string[] LoginMarkers =
    [
        .. AccountFields,
        .. PasswordFields,
        .. OutlookAccountChooser.PageSelectors,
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

        bool composerOpened = false;

        try
        {
            if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
            {
                return OutlookSendResult.SessionExpired();
            }

            // La bandeja puede tardar en pintar la cinta: se espera el botón de redactar antes de rendirse.
            // Sin esta espera, con la bandeja apenas apareciendo, el primer clic fallaba y se repetía el
            // mismo fallo en todos los destinatarios de la tanda.
            if (!await WaitVisibleAsync(OutlookComposerSelectors.NewMessageButtons, cancellationToken).ConfigureAwait(false)
                || !await ClickFirstVisibleAsync(OutlookComposerSelectors.NewMessageButtons).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el botón «Nuevo mensaje» en Outlook web.",
                        composerOpened: false,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            composerOpened = true;

            if (!await WaitVisibleAsync(OutlookComposerSelectors.SubjectFields, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "Outlook no abrió el compositor del correo.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!await FillFirstVisibleAsync(OutlookComposerSelectors.ToFields, message.To).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el campo «Para» del correo.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // Se confirma el destinatario para que Outlook lo resuelva antes de seguir.
            await ActOnFirstVisibleAsync(OutlookComposerSelectors.ToFields, locator => locator.PressAsync("Enter")).ConfigureAwait(false);

            // §2.30 r17: con copia configurada se abre y se llena el campo Cc; sin copia no se toca.
            if (message.Cc.Count > 0 && !await AddCcAsync(message, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(message, EmailSendText.CcFailureReason, composerOpened, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!await FillFirstVisibleAsync(OutlookComposerSelectors.SubjectFields, message.Subject).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el campo «Asunto» del correo.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!await FillFirstVisibleAsync(OutlookComposerSelectors.BodyFields, message.Body).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el cuerpo del correo.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!await AttachFileAsync(message.AttachmentPath, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el campo para adjuntar el PDF en Outlook.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!await ClickFirstVisibleAsync(OutlookComposerSelectors.SendButtons).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el botón «Enviar» de Outlook.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            OutlookSendResult closed = await WaitForComposerClosedAsync(cancellationToken).ConfigureAwait(false);

            return closed.Outcome == OutlookSendOutcome.Failed
                ? await FailSendAsync(
                        message,
                        closed.FailureReason ?? "Outlook no cerró el compositor: no se pudo confirmar el envío.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false)
                : closed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PlaywrightException)
        {
            // B3: el motivo que sale de aquí va a la pantalla, a la base y a la bitácora de errores, así que nunca
            // arrastra el texto de la excepción de Playwright ni lo tecleado en el compositor (§2.29 r3).
            return await FailSendAsync(message, EmailSendText.SendFailureReason, composerOpened, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// §2.30 r8, r11, r17 y S90: si el fallo no es de sesión, deja el diagnóstico en errores.log y descarta el
    /// compositor abierto antes de devolver el motivo original.
    /// </summary>
    private async Task<OutlookSendResult> FailSendAsync(
        OutlookEmailMessage message,
        string reason,
        bool composerOpened,
        CancellationToken cancellationToken)
    {
        if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
        {
            return OutlookSendResult.SessionExpired();
        }

        await LogSendDiagnosticAsync(reason, message).ConfigureAwait(false);

        if (composerOpened)
        {
            await DiscardComposerAsync().ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        return OutlookSendResult.Failed(reason);
    }

    /// <summary>Espera a que uno de los selectores esté visible, o a que venza el plazo del paso.</summary>
    private async Task<bool> WaitVisibleAsync(string[] selectors, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(selectors).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// §2.30 r17: abre el campo Cc con su botón si hace falta y escribe las direcciones separadas por
    /// <c>;</c>. Devuelve falso si el botón no se puede pulsar o el campo no se puede llenar.
    /// </summary>
    private async Task<bool> AddCcAsync(OutlookEmailMessage message, CancellationToken cancellationToken)
    {
        if (!await AnyVisibleAsync(OutlookComposerSelectors.CcFields).ConfigureAwait(false))
        {
            if (!await ClickFirstVisibleAsync(OutlookComposerSelectors.CcButtons).ConfigureAwait(false)
                || !await WaitVisibleAsync(OutlookComposerSelectors.CcFields, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        if (!await FillFirstVisibleAsync(OutlookComposerSelectors.CcFields, string.Join("; ", message.Cc)).ConfigureAwait(false))
        {
            return false;
        }

        await ActOnFirstVisibleAsync(OutlookComposerSelectors.CcFields, locator => locator.PressAsync("Enter")).ConfigureAwait(false);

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

            ILocator inputs = page.Locator(OutlookComposerSelectors.FileInputSelector);

            if (await inputs.CountAsync().ConfigureAwait(false) > 0)
            {
                await inputs.First.SetInputFilesAsync(attachmentPath).ConfigureAwait(false);

                return true;
            }

            if (attempt == 1)
            {
                await ClickFirstVisibleAsync(OutlookComposerSelectors.AttachButtons).ConfigureAwait(false);
                await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        return false;
    }

    /// <summary>§2.30 r7: espera a que el compositor se cierre; sólo ahí se da el correo por enviado.</summary>
    private async Task<OutlookSendResult> WaitForComposerClosedAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
            {
                return OutlookSendResult.SessionExpired();
            }

            if (!await AnyVisibleAsync(OutlookComposerSelectors.SubjectFields).ConfigureAwait(false))
            {
                return OutlookSendResult.Sent;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return OutlookSendResult.Failed("Outlook no cerró el compositor: no se pudo confirmar el envío.");
    }
}
