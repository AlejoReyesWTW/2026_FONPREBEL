using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Email;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31) y S174 (T121, spec 0.67): la sonda de correo nunca afirma que el
/// correo funciona sin un estado real. Sin correo activo el estado es desconocido con el motivo "sin
/// configurar"; con un correo activo la sonda corre la comprobación —que sólo consulta el estado de la
/// sesión que la base guarda y nunca abre Edge ni inicia sesión— y reestampa su resultado con la clave y el
/// nombre del correo. El envío y el reingreso explícito sí inician sesión por Edge.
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
    /// S174: con un correo activo la sonda corre la comprobación y publica su resultado con la clave y el
    /// nombre del correo: verde cuando el estado guardado es Activa y rojo cuando es Caducada; el motor de
    /// sesión no se le pide nada (la verificación no abre Edge ni inicia sesión).
    /// </summary>
    [Fact]
    public async Task With_an_active_account_the_probe_runs_the_check_and_restamps_its_outcome()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, "contrasena-de-prueba");
        EmailConnectionProbe probe = context.CreateEmailProbe();

        await context.SetSessionStateAsync(EmailSessionState.ACTIVA);
        ConnectionProbeResult online = await probe.ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Online, online.Status);
        Assert.Equal(EmailConnectionProbe.Key, online.TargetKey);
        Assert.Equal(EmailConnectionProbe.DisplayName, online.TargetName);
        Assert.Null(online.Reason);
        Assert.NotNull(online.DurationMilliseconds);
        Assert.True(online.Responded);
        Assert.Contains("la sesión de Outlook está activa", online.Message, StringComparison.Ordinal);

        await context.SetSessionStateAsync(EmailSessionState.CADUCADA);
        ConnectionProbeResult offline = await probe.ProbeAsync();

        Assert.Equal(ConnectionProbeStatus.Offline, offline.Status);
        Assert.Equal(OutlookSessionConnectionCheck.SessionExpiredReason, offline.Reason);
        Assert.Equal("sesión de Outlook caducada", offline.Reason);
        Assert.Equal(EmailConnectionProbe.Key, offline.TargetKey);
        Assert.Equal(EmailConnectionProbe.DisplayName, offline.TargetName);
        Assert.NotNull(offline.DurationMilliseconds);
        Assert.False(offline.Responded);
        Assert.Contains("caducada", offline.Message, StringComparison.Ordinal);
        Assert.Contains("Hay que ingresar de nuevo al enviar correos", offline.Message, StringComparison.Ordinal);
    }

    /// <summary>S71 (spec 0.33) y S174: las líneas de la sonda dicen la cuenta activa y nunca la contraseña guardada.</summary>
    [Fact]
    public async Task The_probe_lines_name_the_active_account_and_never_the_saved_password()
    {
        const string Password = "Clave-Que-No-Se-Debe-Ver-123";
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, Password);
        EmailConnectionProbe probe = context.CreateEmailProbe();

        await context.SetSessionStateAsync(EmailSessionState.ACTIVA);
        ConnectionProbeResult online = await probe.ProbeAsync();

        await context.SetSessionStateAsync(EmailSessionState.CADUCADA);
        ConnectionProbeResult offline = await probe.ProbeAsync();

        foreach (ConnectionProbeResult result in new[] { online, offline })
        {
            Assert.Contains(Account, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Reason ?? string.Empty, StringComparison.Ordinal);
        }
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
                "Mecanismo",
                DateTimeOffset.UtcNow,
                1,
                "Responde: la comprobación de mentira respondió."));
        }
    }
}
