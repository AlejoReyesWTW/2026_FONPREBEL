using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// S166 (T113, spec 0.61) y S174 (T121, spec 0.67): la línea de la comprobación del correo no engaña sobre
/// la cuenta de la sesión —la que la app registró al iniciar sesión en su perfil propio— y el aviso de
/// desajuste (el del aviso ámbar de Conexiones) viaja en el resultado. Con la regla nueva, la comprobación
/// sólo consulta el estado guardado: la cuenta registrada la deja el motor al enviar o al reingresar, y la
/// comprobación la lee de la configuración local. Nunca nombra la cuenta ajena ni la contraseña.
/// </summary>
public sealed class OutlookSessionAccountProbeTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    private readonly TestDatabase _database = new();
    private readonly FakeOutlookSessionService _session = new();
    private readonly AppConfigurationStore _configurationStore;
    private readonly OutlookSessionConnectionCheck _check;

    public OutlookSessionAccountProbeTests()
    {
        _database.Migrate();
        _configurationStore = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);
        _check = new OutlookSessionConnectionCheck(_configurationStore);
    }

    private async Task SetRegisteredAsync(string? account)
    {
        AppConfigurationStore store = new(_database.Factory, NullLogger<AppConfigurationStore>.Instance);
        ConfigurationWriteResult write = await store.WriteTextAsync(AppConfigurationKeys.SessionAccount, account);

        Assert.True(write.Succeeded, "La cuenta registrada de la sesión debe escribirse en la base temporal.");
    }

    public void Dispose() => _database.Dispose();

    /// <summary>Deja el estado guardado que el motor deja tras un ingreso con éxito (§2.30 r5, S166).</summary>
    private static EmailSettings Stored(EmailSessionState state) =>
        new(Account, true, state, DateTime.UtcNow.AddSeconds(-30));

    [Fact]
    public async Task S166_la_cuenta_registrada_igual_a_la_configurada_no_enciende_el_aviso_de_desajuste()
    {
        await SetRegisteredAsync(Account);

        ConnectionProbeResult result = await _check.CheckAsync(Stored(EmailSessionState.ACTIVA));

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.False(result.SessionAccountMismatch);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S166_sin_cuenta_registrada_la_linea_no_supone_ninguna_cuenta_de_sesion()
    {
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, DateTime.UtcNow.AddSeconds(-30));

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.False(result.SessionAccountMismatch);
    }

    /// <summary>
    /// S174: el motor registra la cuenta al terminar el ingreso (el mismo camino del envío y del reingreso)
    /// y la comprobación —que sólo consulta el estado guardado— la lee y no enciende ningún desajuste.
    /// </summary>
    [Fact]
    public async Task S174_con_el_motor_real_el_ingreso_registra_y_la_comprobacion_lo_lee_sin_pedir_la_sesion()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        // La sesión correcta (el camino del envío y del reingreso) registra la cuenta y deja el estado Activa.
        OutlookSessionResult session = await context.Service.EnsureSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(OutlookSessionOutcome.Active, session.Outcome);
        Assert.Equal(0, context.Browser.SignInCalls);

        OutlookSessionConnectionCheck check = new(context.ConfigurationStore);
        ConnectionProbeResult result = await check
            .CheckAsync(await context.ReadEmailAsync())
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.False(result.SessionAccountMismatch);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount + context.Browser.OpenedVisibleCount);
    }

    /// <summary>
    /// S180 (spec 0.73): el reingreso deja la sesión con la cuenta configurada por el camino manual; la
    /// comprobación posterior —sólo estado guardado— nombra la cuenta configurada y no la ajena.
    /// </summary>
    [Fact]
    public async Task S174_el_reingreso_deja_la_cuenta_configurada_y_la_comprobacion_no_nombra_la_ajena()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = OtherAccount;
        // Durante la espera la persona entra con la cuenta configurada: el menú pasa a mostrarla.
        bool firstInspect = true;
        context.Browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            context.Browser.MenuIdentity = Account;
        };

        // S180: el reingreso va al camino manual —ventana visible y confirmación por botón—, sin descartar nada.
        OutlookSessionResult session = await context
            .ServiceFor(context.Browser, new RecordingConfirmationDialog { Response = true })
            .EnsureSessionAsync(mode: OutlookSessionMode.Renew)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(OutlookSessionOutcome.Active, session.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);

        OutlookSessionConnectionCheck check = new(context.ConfigurationStore);
        ConnectionProbeResult result = await check
            .CheckAsync(await context.ReadEmailAsync())
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.False(result.SessionAccountMismatch);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, result.Message, StringComparison.Ordinal);
    }

    /// <summary>S166: el aviso de desajuste también viaja en el camino del estado guardado.</summary>
    [Fact]
    public async Task S166_el_estado_guardado_tambien_lleva_el_aviso_de_desajuste()
    {
        await SetRegisteredAsync(OtherAccount);

        ConnectionProbeResult online = await _check.CheckAsync(Stored(EmailSessionState.ACTIVA));

        Assert.Equal(ConnectionProbeStatus.Online, online.Status);
        Assert.True(online.SessionAccountMismatch);
        Assert.Contains(Account, online.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, online.Message, StringComparison.Ordinal);
    }
}
