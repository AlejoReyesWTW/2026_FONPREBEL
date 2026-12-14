using System.Diagnostics;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Infrastructure.Email;

/// <summary>
/// §2.14 y §2.9.3 (spec 0.31): comprobación del correo. Lee el correo activo de
/// <c>EmailConfiguration</c>; sin cuenta activa informa <see cref="ConnectionProbeStatus.Unknown"/> con el
/// motivo "sin configurar".
/// </summary>
/// <remarks>
/// <para>
/// El envío por Edge y Outlook web lo construye T12 (§2.30). Mientras no exista la comprobación real del
/// ingreso, con una cuenta activa la sonda delega en <see cref="IEmailConnectionCheck"/> —que todavía no
/// tiene implementación— y por eso informa <see cref="ConnectionProbeStatus.Unknown"/> con el motivo
/// "protocolo de correo pendiente": no se puede afirmar que el correo funcione.
/// </para>
/// </remarks>
public sealed class EmailConnectionProbe : IConnectionProbe
{
    /// <summary>Clave estable del destino.</summary>
    public const string Key = "email";

    /// <summary>Nombre visible del destino.</summary>
    public const string DisplayName = "Correo";

    /// <summary>Motivo cuando no hay un correo activo configurado.</summary>
    public const string NotConfiguredReason = "sin configurar";

    /// <summary>Motivo cuando hay correo activo pero el ingreso por Edge y Outlook web está pendiente.</summary>
    public const string PendingProtocolReason = "protocolo de correo pendiente";

    /// <summary>Motivo cuando la configuración de correo no se pudo leer.</summary>
    public const string ConfigurationUnavailableReason = "no se pudo leer la configuración de correo";

    private readonly IEmailSettingsStore _settingsStore;
    private readonly IEmailConnectionCheck? _connectionCheck;

    /// <param name="settingsStore">Lectura del correo activo.</param>
    /// <param name="connectionCheck">
    /// Comprobación real del correo; nula mientras el ingreso por Edge y Outlook web esté pendiente (T12).
    /// </param>
    public EmailConnectionProbe(IEmailSettingsStore settingsStore, IEmailConnectionCheck? connectionCheck = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);

        _settingsStore = settingsStore;
        _connectionCheck = connectionCheck;
    }

    /// <inheritdoc />
    public string TargetKey => Key;

    /// <inheritdoc />
    public string TargetName => DisplayName;

    /// <inheritdoc />
    public async Task<ConnectionProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset attemptedAt = DateTimeOffset.UtcNow;

        ConfigurationReadResult<EmailSettings> read = await _settingsStore
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!read.Succeeded || read.Value is null)
        {
            return ConnectionProbeResult.Unchecked(
                TargetKey,
                TargetName,
                attemptedAt,
                ConfigurationUnavailableReason,
                $"Sin comprobar: no se pudo leer la configuración de correo ({read.Outcome}).");
        }

        EmailSettings settings = read.Value;

        if (string.IsNullOrWhiteSpace(settings.Account))
        {
            return ConnectionProbeResult.Unchecked(
                TargetKey,
                TargetName,
                attemptedAt,
                NotConfiguredReason,
                "Sin comprobar: sin configurar. Falta el correo activo en Configuración.");
        }

        if (_connectionCheck is null)
        {
            return ConnectionProbeResult.Unchecked(
                TargetKey,
                TargetName,
                attemptedAt,
                PendingProtocolReason,
                "Sin comprobar: el ingreso por Edge y Outlook web está pendiente (§2.30), " +
                "así que no se puede afirmar que el correo funcione.");
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        ConnectionProbeResult result = await _connectionCheck
            .CheckAsync(settings, cancellationToken)
            .ConfigureAwait(false);

        stopwatch.Stop();

        // El resultado de la comprobación se reestampa con este destino: el mini-log y el punto de estado
        // son del correo, no de la implementación concreta del mecanismo.
        return result with
        {
            TargetKey = TargetKey,
            TargetName = TargetName,
            AttemptedAtUtc = attemptedAt,
            DurationMilliseconds = result.DurationMilliseconds ?? (long)Math.Round(
                stopwatch.Elapsed.TotalMilliseconds,
                MidpointRounding.AwayFromZero),
        };
    }
}
