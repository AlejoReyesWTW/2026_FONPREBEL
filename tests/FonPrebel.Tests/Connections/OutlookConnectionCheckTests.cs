using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31, S67) y S174 (T121, spec 0.67): la comprobación del correo —la
/// automática de cada intervalo y la manual del botón «Comprobar conexión»— <b>nunca</b> inicia sesión ni
/// abre el navegador: sólo consulta el estado de la sesión que la base local guarda y lo informa, sin
/// tomar el perfil de Edge de la aplicación. Activa ⇒ «la sesión de Outlook está activa para la cuenta …
/// (comprobada …)»; caducada o desconocida ⇒ «hay que ingresar de nuevo al enviar correos». El envío y el
/// reingreso explícito (el botón) sí inician sesión por Edge.
/// <para>
/// S166 (spec 0.61): la comprobación sigue leyendo la cuenta registrada de la sesión
/// (<c>Outlook.SessionAccount</c>) para el aviso de desajuste del aviso ámbar de Conexiones.
/// </para>
/// </summary>
public sealed class OutlookConnectionCheckTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    private static readonly DateTimeOffset CheckedAt = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private readonly TestDatabase _database = new();
    private readonly AppConfigurationStore _configurationStore;
    private readonly OutlookProfileLock _profile = new();
    private readonly OutlookSessionConnectionCheck _check;

    public OutlookConnectionCheckTests()
    {
        _database.Migrate();
        _configurationStore = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);
        _check = new OutlookSessionConnectionCheck(_configurationStore);
    }

    /// <summary>S166: deja registrada la cuenta de la sesión, como la deja el registro tras un ingreso.</summary>
    private async Task SetRegisteredAsync(string? account)
    {
        AppConfigurationStore store = new(_database.Factory, NullLogger<AppConfigurationStore>.Instance);
        ConfigurationWriteResult write = await store.WriteTextAsync(AppConfigurationKeys.SessionAccount, account);

        Assert.True(write.Succeeded, "La cuenta registrada de la sesión debe escribirse en la base temporal.");
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Without_an_active_email_the_check_is_unknown_sin_configurar_and_does_not_ask_the_session()
    {
        ConnectionProbeResult result = await _check.CheckAsync(EmailSettings.Empty);

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal("sin configurar", result.Reason);
        Assert.Equal(OutlookSessionConnectionCheck.NotConfiguredReason, result.Reason);
        Assert.False(result.Responded);
        Assert.Null(result.DurationMilliseconds);
        Assert.Equal("Sin comprobar: sin configurar. Falta el correo activo en Configuración.", result.Message);
        Assert.DoesNotContain("@", result.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174: estado guardado desconocido —la sesión todavía no se ha comprobado— ⇒ la comprobación informa
    /// que hay que ingresar de nuevo al enviar correos y no pide la sesión al motor: no abre Edge, no inicia
    /// sesión y no toma el perfil (antes pedía la sesión y, con la cuenta sin registrar, descartaba e
    /// intentaba iniciar sesión: tomaba el perfil de Edge y el reingreso del analista se rendía esperando).
    /// </summary>
    [Fact]
    public async Task S174_un_estado_desconocido_se_informa_sin_pedir_la_sesion_ni_abrir_edge()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal(OutlookSessionConnectionCheck.UncheckedReason, result.Reason);
        Assert.False(result.Responded);
        Assert.Null(result.DurationMilliseconds);
        Assert.Contains("todavía no se ha comprobado", result.Message, StringComparison.Ordinal);
        Assert.Contains("Hay que ingresar de nuevo al enviar correos", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174: la comprobación manual —el botón «Comprobar conexión», con el perfil libre— tampoco pide la
    /// sesión al motor: la verificación nunca abre el navegador ni inicia sesión (cero llamadas al motor).
    /// </summary>
    [Fact]
    public async Task S174_la_comprobacion_manual_tampoco_pide_la_sesion_ni_abre_edge()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Contains("Hay que ingresar de nuevo al enviar correos", result.Message, StringComparison.Ordinal);
        // El perfil de Edge de la aplicación queda libre: la comprobación no lo tomó.
        Assert.NotNull(_profile.TryEnter());
    }

    /// <summary>
    /// S174: la comprobación automática de cada intervalo lee el estado guardado igual que la manual y no
    /// pide la sesión al motor con la cuenta sin registrar (el defecto del analista del 24/12/2026: la
    /// verificación automática descartaba la sesión e intentaba iniciar sesión, tomaba el perfil de Edge y
    /// el reingreso se quedaba esperando sin poder empezar).
    /// </summary>
    [Fact]
    public async Task S174_la_comprobacion_automatica_con_la_cuenta_sin_registrar_no_pide_la_sesion()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check
            .CheckAsync(settings, CancellationToken.None, automaticCheck: true)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Contains("Hay que ingresar de nuevo al enviar correos", result.Message, StringComparison.Ordinal);
        Assert.NotNull(_profile.TryEnter());
    }

    /// <summary>S174: estado guardado Activa ⇒ verde con la sesión activa y su hora de comprobación, sin abrir Edge.</summary>
    [Fact]
    public async Task S174_un_estado_activo_se_informa_como_sesion_activa_sin_abrir_edge()
    {
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.True(result.Responded);
        Assert.Null(result.Reason);
        Assert.Equal(0L, result.DurationMilliseconds);
        Assert.Contains("la sesión de Outlook está activa", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.Contains(CheckedAt.UtcDateTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), result.Message, StringComparison.Ordinal);
        // El perfil de Edge de la aplicación queda libre: la comprobación no lo tomó.
        Assert.NotNull(_profile.TryEnter());
    }

    /// <summary>S174: estado guardado Caducada ⇒ rojo pidiendo reingresar al enviar correos, sin abrir Edge.</summary>
    [Fact]
    public async Task S174_un_estado_caducado_se_informa_pidiendo_reingresar_al_enviar()
    {
        EmailSettings settings = new(Account, true, EmailSessionState.CADUCADA, CheckedAt.UtcDateTime);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        Assert.False(result.Responded);
        Assert.Equal(OutlookSessionConnectionCheck.SessionExpiredReason, result.Reason);
        Assert.Equal(0L, result.DurationMilliseconds);
        Assert.Contains("caducada", result.Message, StringComparison.Ordinal);
        Assert.Contains("Hay que ingresar de nuevo al enviar correos", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174: aun con una tanda de envío sosteniendo el perfil de Edge, la comprobación lee el estado
    /// guardado igual —no abre un segundo Edge ni estorba al envío— y nunca pide la sesión al motor.
    /// </summary>
    [Fact]
    public async Task S174_con_el_perfil_tomado_por_un_envio_la_comprobacion_sigue_leyendo_el_estado_guardado()
    {
        using IDisposable lease = await _profile.EnterAsync();

        EmailSettings activa = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);
        EmailSettings caducada = new(Account, true, EmailSessionState.CADUCADA, CheckedAt.UtcDateTime);
        EmailSettings sinComprobar = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult online = await _check.CheckAsync(activa);
        ConnectionProbeResult offline = await _check.CheckAsync(caducada);
        ConnectionProbeResult unknown = await _check.CheckAsync(sinComprobar);

        Assert.Equal(ConnectionProbeStatus.Online, online.Status);
        Assert.Equal(ConnectionProbeStatus.Offline, offline.Status);
        Assert.Equal(ConnectionProbeStatus.Unknown, unknown.Status);
    }

    /// <summary>S71 (spec 0.33) y S174: las líneas del estado guardado dicen qué cuenta se probó y nunca la contraseña.</summary>
    [Fact]
    public async Task The_stored_state_lines_name_the_account_and_never_the_password()
    {
        const string Password = "clave-secreta-que-no-se-escribe";

        EmailSettings activa = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);
        EmailSettings caducada = new(Account, true, EmailSessionState.CADUCADA, CheckedAt.UtcDateTime);
        EmailSettings sinComprobar = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult online = await _check.CheckAsync(activa);
        ConnectionProbeResult offline = await _check.CheckAsync(caducada);
        ConnectionProbeResult unknown = await _check.CheckAsync(sinComprobar);

        foreach (ConnectionProbeResult result in new[] { online, offline, unknown })
        {
            Assert.Contains(Account, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Reason ?? string.Empty, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// S166 (spec 0.61): cuando la cuenta registrada de la sesión no es la configurada, el resultado lleva el
    /// aviso de desajuste (el que enciende el aviso ámbar de Conexiones), lo dice con honestidad y nunca
    /// nombra la cuenta ajena.
    /// </summary>
    [Fact]
    public async Task S166_con_la_cuenta_registrada_de_otra_sesion_el_resultado_avis_del_desajuste()
    {
        await SetRegisteredAsync(OtherAccount);
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.True(result.SessionAccountMismatch);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, result.Message, StringComparison.Ordinal);
    }

    /// <summary>S166: la cuenta registrada igual a la configurada no enciende el aviso de desajuste y la línea la nombra.</summary>
    [Fact]
    public async Task S166_con_la_cuenta_registrada_igual_no_hay_aviso_de_desajuste()
    {
        await SetRegisteredAsync(Account);
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.False(result.SessionAccountMismatch);
        Assert.Contains(
            "Responde: la sesión de Outlook está activa para la cuenta " + Account,
            result.Message,
            StringComparison.Ordinal);
        Assert.Contains("cuenta de la sesión: " + Account, result.Message, StringComparison.Ordinal);
    }

    /// <summary>S166: sin cuenta registrada no se inventa ningún desajuste.</summary>
    [Fact]
    public async Task S166_sin_cuenta_registrada_no_hay_aviso_de_desajuste()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.False(result.SessionAccountMismatch);
    }

    /// <summary>
    /// S166: también el camino del estado guardado con el perfil ocupado por una tanda de envío lleva el
    /// aviso de desajuste cuando la cuenta registrada no es la configurada.
    /// </summary>
    [Fact]
    public async Task S166_el_estado_guardado_tambien_lleva_el_aviso_de_desajuste()
    {
        await SetRegisteredAsync(OtherAccount);

        using IDisposable lease = await _profile.EnterAsync();

        EmailSettings activa = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);
        ConnectionProbeResult online = await _check.CheckAsync(activa);

        Assert.Equal(ConnectionProbeStatus.Online, online.Status);
        Assert.True(online.SessionAccountMismatch);
        Assert.Contains(Account, online.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, online.Message, StringComparison.Ordinal);
    }
}
