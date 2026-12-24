using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// El ingreso con las credenciales guardadas y sus reintentos (§2.30 r3-r6): los intentos, la espera sin
/// tope del doble factor, el aviso y el cierre tras dos intentos fallidos. Vive aparte de
/// <c>OutlookSessionService.cs</c> para respetar el límite de líneas de S2, como el resto de las parciales
/// del motor. S174 (spec 0.67): cuando la pantalla queda sin reconocer, el diagnóstico de lo que se vio
/// acompaña al motivo del fallo (<c>AppendScreenSeen</c>, en la parcial principal). S179 (spec 0.72):
/// vive acá también la aceptación de una sesión activa por la lectura de la página y el diagnóstico de la
/// pantalla tras el descarte, por el mismo límite de S2.
/// </summary>
public sealed partial class OutlookSessionService
{
    /// <summary>
    /// S175 (spec 0.68): cuando después del descarte la ventana sigue con una sesión abierta —no quedó una
    /// pantalla de ingreso—, la bitácora dice qué se vio, en el mismo formato corto y seguro del diagnóstico
    /// de S174 (título enmascarado, sólo el dominio y el primer control reconocible, o «ninguno de los
    /// marcadores esperados»), y ese texto acompaña al motivo que llega al mini-log de la tarjeta.
    /// </summary>
    private void LogDiscardScreen(IOutlookBrowser browser)
    {
        if (browser is IOutlookScreenDiagnostics { LastScreen: { } screen })
        {
            _screenSeen = PlaywrightOutlookBrowser.DescribeSeenScreen(
                screen.Title,
                screen.Url,
                screen.Labels.Count > 0 ? screen.Labels[0] : null);

            _logger.LogWarning(
                "Pantalla de Outlook tras el descarte: título «{Titulo:l}», dirección {Direccion:l} (estado {Estado:l}); se vio {Visto:l}.",
                OutlookSessionAccountRules.MaskEmails(screen.Title),
                screen.Url,
                screen.StateLabel,
                _screenSeen);
        }
    }

    /// <summary>
    /// S179 (spec 0.72): con la sesión activa y la cuenta registrada sin avalarla —no hay registro, o es
    /// distinta de la configurada—, la aplicación consulta los correos con forma de cuenta que la página de
    /// Outlook muestra (marcadores del control de cuenta y barrido del contenido, mejor esfuerzo) y acepta
    /// la sesión sin descartar cuando la página muestra la cuenta configurada: registra la cuenta, marca la
    /// sesión ACTIVA y devuelve el resultado activo de siempre, con el aviso
    /// <see cref="SessionAlreadyActiveWithConfiguredAccountNotice"/> en la bitácora. Si la página muestra
    /// una sola cuenta distinta —sesión ajena—, deja la nota enmascarada en la bitácora y devuelve nulo para
    /// que siga el camino prudente de siempre (descarte y reingreso); lo mismo cuando no se pudo leer nada
    /// o hay varias cuentas y ninguna es la configurada. La bitácora nunca escribe un correo completo.
    /// </summary>
    private async Task<OutlookSessionResult?> AcceptSessionShownForAccountAsync(
        IOutlookBrowser browser,
        string account,
        CancellationToken cancellationToken)
    {
        if (browser is not IOutlookSessionPageAccountReader reader)
        {
            return null;
        }

        IReadOnlyList<string> found = await reader
            .ReadSessionAccountEmailsAsync(cancellationToken)
            .ConfigureAwait(false);

        List<string> distinct = found
            .Where(value => OutlookSessionAccountRules.Knows(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinct.Any(value => OutlookSessionAccountRules.Matches(value, account)))
        {
            await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("{Aviso:l}", SessionAlreadyActiveWithConfiguredAccountNotice);

            return await ActivateAsync(browser, 0, "La sesión de Outlook ya estaba activa.", cancellationToken)
                .ConfigureAwait(false);
        }

        if (distinct.Count == 1)
        {
            // La página muestra una sola cuenta y no es la configurada: sesión ajena — camino de siempre.
            _logger.LogInformation(
                "Sesión de Outlook: la lectura de la página muestra una cuenta distinta de la configurada "
                + "(enmascarada como usuario@dominio); la sesión no se acepta.");
        }

        return null;
    }
    private async Task<OutlookSessionResult> WaitVisibleTwoFactorAfterSignInAsync(
        IOutlookBrowser browser,
        string account,
        string password,
        int failedAttempts,
        CancellationToken cancellationToken)
    {
        if (await WaitForTwoFactorAsync(browser, cancellationToken).ConfigureAwait(false))
        {
            await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
            return await ActivateAsync(
                    browser, failedAttempts, "La sesión de Outlook quedó activa después de la verificación en dos pasos.",
                    cancellationToken)
                .ConfigureAwait(false);
        }
        _logger.LogWarning(
            "Ingreso a Outlook: intento {Intento} de {Total} fallido — la verificación en dos pasos " +
            "terminó sin una sesión activa.",
            failedAttempts + 1, MaxSignInAttempts);
        return await SignInAsync(browser, account, password, failedAttempts + 1, visible: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<OutlookSessionResult> SignInAsync(
        IOutlookBrowser browser,
        string account,
        string password,
        int failedAttempts,
        bool visible,
        CancellationToken cancellationToken)
    {
        while (failedAttempts < MaxSignInAttempts)
        {
            int attempt = failedAttempts + 1;
            OutlookSignInOutcome outcome = await SignInAttemptAsync(browser, account, password, attempt, cancellationToken)
                .ConfigureAwait(false);
            if (outcome == OutlookSignInOutcome.SignedIn)
            {
                LogSignedIn(attempt);
                await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
                return await ActivateAsync(browser, failedAttempts, "La sesión de Outlook quedó activa.", cancellationToken)
                    .ConfigureAwait(false);
            }
            if (outcome == OutlookSignInOutcome.TwoFactorRequired)
            {
                if (!visible)
                {
                    return VerificationRequired();
                }
                if (await WaitForTwoFactorAsync(browser, cancellationToken).ConfigureAwait(false))
                {
                    await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
                    return await ActivateAsync(
                            browser, failedAttempts, "La sesión de Outlook quedó activa después de la verificación en dos pasos.",
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                _logger.LogWarning(
                    "Ingreso a Outlook: intento {Intento} de {Total} fallido — la verificación en dos pasos " +
                    "terminó sin una sesión activa.",
                    attempt, MaxSignInAttempts);
                failedAttempts++;
                continue;
            }
            LogRejectedAttempt(browser, attempt);
            failedAttempts++;
        }
        return await FailTwoAttemptsAsync(browser, failedAttempts, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OutlookSignInOutcome> SignInAttemptAsync(
        IOutlookBrowser browser,
        string account,
        string password,
        int attempt,
        CancellationToken cancellationToken)
    {
        Publish(OutlookSessionPhase.SigningIn, $"Ingresando a Outlook: intento {attempt} de {MaxSignInAttempts}.");
        _logger.LogInformation("Ingreso a Outlook: intento {Intento} de {Total}.", attempt, MaxSignInAttempts);
        return await browser.SignInAsync(account, password, cancellationToken).ConfigureAwait(false);
    }

    private void LogSignedIn(int attempt) =>
        _logger.LogInformation(
            "Ingreso a Outlook: intento {Intento} de {Total} con resultado correcto; la sesión quedó activa.", attempt, MaxSignInAttempts);

    private void LogRejectedAttempt(IOutlookBrowser browser, int attempt)
    {
        _logger.LogWarning(
            "Ingreso a Outlook: intento {Intento} de {Total} fallido — Outlook no aceptó las credenciales y " +
            "no quedó una sesión activa.",
            attempt, MaxSignInAttempts);
        LogUnrecognizedScreen(browser, $"intento {attempt} sin sesión activa");
    }

    private OutlookSessionResult VerificationRequired()
    {
        _logger.LogWarning(
            "Ingreso a Outlook: la comprobación en segundo plano encontró verificación en dos pasos; " +
            "no se abre la ventana ni se espera.");
        Publish(OutlookSessionPhase.Unavailable, VerificationRequiredMessage);
        return new OutlookSessionResult(OutlookSessionOutcome.VerificationRequired, 0, VerificationRequiredMessage);
    }

    private static async Task ReopenVisibleAsync(IOutlookBrowser browser, CancellationToken cancellationToken)
    {
        await browser.DisposeAsync().ConfigureAwait(false);
        await browser.OpenAsync(cancellationToken, headless: false).ConfigureAwait(false);
    }

    private async Task<OutlookSessionResult> FailTwoAttemptsAsync(
        IOutlookBrowser browser,
        int failedAttempts,
        CancellationToken cancellationToken)
    {
        LogUnrecognizedScreen(browser, "dos intentos fallidos");
        await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);
        _logger.LogWarning(
            "Ingreso a Outlook: dos intentos fallidos; la sesión queda Caducada y el envío de correos se detiene.");
        return new OutlookSessionResult(OutlookSessionOutcome.Failed, failedAttempts, AppendScreenSeen(FailedMessage));
    }

    private async Task<bool> WaitForTwoFactorAsync(IOutlookBrowser browser, CancellationToken cancellationToken)
    {
        _logger.LogWarning(
            "{Aviso:l}. La corrida espera sin tope de tiempo hasta que se complete o se cancele.",
            TwoFactorNotice);
        Publish(OutlookSessionPhase.TwoFactorPending, TwoFactorNotice);
        bool active = await browser.WaitForSessionAsync(cancellationToken).ConfigureAwait(false);
        if (active)
        {
            _logger.LogInformation(
                "Verificación en dos pasos completada por el analista: la sesión de Outlook quedó activa.");
            return true;
        }
        _logger.LogWarning("La verificación en dos pasos terminó sin una sesión activa en Outlook.");
        LogUnrecognizedScreen(browser, "la verificación en dos pasos terminó sin sesión activa");
        return false;
    }
}
