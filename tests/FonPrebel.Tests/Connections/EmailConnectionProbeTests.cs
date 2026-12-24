using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Email;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31): la sonda de correo nunca afirma que el correo funciona sin una
/// comprobación real. Sin correo activo el estado es desconocido con el motivo "sin configurar"; con un correo
/// activo la sonda corre la comprobación de verdad —la sesión de Outlook por Edge y Outlook web— y reestampa su
/// resultado con la clave y el nombre del correo. El respaldo de leer el estado guardado mientras una tanda de
/// envío tiene abierto el navegador se prueba en <see cref="OutlookConnectionCheckTests"/>.
/// </summary>
public sealed class EmailConnectionProbeTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";

    [Fact]
    public async Task Without_an_active_account_the_state_is_unknown_sin_configurar()
    {
        using ConnectionProbeTestContext context = new();
        EmailConnectionProbe probe = context.CreateEmailProbe();

        ConnectionProbeResult result = await probe.ProbeAsync();

        Assert.Equal(EmailConnectionProbe.DisplayName, result.TargetName);
        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal("sin configurar", result.Reason);
        Assert.Contains("sin configurar", result.Message);
        Assert.DoesNotContain("@", result.Message, StringComparison.Ordinal);
        Assert.Null(result.DurationMilliseconds);
        Assert.False(result.Responded);
    }

    [Fact]
    public async Task A_deleted_email_is_still_sin_configurar()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, "contrasena-de-prueba");
        Assert.True((await context.EmailStore.DeleteAsync()).Succeeded);

        ConnectionProbeResult result = await context.CreateEmailProbe().ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal("sin configurar", result.Reason);
        Assert.NotEqual(ConnectionProbeStatus.Offline, result.Status);
    }

    /// <summary>
    /// Con un correo activo la sonda corre la comprobación real de la sesión de Outlook y publica su resultado
    /// con la clave y el nombre del correo: verde cuando la sesión está activa y rojo con su motivo cuando la
    /// sesión caducó.
    /// </summary>
    [Fact]
    public async Task With_an_active_account_the_probe_runs_the_real_check_and_restamps_its_outcome()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, "contrasena-de-prueba");
        FakeOutlookSessionService session = new();
        EmailConnectionProbe probe = context.CreateEmailProbe(session: session);

        ConnectionProbeResult online = await probe.ProbeAsync();

        Assert.Equal(1, session.EnsureCalls);
        Assert.Equal(ConnectionProbeStatus.Online, online.Status);
        Assert.Equal(EmailConnectionProbe.Key, online.TargetKey);
        Assert.Equal(EmailConnectionProbe.DisplayName, online.TargetName);
        Assert.Null(online.Reason);
        Assert.NotNull(online.DurationMilliseconds);
        Assert.True(online.Responded);

        session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            2,
            "Outlook no quedó con la sesión activa después de dos intentos: el envío de correos se detiene."));

        ConnectionProbeResult offline = await probe.ProbeAsync();

        Assert.Equal(2, session.EnsureCalls);
        Assert.Equal(ConnectionProbeStatus.Offline, offline.Status);
        Assert.Equal(OutlookSessionConnectionCheck.SessionExpiredReason, offline.Reason);
        Assert.Equal("sesión de Outlook caducada", offline.Reason);
        Assert.Equal(EmailConnectionProbe.Key, offline.TargetKey);
        Assert.Equal(EmailConnectionProbe.DisplayName, offline.TargetName);
        Assert.NotNull(offline.DurationMilliseconds);
        Assert.False(offline.Responded);
        Assert.Contains("caducada", offline.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// S71 (spec 0.33): las líneas de la sonda dicen la cuenta activa que se está probando, en el éxito y en
    /// la falla, y nunca la contraseña guardada.
    /// </summary>
    [Fact]
    public async Task The_probe_lines_name_the_active_account_and_never_the_saved_password()
    {
        const string Password = "Clave-Que-No-Se-Debe-Ver-123";

        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, Password);
        FakeOutlookSessionService session = new();
        EmailConnectionProbe probe = context.CreateEmailProbe(session: session);

        ConnectionProbeResult online = await probe.ProbeAsync();

        session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            2,
            OutlookSessionService.FailedMessage));
        ConnectionProbeResult expired = await probe.ProbeAsync();

        foreach (ConnectionProbeResult result in new[] { online, expired })
        {
            Assert.Contains(Account, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Reason ?? string.Empty, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// S102: la sonda de correo pide la sesión en modo validación (headless) y, si hay 2FA pendiente, informa
    /// gris «requiere verificación en dos pasos» sin abrir Edge visible ni esperar.
    /// </summary>
    [Fact]
    public async Task The_probe_reports_pending_two_factor_from_a_headless_validation_without_visible_window()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, "clave-de-prueba");
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired);
        EmailConnectionProbe probe = new(
            context.Store,
            new OutlookSessionConnectionCheck(context.Service, new OutlookProfileLock(), context.ConfigurationStore, TimeSpan.FromSeconds(5)));

        ConnectionProbeResult result = await probe.ProbeAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(EmailConnectionProbe.Key, result.TargetKey);
        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal(OutlookSessionConnectionCheck.VerificationRequiredReason, result.Reason);
        Assert.False(result.Responded);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.False(context.Browser.Waited);
    }

    /// <summary>S102: la comprobación de la sonda pide el modo de validación en segundo plano.</summary>
    [Fact]
    public async Task The_probe_asks_the_session_check_to_validate_in_background_mode()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, "contrasena-de-prueba");
        FakeOutlookSessionService session = new();

        await context.CreateEmailProbe(session: session).ProbeAsync();

        Assert.Equal(OutlookSessionMode.Validation, session.LastMode);
    }

    [Fact]
    public async Task The_extension_point_is_used_when_a_real_check_exists()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, "contrasena-de-prueba");

        FakeEmailConnectionCheck check = new();
        ConnectionProbeResult result = await context.CreateEmailProbe(check).ProbeAsync();

        Assert.Equal(Account, check.Received?.Account);
        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Equal(EmailConnectionProbe.Key, result.TargetKey);
        Assert.NotNull(result.DurationMilliseconds);
    }

    /// <summary>S172: la sonda transmite al mecanismo si la comprobación es automática o no.</summary>
    [Fact]
    public async Task S172_la_sonda_transmite_la_comprobacion_automatica_al_mecanismo()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, "contrasena-de-prueba");
        FakeEmailConnectionCheck check = new();

        await context.CreateEmailProbe(check).ProbeAsync(automaticCheck: true);
        Assert.True(check.ReceivedAutomatic);

        await context.CreateEmailProbe(check).ProbeAsync();
        Assert.False(check.ReceivedAutomatic);
    }

    /// <summary>Comprobación de mentira: devuelve un resultado propio para ver que la sonda la usa y lo reestampa.</summary>
    private sealed class FakeEmailConnectionCheck : IEmailConnectionCheck
    {
        public EmailSettings? Received { get; private set; }

        /// <summary>S172: la marca automática/manual que la sonda le entregó en la última llamada.</summary>
        public bool ReceivedAutomatic { get; private set; }

        public Task<ConnectionProbeResult> CheckAsync(
            EmailSettings settings,
            CancellationToken cancellationToken = default,
            bool automaticCheck = false)
        {
            Received = settings;
            ReceivedAutomatic = automaticCheck;

            return Task.FromResult(ConnectionProbeResult.Online(
                "mecanismo",
                "mecanismo",
                DateTimeOffset.UtcNow,
                durationMilliseconds: 12,
                "Responde: mecanismo de prueba."));
        }
    }
}
