using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// El ingreso con las credenciales guardadas y sus reintentos (§2.30 r3-r6): los intentos, la espera sin
/// tope del doble factor, el aviso y el cierre tras dos intentos fallidos. Vive aparte de
/// <c>OutlookSessionService.cs</c> para respetar el límite de líneas de S2, como el resto de las parciales
/// del motor. S174 (spec 0.67): cuando la pantalla queda sin reconocer, el diagnóstico de lo que se vio
/// acompaña al motivo del fallo (<c>AppendScreenSeen</c>, en la parcial principal).
/// </summary>
public sealed partial class OutlookSessionService
{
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
