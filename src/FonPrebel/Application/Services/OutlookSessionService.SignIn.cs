using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// El camino manual de S180 (spec 0.73) y los avisos que lo acompañan. Vive aparte de
/// <c>OutlookSessionService.cs</c> para respetar el límite de líneas de S2, como el resto de las parciales
/// del motor. Acá vive también la aceptación de una sesión activa por la lectura de la página (S179) y el
/// resultado de la validación en segundo plano (S174).
/// </summary>
public sealed partial class OutlookSessionService
{
    /// <summary>
    /// S179 (spec 0.72) con la identidad oficial de S180 (spec 0.73): con la sesión activa y la cuenta
    /// registrada sin avalarla —no hay registro, o es distinta de la configurada—, la aplicación lee la
    /// identidad de la sesión en el elemento dedicado del menú de la cuenta
    /// (<c>#mectrl_currentAccount_secondary</c>) y acepta la sesión sin abrir ventana cuando muestra la
    /// cuenta configurada: registra la cuenta, marca la sesión ACTIVA y devuelve el resultado activo de
    /// siempre, con el aviso <see cref="SessionAlreadyActiveWithConfiguredAccountNotice"/> en la bitácora.
    /// Si el menú muestra una cuenta distinta —sesión ajena—, deja la nota enmascarada en la bitácora y
    /// devuelve nulo para que siga el camino manual de S180; lo mismo cuando no se pudo leer. La bitácora
    /// nunca escribe un correo ajeno completo.
    /// </summary>
    private async Task<OutlookSessionResult?> AcceptSessionShownForAccountAsync(
        IOutlookBrowser browser,
        string account,
        CancellationToken cancellationToken)
    {
        // S181: primero el nombre visible del buzón (el título): barato e instantáneo. Si trae un nombre
        // que no corresponde a la cuenta configurada, es otra cuenta: no se sondea el menú.
        string? display = await ReadDisplayNameAsync(browser, cancellationToken).ConfigureAwait(false);

        if (OutlookSessionAccountRules.MatchesDisplayName(display, account))
        {
            await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation(
                "Sesión de Outlook: el nombre del buzón corresponde a la cuenta configurada; se registra la cuenta de la sesión.");

            return await ActivateAsync(browser, 0, "La sesión de Outlook ya estaba activa.", cancellationToken)
                .ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(display))
        {
            _logger.LogInformation(
                "Sesión de Outlook: el nombre del buzón no corresponde a la cuenta configurada (enmascarado como {Nombre:l}); la sesión no se acepta sola.",
                OutlookSessionAccountRules.MaskEmails(display));

            return null;
        }

        if (browser is not IOutlookSessionAccountIdentityReader reader)
        {
            return null;
        }

        string? identity = await reader
            .ReadSignedInAccountIdentityAsync(cancellationToken)
            .ConfigureAwait(false);

        if (OutlookSessionAccountRules.Matches(identity, account))
        {
            await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("{Aviso:l}", SessionAlreadyActiveWithConfiguredAccountNotice);

            return await ActivateAsync(browser, 0, "La sesión de Outlook ya estaba activa.", cancellationToken)
                .ConfigureAwait(false);
        }

        if (OutlookSessionAccountRules.IsForeign(identity, account))
        {
            // El menú de la cuenta muestra una sola cuenta y no es la configurada: sesión ajena — camino manual.
            _logger.LogInformation(
                "Sesión de Outlook: la lectura del menú de la cuenta muestra una cuenta distinta de la configurada "
                + "(enmascarada como {Identidad:l}); la sesión no se acepta sola.",
                OutlookSessionAccountRules.MaskEmails(identity));
        }

        return null;
    }

    /// <summary>
    /// S180 (spec 0.73): el camino manual. La aplicación deja la ventana de Edge <b>visible</b> en Outlook,
    /// publica el aviso del ingreso manual y <b>espera sin tope de tiempo</b>, sondeando la ventana cada
    /// ~2 segundos. Cuando la página ya es el buzón (gate <c>SessionActive</c> tras el asentamiento de S175),
    /// pregunta al analista «¿Ya iniciaste sesión con …?» con Sí/No: <b>Sí</b> ⇒ registra la cuenta
    /// configurada, marca la sesión ACTIVA y cierra el navegador (el perfil conserva la sesión); <b>No</b> ⇒
    /// sigue esperando y vuelve a preguntar pasado el intervalo. Mientras la página sea de ingreso, doble
    /// factor o selección de cuenta no se pregunta nada. La aplicación no lee el correo de la página para
    /// decidir dentro de la espera: nada del contenido acepta nada. Si la ventana se cierra antes de entrar,
    /// falla con el motivo claro, sin bucle ni reintento. La cancelación cierra el navegador y propaga.
    /// </summary>
    private async Task<OutlookSessionResult> WaitVisibleForManualSignInAsync(
        IOutlookBrowser browser,
        string account,
        CancellationToken cancellationToken)
    {
        if (browser is not IOutlookManualSignInMonitor monitor)
        {
            throw new InvalidOperationException(
                "El navegador de Outlook no permite esperar el ingreso manual en una ventana visible.");
        }

        // La ventana visible la abre y la usa el analista; el motor sólo avisa, espera y pregunta. El camino
        // de recuperación del primer arranque (S169) ya dejó la ventana visible: no se abre otra.
        if (!_recoveredFromFirstRun)
        {
            await ReopenVisibleAsync(browser, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogWarning("{Aviso:l}", ManualSignInWaitNotice);
        Publish(OutlookSessionPhase.SigningIn, ManualSignInWaitNotice);

        bool askedForMailbox = false;
        DateTimeOffset nextQuestionAt = DateTimeOffset.MinValue;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await monitor.IsWindowOpenAsync(cancellationToken).ConfigureAwait(false))
            {
                _logger.LogWarning("Sesión de Outlook: {Motivo:l}", WindowClosedBeforeSignInMessage);
                await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);

                return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, WindowClosedBeforeSignInMessage);
            }

            OutlookBrowserGate gate = await browser.InspectAsync(cancellationToken).ConfigureAwait(false);
            bool mailboxNow = gate == OutlookBrowserGate.SessionActive;

            if (!mailboxNow)
            {
                // Fuera del buzón (ingreso, 2FA, selección de cuenta) la pregunta vuelve a habilitarse.
                askedForMailbox = false;
            }

            IConfirmationDialog? dialog = _confirmationDialog;

            // S180: la pregunta se hace UNA vez por buzón: un «No» no la repite; con ella se sigue esperando.
            // Tras el «Sí» la aplicación valida leyendo la identidad oficial del menú de la cuenta; si no
            // coincide o no se pudo leer, avisa y se detiene —no se queda preguntando en bucle.
            if (mailboxNow && !askedForMailbox && dialog is not null && DateTimeOffset.UtcNow >= nextQuestionAt)
            {
                askedForMailbox = true;
                bool confirmed = dialog.Confirm(
                    ManualSignInDialogTitle,
                    $"{ManualSignInQuestionPrefix} {account}?",
                    ManualSignInYesLabel,
                    ManualSignInNoLabel);

                if (confirmed)
                {
                    // S181: primero el nombre visible del buzón (el título): barato e instantáneo. Si
                    // corresponde a la cuenta configurada se registra; si trae otro nombre, es otra cuenta
                    // y se avisa; sólo si no trae nombre se prueba la identidad del menú/cookies.
                    string? display = await ReadDisplayNameAsync(browser, cancellationToken).ConfigureAwait(false);

                    if (OutlookSessionAccountRules.MatchesDisplayName(display, account))
                    {
                        _logger.LogInformation(
                            "Sesión de Outlook: el analista confirmó el ingreso y el nombre del buzón corresponde a la cuenta configurada; se registra la cuenta y la sesión queda activa.");
                        await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);

                        return await ActivateAsync(
                                browser, 0, "La sesión de Outlook quedó activa.", cancellationToken)
                            .ConfigureAwait(false);
                    }

                    if (!string.IsNullOrWhiteSpace(display))
                    {
                        string otherReason = $"La sesión abierta es de otra cuenta; pulsa «Iniciar sesión de nuevo» cuando estés dentro de {account}.";
                        _logger.LogWarning(
                            "Sesión de Outlook: {Motivo:l} El nombre del buzón no corresponde a la cuenta configurada (enmascarado como {Nombre:l}).",
                            otherReason,
                            OutlookSessionAccountRules.MaskEmails(display));
                        await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);
                        Publish(OutlookSessionPhase.Unavailable, otherReason);

                        return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, otherReason);
                    }

                    string? identity = browser is IOutlookSessionAccountIdentityReader reader
                        ? await reader.ReadSignedInAccountIdentityAsync(cancellationToken).ConfigureAwait(false)
                        : null;

                    if (OutlookSessionAccountRules.Matches(identity, account))
                    {
                        _logger.LogInformation(
                            "Sesión de Outlook: el analista confirmó el ingreso y la lectura del menú de la cuenta lo avala; se registra la cuenta y la sesión queda activa.");
                        await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);

                        return await ActivateAsync(
                                browser, 0, "La sesión de Outlook quedó activa.", cancellationToken)
                            .ConfigureAwait(false);
                    }

                    if (OutlookSessionAccountRules.IsForeign(identity, account))
                    {
                        string otherIdentity = $"La sesión abierta es de otra cuenta; pulsa «Iniciar sesión de nuevo» cuando estés dentro de {account}.";
                        _logger.LogWarning(
                            "Sesión de Outlook: {Motivo:l} La lectura del menú de la cuenta da una cuenta distinta (enmascarada como {Identidad:l}).",
                            otherIdentity,
                            OutlookSessionAccountRules.MaskEmails(identity));
                        await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);
                        Publish(OutlookSessionPhase.Unavailable, otherIdentity);

                        return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, otherIdentity);
                    }

                    string pendingReason = $"No se pudo comprobar la cuenta de la sesión; asegúrate de estar dentro del buzón de {account} y vuelve a pulsar «Sí».";
                    _logger.LogWarning("Sesión de Outlook: {Motivo:l}", pendingReason);
                    Publish(OutlookSessionPhase.SigningIn, pendingReason);
                    askedForMailbox = false;
                    nextQuestionAt = DateTimeOffset.UtcNow.Add(TimeSpan.FromSeconds(8));
                }
            }

            await Task.Delay(ManualSignInPollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private OutlookSessionResult VerificationRequired()
    {
        _logger.LogWarning(
            "Ingreso a Outlook: la comprobación en segundo plano encontró un estado que necesita intervención; "
            + "no se abre la ventana ni se espera.");
        Publish(OutlookSessionPhase.Unavailable, VerificationRequiredMessage);
        return new OutlookSessionResult(OutlookSessionOutcome.VerificationRequired, 0, VerificationRequiredMessage);
    }

    /// <summary>S181: nombre visible del buzón (la parte central del título de Outlook), si el navegador lo sabe leer.</summary>
    private static async Task<string?> ReadDisplayNameAsync(IOutlookBrowser browser, CancellationToken cancellationToken) =>
        browser is IOutlookSessionDisplayNameReader reader
            ? await reader.ReadSessionDisplayNameAsync(cancellationToken).ConfigureAwait(false)
            : null;

    private static async Task ReopenVisibleAsync(IOutlookBrowser browser, CancellationToken cancellationToken)
    {
        await browser.DisposeAsync().ConfigureAwait(false);
        await browser.OpenAsync(cancellationToken, headless: false).ConfigureAwait(false);
    }
}
