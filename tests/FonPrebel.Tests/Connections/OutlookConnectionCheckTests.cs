using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31, S67): la comprobación de conexión del correo valida la sesión de
/// Outlook de verdad por el motor de la trampilla —Edge y Outlook web, igual que el destino de archivos—.
/// Sin correo activo es «sin configurar» y no pide la sesión; con la sesión activa responde; con la sesión
/// caducada o una falla de Edge no responde con su motivo; sin contraseña utilizable sigue desconocida.
/// Mientras una tanda de envío tiene tomado el perfil de Edge de Outlook, la comprobación lee el estado
/// guardado y no abre un segundo Edge sobre el mismo perfil; y mientras dura la comprobación real, el perfil
/// queda tomado para que un envío espere su turno. La comprobación tiene tope de espera (R4-001, S69): si la
/// validación no termina dentro del tope, se cancela, lo informa y suelta el perfil; la cancelación del
/// llamador sigue propagándose.
/// <para>
/// S166 (spec 0.61): la comprobación lee la cuenta registrada de la sesión (clave
/// <c>Outlook.SessionAccount</c>) y la nombra con honestidad; cuando la registrada no es la configurada,
/// el resultado lleva el aviso de desajuste que enciende el aviso ámbar de Conexiones.
/// </para>
/// </summary>
public sealed class OutlookConnectionCheckTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    private static readonly DateTimeOffset CheckedAt = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private readonly TestDatabase _database = new();
    private readonly AppConfigurationStore _configurationStore;
    private readonly FakeOutlookSessionService _session = new();
    private readonly OutlookProfileLock _profile = new();
    private readonly OutlookSessionConnectionCheck _check;

    public OutlookConnectionCheckTests()
    {
        _database.Migrate();
        _configurationStore = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);
        _check = new OutlookSessionConnectionCheck(
            _session,
            _profile,
            _configurationStore);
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
        Assert.Equal(0, _session.EnsureCalls);
    }

    [Fact]
    public async Task An_active_session_is_green_after_the_real_check()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.True(result.Responded);
        Assert.Null(result.Reason);
        Assert.NotNull(result.DurationMilliseconds);
        Assert.Equal(1, _session.EnsureCalls);
        // S102: la validación periódica pide la sesión en modo headless/no interactivo.
        Assert.Equal(OutlookSessionMode.Validation, _session.LastMode);
        Assert.StartsWith("Responde:", result.Message, StringComparison.Ordinal);
        Assert.Contains("la sesión de Outlook ya estaba activa", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_that_did_not_stay_active_is_offline_with_the_reason_sesion_de_Outlook_caducada()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);
        _session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            2,
            "Outlook no quedó con la sesión activa después de dos intentos: el envío de correos se detiene."));

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        Assert.False(result.Responded);
        Assert.Equal("sesión de Outlook caducada", result.Reason);
        Assert.Equal(OutlookSessionConnectionCheck.SessionExpiredReason, result.Reason);
        Assert.Contains("caducada", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.NotNull(result.DurationMilliseconds);
        Assert.Equal(1, _session.EnsureCalls);
    }

    [Fact]
    public async Task A_browser_failure_without_sign_in_attempts_is_offline_because_the_session_could_not_be_checked()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);
        _session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            0,
            OutlookSessionService.UnavailableMessage));

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        Assert.False(result.Responded);
        Assert.Equal(OutlookSessionConnectionCheck.BrowserFailureReason, result.Reason);
        Assert.Contains("no se pudo comprobar", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.NotNull(result.DurationMilliseconds);
        Assert.Equal(1, _session.EnsureCalls);
    }

    [Fact]
    public async Task A_password_that_cannot_be_used_stays_unknown_with_its_reason()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);
        _session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.CredentialsUnavailable,
            0,
            OutlookSessionService.CredentialsUnavailableMessage));

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.False(result.Responded);
        Assert.Equal(OutlookSessionConnectionCheck.CredentialsUnavailableReason, result.Reason);
        Assert.Contains("Configuración", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.Null(result.DurationMilliseconds);
        Assert.Equal(1, _session.EnsureCalls);
    }

    /// <summary>
    /// Mientras una tanda de envío tiene tomado el perfil de Edge de Outlook, la comprobación lee el estado
    /// guardado y no pide la sesión: abrir un segundo navegador sobre el mismo perfil estorbaría el envío.
    /// </summary>
    [Fact]
    public async Task While_a_send_batch_holds_the_browser_the_check_reads_the_stored_state_without_asking_the_session()
    {
        using IDisposable lease = await _profile.EnterAsync();

        EmailSettings activa = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);
        ConnectionProbeResult online = await _check.CheckAsync(activa);

        Assert.Equal(ConnectionProbeStatus.Online, online.Status);
        Assert.True(online.Responded);
        Assert.Null(online.Reason);
        Assert.Equal(0L, online.DurationMilliseconds);
        Assert.Contains("la sesión de Outlook está activa", online.Message, StringComparison.Ordinal);
        Assert.Contains(Account, online.Message, StringComparison.Ordinal);
        Assert.Equal(0, _session.EnsureCalls);

        EmailSettings sinComprobar = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);
        ConnectionProbeResult unknown = await _check.CheckAsync(sinComprobar);

        Assert.Equal(ConnectionProbeStatus.Unknown, unknown.Status);
        Assert.Equal(OutlookSessionConnectionCheck.UncheckedReason, unknown.Reason);
        Assert.False(unknown.Responded);
        Assert.Null(unknown.DurationMilliseconds);
        Assert.Contains("todavía no se ha comprobado", unknown.Message, StringComparison.Ordinal);
        Assert.Contains(Account, unknown.Message, StringComparison.Ordinal);
        Assert.Equal(0, _session.EnsureCalls);

        EmailSettings caducada = new(Account, true, EmailSessionState.CADUCADA, CheckedAt.UtcDateTime);
        ConnectionProbeResult offline = await _check.CheckAsync(caducada);

        Assert.Equal(ConnectionProbeStatus.Offline, offline.Status);
        Assert.Equal(OutlookSessionConnectionCheck.SessionExpiredReason, offline.Reason);
        Assert.Equal(0L, offline.DurationMilliseconds);
        Assert.Contains(Account, offline.Message, StringComparison.Ordinal);
        Assert.Equal(0, _session.EnsureCalls);
    }

    /// <summary>
    /// S71 (spec 0.33): cada línea del chequeo real del correo dice qué cuenta se está probando —éxito,
    /// sesión caducada, falla de Edge y contraseña no utilizable— y nunca la contraseña.
    /// </summary>
    [Fact]
    public async Task Every_line_of_the_real_check_names_the_account_and_never_the_password()
    {
        const string Password = "clave-secreta-que-no-se-escribe";
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult active = await _check.CheckAsync(settings);

        _session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            2,
            OutlookSessionService.FailedMessage));
        ConnectionProbeResult expired = await _check.CheckAsync(settings);

        _session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            0,
            OutlookSessionService.UnavailableMessage));
        ConnectionProbeResult browser = await _check.CheckAsync(settings);

        _session.Enqueue(new OutlookSessionResult(
            OutlookSessionOutcome.CredentialsUnavailable,
            0,
            OutlookSessionService.CredentialsUnavailableMessage));
        ConnectionProbeResult credentials = await _check.CheckAsync(settings);

        foreach (ConnectionProbeResult result in new[] { active, expired, browser, credentials })
        {
            Assert.Contains(Account, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, result.Reason ?? string.Empty, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// S71 (spec 0.33): también el camino que lee el estado guardado mientras una tanda de envío tiene el
    /// navegador dice la cuenta que se está probando —activa, caducada y sin comprobar— y nunca la contraseña.
    /// </summary>
    [Fact]
    public async Task The_stored_state_lines_name_the_account_and_never_the_password()
    {
        const string Password = "clave-secreta-que-no-se-escribe";

        using IDisposable lease = await _profile.EnterAsync();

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
    /// El otro lado de la carrera (S69): mientras la comprobación real valida la sesión, el perfil de Edge
    /// queda tomado, así que una tanda de envío que arranque en ese lapso espera su turno en vez de abrir un
    /// segundo navegador sobre la misma carpeta.
    /// </summary>
    [Fact]
    public async Task The_check_holds_the_profile_while_it_validates_so_a_send_waits_its_turn()
    {
        BlockingSession session = new();
        OutlookSessionConnectionCheck check = new(session, _profile, _configurationStore);
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        Task<ConnectionProbeResult> running = check.CheckAsync(settings);

        await session.Started.Task;
        Assert.Null(_profile.TryEnter());

        session.Release.SetResult(true);

        ConnectionProbeResult result = await running;

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.True(result.Responded);

        using IDisposable lease = Assert.IsAssignableFrom<IDisposable>(_profile.TryEnter());
    }

    /// <summary>
    /// R4-001 (S69): si Outlook pide verificación en dos pasos o Edge se cuelga, la comprobación no puede
    /// esperar para siempre. Pasado el tope se cancela, se informa como «sin terminar» en vez de bloquear el
    /// rechequeo de cada dos minutos o la tanda de envío, y el perfil de Edge queda libre.
    /// </summary>
    [Fact]
    public async Task A_validation_that_does_not_finish_within_the_limit_is_cancelled_and_reports_it_without_holding_the_profile()
    {
        BlockingSession session = new();
        OutlookSessionConnectionCheck check = new(session, _profile, _configurationStore, TimeSpan.FromMilliseconds(80));
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await check.CheckAsync(settings).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal(OutlookSessionConnectionCheck.NotFinishedReason, result.Reason);
        Assert.False(result.Responded);
        Assert.Null(result.DurationMilliseconds);
        Assert.Contains("no terminó", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.Equal(1, session.EnsureCalls);

        using IDisposable lease = Assert.IsAssignableFrom<IDisposable>(_profile.TryEnter());
    }

    /// <summary>
    /// El tope es sólo de la comprobación: la cancelación del propio llamador no se la traga el tope ni se
    /// confunde con él, y el perfil de Edge queda libre igual.
    /// </summary>
    [Fact]
    public async Task A_caller_cancellation_still_propagates_even_with_a_long_limit()
    {
        BlockingSession session = new();
        OutlookSessionConnectionCheck check = new(session, _profile, _configurationStore, TimeSpan.FromSeconds(30));
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);
        using CancellationTokenSource cts = new();

        Task<ConnectionProbeResult> running = check.CheckAsync(settings, cts.Token);

        await session.Started.Task;
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(5)));

        using IDisposable lease = Assert.IsAssignableFrom<IDisposable>(_profile.TryEnter());
    }

    /// <summary>
    /// S102: la comprobación periódica corre headless; si Outlook pide 2FA responde de inmediato como gris
    /// «requiere verificación en dos pasos», sin abrir Edge visible ni esperar los dos minutos.
    /// </summary>
    [Fact]
    public async Task Two_factor_in_the_periodic_check_returns_immediately_without_visible_window_or_wait()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, "clave-de-prueba");
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired);
        OutlookSessionConnectionCheck check = new(context.Service, _profile, context.ConfigurationStore, TimeSpan.FromSeconds(5));

        ConnectionProbeResult result = await check
            .CheckAsync(new EmailSettings(Account, true, SessionState: null, SessionCheckedAtUtc: null))
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal(OutlookSessionConnectionCheck.VerificationRequiredReason, result.Reason);
        Assert.False(result.Responded);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.False(context.Browser.Waited);
        Assert.False(context.Browser.WaitStarted.Task.IsCompleted);
        Assert.True(context.Browser.Disposed);
    }

    /// <summary>
    /// S166 (spec 0.61): cuando la cuenta registrada de la sesión no es la configurada, el resultado lleva el
    /// aviso de desajuste (el que enciende el aviso ámbar de Conexiones) y su línea lo dice con honestidad,
    /// sin nombrar la cuenta ajena.
    /// </summary>
    [Fact]
    public async Task S166_con_la_cuenta_registrada_de_otra_sesion_el_resultado_avis_del_desajuste()
    {
        await SetRegisteredAsync(OtherAccount);
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.True(result.SessionAccountMismatch);
        Assert.Contains(
            "la cuenta registrada de la sesión no es la configurada",
            result.Message,
            StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S166_con_la_cuenta_registrada_igual_la_linea_nombra_la_cuenta_de_la_sesion()
    {
        await SetRegisteredAsync(Account);
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.False(result.SessionAccountMismatch);
        Assert.Equal(
            "Responde: la sesión de Outlook ya estaba activa. (cuenta de la sesión: " + Account + ").",
            result.Message);
    }

    [Fact]
    public async Task S166_sin_cuenta_registrada_la_linea_lo_dice_y_no_hay_aviso_de_sesion_ajena()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.False(result.SessionAccountMismatch);
        Assert.Contains(
            "sin cuenta de sesión registrada; la configurada es " + Account,
            result.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// S166: también el camino que lee el estado guardado —con una tanda de envío sosteniendo el perfil—
    /// lleva el aviso de desajuste cuando la cuenta registrada no es la configurada.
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

    /// <summary>
    /// S172 (T119): la verificación automática con la sesión confirmada y vigente —estado ACTIVA comprobado
    /// dentro de la ventana del intervalo configurado y con la cuenta registrada igual a la configurada—
    /// devuelve «activa» leyendo el estado guardado, sin abrir Edge (el analista: «ya no se abre más para la
    /// verificación»; antes cada ciclo de dos minutos lanzaba Edge en segundo plano).
    /// </summary>
    [Fact]
    public async Task S172_la_verificacion_automatica_con_sesion_activa_y_vigente_no_abre_edge()
    {
        await SetRegisteredAsync(Account);
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, DateTime.UtcNow.AddSeconds(-30));

        ConnectionProbeResult result = await CheckAutomatic(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.True(result.Responded);
        Assert.Contains("la sesión de Outlook está activa", result.Message, StringComparison.Ordinal);
        Assert.Equal(0, _session.EnsureCalls);
    }

    [Fact]
    public async Task S172_la_verificacion_automatica_con_sesion_vieja_comprueba_de_verdad_por_edge()
    {
        await SetRegisteredAsync(Account);
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, DateTime.UtcNow.AddMinutes(-10));

        ConnectionProbeResult result = await CheckAutomatic(settings);

        Assert.Equal(1, _session.EnsureCalls);
        Assert.Equal(OutlookSessionMode.Validation, _session.LastMode);
    }

    [Fact]
    public async Task S172_la_verificacion_automatica_con_estado_desconocido_comprueba_de_verdad_por_edge()
    {
        await SetRegisteredAsync(Account);
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await CheckAutomatic(settings);

        Assert.Equal(1, _session.EnsureCalls);
    }

    [Fact]
    public async Task S172_la_verificacion_automatica_sin_cuenta_registrada_coincidente_comprueba_de_verdad()
    {
        await SetRegisteredAsync(OtherAccount);
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, DateTime.UtcNow.AddSeconds(-30));

        ConnectionProbeResult result = await CheckAutomatic(settings);

        // La sesión guardada no está confirmada con la cuenta configurada: no hay atajo.
        Assert.Equal(1, _session.EnsureCalls);
        Assert.True(result.SessionAccountMismatch);
    }

    [Fact]
    public async Task S172_la_comprobacion_manual_nunca_usa_el_atajo_de_estado_guardado()
    {
        await SetRegisteredAsync(Account);
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, DateTime.UtcNow.AddSeconds(-30));

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        // «Comprobar conexión» es del analista: valida de verdad por Edge aunque la sesión guardada esté vigente.
        Assert.Equal(1, _session.EnsureCalls);
    }

    /// <summary>Llama a la comprobación como la llama el ciclo automático del monitor (S172).</summary>
    private Task<ConnectionProbeResult> CheckAutomatic(EmailSettings settings) =>
        _check.CheckAsync(settings, CancellationToken.None, automaticCheck: true);

    /// <summary>
    /// Doble de la sesión que se queda esperando dentro de <see cref="EnsureSessionAsync"/>: la prueba decide
    /// cuándo termina la comprobación real.
    /// </summary>
    private sealed class BlockingSession : IOutlookSessionService
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int EnsureCalls { get; private set; }

        public List<OutlookSessionMode> Modes { get; } = [];

        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public OutlookSessionStatus Status { get; } = new(OutlookSessionPhase.Idle, string.Empty, DateTime.UtcNow);

        public event EventHandler<OutlookSessionStatus>? StatusChanged
        {
            add { }
            remove { }
        }

        public async Task<OutlookSessionResult> EnsureSessionAsync(
            CancellationToken cancellationToken = default,
            OutlookSessionMode mode = OutlookSessionMode.Send)
        {
            EnsureCalls++;
            Modes.Add(mode);
            Started.TrySetResult(true);
            await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

            return new OutlookSessionResult(OutlookSessionOutcome.Active, 0, "La sesión de Outlook ya estaba activa.");
        }
    }
}
