using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// S166 (T113, spec 0.61): la línea de «Comprobar conexión» nombra la cuenta con la que corresponde la sesión
/// —la que la app registró al iniciar sesión en su perfil propio— y, si no hay cuenta registrada o la
/// registrada no es la configurada, lo dice con honestidad en vez de hacer pasar la configurada por la de la
/// sesión. Nunca nombra la cuenta ajena ni la contraseña.
/// </summary>
public sealed class OutlookSessionAccountProbeTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    private readonly TestDatabase _database = new();
    private readonly FakeOutlookSessionService _session = new();
    private readonly OutlookProfileLock _profile = new();
    private readonly OutlookSessionConnectionCheck _check;

    public OutlookSessionAccountProbeTests()
    {
        _database.Migrate();
        _check = new OutlookSessionConnectionCheck(
            _session,
            _profile,
            new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance));
    }

    private async Task SetRegisteredAsync(string? account)
    {
        AppConfigurationStore store = new(_database.Factory, NullLogger<AppConfigurationStore>.Instance);
        ConfigurationWriteResult write = await store.WriteTextAsync(AppConfigurationKeys.SessionAccount, account);

        Assert.True(write.Succeeded, "La cuenta registrada de la sesión debe escribirse en la base temporal.");
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task S166_la_linea_nombra_la_cuenta_registrada_de_la_sesion_cuando_coincide_con_la_configurada()
    {
        await SetRegisteredAsync(Account);
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Equal(
            "Responde: la sesión de Outlook ya estaba activa. (cuenta de la sesión: " + Account + ").",
            result.Message);
    }

    [Fact]
    public async Task S166_la_linea_dice_la_verdad_cuando_no_hay_cuenta_registrada()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Equal(
            "Responde: la sesión de Outlook ya estaba activa. (sin cuenta de sesión registrada; " +
            "la configurada es " + Account + ").",
            result.Message);
    }

    [Fact]
    public async Task S166_con_el_motor_real_el_ingreso_registra_y_la_linea_nombra_la_cuenta()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);
        OutlookSessionConnectionCheck check = new(
            context.Service,
            _profile,
            context.ConfigurationStore,
            TimeSpan.FromSeconds(5));

        ConnectionProbeResult result = await check
            .CheckAsync(new EmailSettings(Account, true, SessionState: null, SessionCheckedAtUtc: null))
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.False(result.SessionAccountMismatch);

        // El ingreso quedó registrado y la línea nombra la cuenta con la que corresponde la sesión.
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
        Assert.Contains("(cuenta de la sesión: " + Account + ").", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S166_con_el_motor_real_el_reingreso_no_nombra_la_cuenta_ajena_que_se_descarto()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);
        OutlookSessionConnectionCheck check = new(
            context.Service,
            _profile,
            context.ConfigurationStore,
            TimeSpan.FromSeconds(5));

        ConnectionProbeResult result = await check
            .CheckAsync(new EmailSettings(Account, true, SessionState: null, SessionCheckedAtUtc: null))
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.False(result.SessionAccountMismatch);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, result.Message, StringComparison.Ordinal);
    }
}
