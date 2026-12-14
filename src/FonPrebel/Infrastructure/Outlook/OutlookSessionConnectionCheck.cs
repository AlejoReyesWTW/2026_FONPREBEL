using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31, S67): comprobación del correo con el estado de la sesión de Outlook que
/// la base local ya guarda. <b>No abre Edge</b>: la sonda de conexiones corre sola cada dos minutos y abrir una
/// ventana del navegador para eso molestaría al analista en medio de su trabajo.
/// </summary>
/// <remarks>
/// El estado de la sesión lo anota el motor de la trampilla (<see cref="OutlookSessionService"/>) cada vez que
/// comprueba la sesión (§2.30 r5). Lo que la sonda dice es la verdad guardada: sin correo activo es
/// «sin configurar»; con la sesión <see cref="EmailSessionState.ACTIVA"/> el correo responde; con la sesión
/// <see cref="EmailSessionState.CADUCADA"/> falla con el motivo «sesión de Outlook caducada»; y si todavía no se
/// comprobó, sigue desconocido en vez de afirmar que funciona.
/// </remarks>
public sealed class OutlookSessionConnectionCheck : IEmailConnectionCheck
{
    /// <summary>Motivo cuando no hay un correo activo configurado.</summary>
    public const string NotConfiguredReason = "sin configurar";

    /// <summary>Motivo cuando la última comprobación dejó la sesión de Outlook caducada.</summary>
    public const string SessionExpiredReason = "sesión de Outlook caducada";

    /// <summary>Motivo cuando la sesión de Outlook todavía no se ha comprobado.</summary>
    public const string UncheckedReason = "sesión sin comprobar";

    private const string TargetKey = "email";

    private const string TargetName = "Correo";

    /// <inheritdoc />
    public Task<ConnectionProbeResult> CheckAsync(
        EmailSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset attemptedAt = DateTimeOffset.UtcNow;

        if (string.IsNullOrWhiteSpace(settings.Account))
        {
            return Task.FromResult(ConnectionProbeResult.Unchecked(
                TargetKey,
                TargetName,
                attemptedAt,
                NotConfiguredReason,
                "Sin comprobar: sin configurar. Falta el correo activo en Configuración."));
        }

        if (settings.SessionState is not { } state)
        {
            return Task.FromResult(ConnectionProbeResult.Unchecked(
                TargetKey,
                TargetName,
                attemptedAt,
                UncheckedReason,
                "Sin comprobar: la sesión de Outlook todavía no se ha comprobado. " +
                "Se comprueba al enviar correos."));
        }

        // El estado ya está en la base: no hay red que medir. La sonda del correo reestima su propio tiempo con
        // este resultado, así que aquí se informa cero.
        const long durationMilliseconds = 0;

        if (state == EmailSessionState.ACTIVA)
        {
            return Task.FromResult(ConnectionProbeResult.Online(
                TargetKey,
                TargetName,
                attemptedAt,
                durationMilliseconds,
                $"Responde: la sesión de Outlook está activa (comprobada {When(settings)})."));
        }

        return Task.FromResult(ConnectionProbeResult.Offline(
            TargetKey,
            TargetName,
            attemptedAt,
            durationMilliseconds,
            SessionExpiredReason,
            $"No responde: sesión de Outlook caducada (comprobada {When(settings)}). " +
            "Hay que ingresar de nuevo al enviar correos."));
    }

    /// <summary>Hora legible de la comprobación guardada, en la hora local del equipo.</summary>
    private static string When(EmailSettings settings)
    {
        if (settings.SessionCheckedAtUtc is not DateTime checkedAtUtc)
        {
            return "sin hora";
        }

        return checkedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
    }
}
