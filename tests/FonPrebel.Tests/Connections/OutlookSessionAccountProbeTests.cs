using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14 y §2.30 r29 (spec 0.53, S150): el botón «Comprobar conexión» nombra la cuenta con la que responde la
/// sesión de Outlook, no la configurada; si la sesión no pudo reportar su cuenta, la línea lo dice con
/// honestidad en vez de hacer pasar la configurada por la de la sesión.
/// </summary>
public sealed class OutlookSessionAccountProbeTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string SessionAccount = "cuenta.sesion@ejemplo.test";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    private readonly FakeOutlookSessionService _session = new();
    private readonly OutlookProfileLock _profile = new();
    private readonly OutlookSessionConnectionCheck _check;

    public OutlookSessionAccountProbeTests()
    {
        _check = new OutlookSessionConnectionCheck(_session, _profile);
    }

    [Fact]
    public async Task S150_la_sonda_nombra_la_cuenta_que_reporta_la_sesion_y_no_la_configurada()
    {
        _session.SignedInAccount = SessionAccount;
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Contains(SessionAccount, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("no se pudo leer", result.Message, StringComparison.Ordinal);
        Assert.Equal(
            "Responde: la sesión de Outlook ya estaba activa. (cuenta " + SessionAccount + ").",
            result.Message);
    }

    [Fact]
    public async Task S150_la_sonda_dice_la_verdad_cuando_la_sesion_no_reporta_su_cuenta()
    {
        _session.SignedInAccount = null;
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Contains("no se pudo leer la cuenta de la sesión", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.Equal(
            "Responde: la sesión de Outlook ya estaba activa. (no se pudo leer la cuenta de la sesión; " +
            "la configurada es " + Account + ").",
            result.Message);
    }

    [Fact]
    public async Task S150_la_sonda_con_el_motor_real_nombra_la_cuenta_leida_de_la_sesion()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, "Clave-De-Prueba-2026");
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignedInAccount = Account;
        OutlookSessionConnectionCheck check = new(context.Service, _profile, TimeSpan.FromSeconds(5));

        ConnectionProbeResult result = await check
            .CheckAsync(new EmailSettings(Account, true, SessionState: null, SessionCheckedAtUtc: null))
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Contains("(cuenta " + Account + ")", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("no se pudo leer", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S150_la_sonda_con_el_motor_real_no_nombra_la_cuenta_ajena_que_se_descarto()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, "Clave-De-Prueba-2026");
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignedInAccount = OtherAccount;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);
        OutlookSessionConnectionCheck check = new(context.Service, _profile, TimeSpan.FromSeconds(5));

        ConnectionProbeResult result = await check
            .CheckAsync(new EmailSettings(Account, true, SessionState: null, SessionCheckedAtUtc: null))
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, result.Message, StringComparison.Ordinal);
    }
}
