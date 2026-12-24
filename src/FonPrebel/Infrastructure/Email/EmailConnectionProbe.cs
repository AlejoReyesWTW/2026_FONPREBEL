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
/// Con una cuenta activa la sonda delega en <see cref="IEmailConnectionCheck"/>: desde la versión 0.31 el envío
/// usa Edge y Outlook web (§2.30) y la comprobación valida la sesión de Outlook de verdad a través del motor de
/// sesión (S69); mientras una tanda de envío tiene abierto el navegador, lee el estado que la base ya guarda.
/// </para>
/// <para>
/// La sonda nunca afirma verde por su cuenta: el estado lo decide la comprobación real, y sin comprobación
/// previa de la sesión el resultado sigue siendo <see cref="ConnectionProbeStatus.Unknown"/>.
/// </para>
/// </remarks>
public sealed class EmailConnectionProbe : IConnectionProbe, IEmailAccountProbe
{
    /// <summary>Clave estable del destino.</summary>
    public const string Key = "email";

    /// <summary>Nombre visible del destino.</summary>
    public const string DisplayName = "Correo";

    /// <summary>Motivo cuando no hay un correo activo configurado.</summary>
    public const string NotConfiguredReason = "sin configurar";

    /// <summary>Motivo cuando la configuración de correo no se pudo leer.</summary>
    public const string ConfigurationUnavailableReason = "no se pudo leer la configuración de correo";

    private readonly IEmailSettingsStore _settingsStore;
    private readonly IEmailConnectionCheck _connectionCheck;

    /// <param name="settingsStore">Lectura del correo activo.</param>
    /// <param name="connectionCheck">
    /// Comprobación del correo (<c>OutlookSessionConnectionCheck</c>): valida la sesión de Outlook de verdad
    /// por el motor de sesión y, con una tanda de envío en curso, lee el estado guardado en la base.
    /// </param>
    public EmailConnectionProbe(IEmailSettingsStore settingsStore, IEmailConnectionCheck connectionCheck)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(connectionCheck);

        _settingsStore = settingsStore;
        _connectionCheck = connectionCheck;
    }

    /// <inheritdoc />
    public string TargetKey => Key;

    /// <inheritdoc />
    public string TargetName => DisplayName;

    /// <summary>
    /// §2.14 (spec 0.33, S71): cuenta activa que el chequeo va a validar, para que la bitácora de ejecución
    /// la nombre también en la línea de arranque. Nula cuando no hay correo configurado: no se inventa una
    /// cuenta. Nunca devuelve la contraseña.
    /// </summary>
    public async Task<string?> ReadAccountAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationReadResult<EmailSettings> read = await _settingsStore
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!read.Succeeded || read.Value is null || string.IsNullOrWhiteSpace(read.Value.Account))
        {
            return null;
        }

        return read.Value.Account.Trim();
    }

    /// <inheritdoc />
    public Task<ConnectionProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
        ProbeAsync(automaticCheck: false, cancellationToken);

    /// <inheritdoc />
    public async Task<ConnectionProbeResult> ProbeAsync(
        bool automaticCheck,
        CancellationToken cancellationToken = default)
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

        Stopwatch stopwatch = Stopwatch.StartNew();
        ConnectionProbeResult result = await _connectionCheck
            .CheckAsync(settings, cancellationToken, automaticCheck)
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
