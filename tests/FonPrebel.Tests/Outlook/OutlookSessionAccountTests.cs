using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r27 y r29 (spec 0.53, S150): la sesión que vale es la del correo configurado. Al comprobar la conexión,
/// el motor lee con qué cuenta está iniciada la sesión de su propio perfil; si es otra, la descarta y vuelve a
/// entrar con la configurada; si es la misma, no vuelve a entrar; si no se puede leer, no se descarta nada y la
/// cuenta queda desconocida (nunca se supone la configurada).
/// </summary>
public sealed class OutlookSessionAccountTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    [Fact]
    public async Task S150_una_sesion_de_otra_cuenta_se_descarta_y_se_ingresa_con_la_cuenta_configurada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignedInAccount = OtherAccount;
        List<OutlookSessionStatus> statuses = new();
        context.Service.StatusChanged += (_, status) => statuses.Add(status);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);

        // §2.30 r27: la sesión ajena se descarta y se vuelve a entrar con la cuenta configurada.
        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, context.Browser.ReceivedAccount);
        Assert.Equal(Secret, context.Browser.ReceivedPassword);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);

        // El aviso de sesión ajena es observable para la pantalla y la bitácora, y nunca nombra la cuenta ajena.
        Assert.Contains(
            statuses,
            status => string.Equals(status.Message, OutlookSessionService.ForeignSessionNotice, StringComparison.Ordinal));
        string log = Join(context.ExecutionLogLines());
        Assert.Contains(OutlookSessionService.ForeignSessionNotice, log, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S150_una_sesion_de_la_misma_cuenta_no_se_descarta_ni_vuelve_a_ingresar()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignedInAccount = Account.ToUpperInvariant();

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.DoesNotContain(
            OutlookSessionService.ForeignSessionNotice,
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task S150_una_cuenta_desconocida_no_se_descarta_ni_se_supone_la_configurada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignedInAccount = null;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        // No se puede leer con certeza: no se descarta la sesión ni se inventa la cuenta.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Null(((IOutlookSessionAccountReporter)context.Service).SignedInAccount);
    }

    [Fact]
    public async Task S150_la_comprobacion_de_la_sesion_en_la_base_reporta_la_cuenta_leida_de_la_sesion()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignedInAccount = Account;

        await context.Service.EnsureSessionAsync();

        Assert.Equal(Account, ((IOutlookSessionAccountReporter)context.Service).SignedInAccount);
    }

    [Theory]
    [InlineData("seguros.fonprebel@ejemplo.test", "seguros.fonprebel@ejemplo.test", true, false)]
    [InlineData(" SEGUROS.FONPREBEL@ejemplo.test ", "seguros.fonprebel@ejemplo.test", true, false)]
    [InlineData("cuenta.anterior@ejemplo.test", "seguros.fonprebel@ejemplo.test", false, true)]
    [InlineData(null, "seguros.fonprebel@ejemplo.test", false, false)]
    [InlineData("   ", "seguros.fonprebel@ejemplo.test", false, false)]
    public void S150_la_comparacion_de_cuentas_ignora_mayusculas_y_espacios_y_no_inventa_cuenta(
        string? reported,
        string configured,
        bool expectedMatch,
        bool expectedForeign)
    {
        Assert.Equal(expectedMatch, OutlookSessionAccountRules.Matches(reported, configured));
        Assert.Equal(expectedForeign, OutlookSessionAccountRules.IsForeign(reported, configured));
    }

    [Theory]
    [InlineData("Fonprebel Seguros <seguros.fonprebel@ejemplo.test>", "seguros.fonprebel@ejemplo.test")]
    [InlineData("Cuenta: cuenta.anterior@ejemplo.test", "cuenta.anterior@ejemplo.test")]
    [InlineData("Bandeja de entrada", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void S150_el_correo_se_extrae_del_texto_visible_de_la_cuenta_y_sin_correo_no_se_inventa(
        string? text,
        string? expected)
    {
        Assert.Equal(expected, OutlookSessionAccountRules.EmailIn(text));
    }

    [Fact]
    public void S150_los_selectores_de_la_cuenta_y_del_De_cubren_el_DOM_real_de_Outlook()
    {
        string[] account = OutlookAccountSelectors.SessionAccountMarkers;
        string[] from = OutlookAccountSelectors.ComposerFromMarkers;

        Assert.Contains("#OwaMeControl", account);
        Assert.Contains(account, selector => selector.Contains("data-automationid", StringComparison.Ordinal));
        Assert.Contains(account, selector => selector.Contains("aria-label", StringComparison.Ordinal));

        Assert.Contains(from, selector => selector.Contains("data-automationid", StringComparison.Ordinal));
        Assert.Contains(from, selector => selector.Contains("aria-label=\"From\"", StringComparison.Ordinal));
        Assert.Contains(from, selector => selector.Contains("aria-label=\"De\"", StringComparison.Ordinal));
    }

    private static string Join(string[] lines) => string.Join('\n', lines);
}
