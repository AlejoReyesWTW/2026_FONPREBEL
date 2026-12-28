using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S166 (T113, spec 0.61): la app registra con qué cuenta inició sesión en su perfil propio de Edge (clave
/// <c>Outlook.SessionAccount</c>). Al comprobar la sesión: con la registrada igual a la configurada se usa la
/// sesión sin pedir nada; sin cuenta registrada que avale —o con la registrada distinta— la sesión activa sólo
/// se acepta cuando el elemento dedicado de la página muestra la cuenta configurada (S179/S180); en cualquier
/// otro caso el camino es el manual de S180 (modal de confirmación, ventana visible y espera), sin descartes
/// ni ingresos automatizados. La decisión de identidad no usa el barrido del texto: sólo el elemento dedicado.
/// </summary>
public sealed class OutlookSessionAccountTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    [Fact]
    public async Task S166_sin_cuenta_registrada_la_sesion_activa_no_se_acepta_a_ciegas_va_al_camino_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // S181: al abrir no hay nada legible que avale la sesión (ni menú, ni nombre del buzón); cuando la
        // persona termina de entrar en la ventana visible, el nombre del buzón corresponde a la cuenta.
        bool firstInspect = true;
        context.Browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            context.Browser.SessionDisplayName = "Seguros Fonprebel";
        };

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);

        // Sin aval de la cuenta registrada la sesión no se acepta a ciegas: camino manual, sin descartar
        // ni automatizar ingreso alguno.
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);

        // El camino manual deja registrada la cuenta con la que quedó la sesión.
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S166_cuenta_registrada_igual_a_la_configurada_usa_la_sesion_sin_volver_a_ingresar()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.Equal(Account, ((IOutlookSessionAccountReporter)context.Service).SignedInAccount);
    }

    [Fact]
    public async Task S166_cuenta_registrada_distinta_va_al_camino_manual_y_queda_la_configurada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = Account;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);

        // La página ya muestra la cuenta configurada: se acepta la sesión activa sin abrir ventana visible.
        Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);

        // La sesión nueva quedó registrada con la cuenta configurada.
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S166_la_sesion_confirmada_en_el_camino_manual_registra_la_cuenta_configurada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        // S181: al terminar el ingreso, el nombre visible del buzón avala la cuenta configurada.
        context.Browser.SessionDisplayName = "Seguros Fonprebel";
        // La persona termina de entrar: la página pasa a ser el buzón y el analista confirma con el botón.
        bool firstInspect = true;
        context.Browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            context.Browser.Gate = OutlookBrowserGate.SessionActive;
        };

        OutlookSessionService service = context.ServiceFor(context.Browser, dialog);
        OutlookSessionResult result = await service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
        Assert.Equal(Account, ((IOutlookSessionAccountReporter)service).SignedInAccount);
    }

    [Fact]
    public async Task S166_renovar_con_la_sesion_ya_de_la_cuenta_configurada_no_descarta_nada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync(mode: OutlookSessionMode.Renew);

        // La sesión activa ya es la de la cuenta configurada: se acepta sin abrir ventana ni descartar.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
    }

    [Fact]
    public async Task S166_la_bitacora_nunca_nombra_la_cuenta_ajena_ni_la_contrasena()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = OtherAccount;
        context.Browser.WindowClosed = true;

        await context.Service.EnsureSessionAsync();

        string log = Join(context.ExecutionLogLines());
        string errors = Join(context.ErrorLogLines());

        Assert.Contains("usuario@dominio", log, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, log, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S166_el_reingreso_en_validacion_corre_headless_y_si_pide_doble_factor_informa_sin_esperar()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context.Service
            .EnsureSessionAsync(mode: OutlookSessionMode.Validation)
            .WaitAsync(TimeSpan.FromSeconds(5));

        // La validación nunca abre ventana ni espera: con la sesión activa sin aval responde y cierra.
        Assert.Equal(OutlookSessionOutcome.VerificationRequired, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.False(context.Browser.Waited);

        // Sin ingreso consumado, la cuenta registrada sigue siendo la anterior.
        Assert.Equal(OtherAccount, await context.ReadRegisteredSessionAccountAsync());
    }

    // ------------------------------------------------------------------
    // S179 (T126, spec 0.72) ajustado a la detección endurecida de S180 (spec 0.73): con la sesión activa y
    // sin cuenta registrada que la avale, la app lee la identidad del elemento dedicado del control de cuenta
    // y acepta la sesión si muestra la cuenta configurada; el barrido del texto de la página nunca confirma.
    // ------------------------------------------------------------------

    [Fact]
    public async Task S179_sesion_activa_sin_registro_y_el_elemento_dedicado_muestra_la_configurada_se_acepta()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // El elemento dedicado del control de cuenta muestra la cuenta configurada.
        context.Browser.MenuIdentity = Account;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Contains("ya estaba activa", result.Message, StringComparison.Ordinal);

        // Se acepta sin descartar, sin aperturas nuevas y sin pedir credenciales.
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);

        // La cuenta queda registrada y la sesión marcada ACTIVA.
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
        Assert.Equal(Account, ((IOutlookSessionAccountReporter)context.Service).SignedInAccount);

        Assert.Contains(
            OutlookSessionService.SessionAlreadyActiveWithConfiguredAccountNotice,
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task S179_sesion_activa_sin_registro_y_el_elemento_dedicado_da_otra_cuenta_va_al_camino_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = OtherAccount;
        context.Browser.WindowClosed = true;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        // Una sola cuenta distinta de la configurada: no se acepta — camino manual; aquí la ventana se cerró.
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.CADUCADA, (await context.ReadEmailAsync()).SessionState);
    }

    [Fact]
    public async Task S179_sesion_activa_sin_registro_y_sin_identidad_legible_va_al_camino_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // La página no deja leer la identidad: no se inventa nada — camino manual; aquí la ventana se cerró.
        context.Browser.WindowClosed = true;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.CADUCADA, (await context.ReadEmailAsync()).SessionState);
    }

    [Fact]
    public async Task S179_cuenta_registrada_distinta_y_el_elemento_dedicado_muestra_la_configurada_se_acepta()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = Account;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        // El elemento dedicado muestra la cuenta configurada: la sesión se acepta y se registra la cuenta nueva.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
        Assert.Contains(
            OutlookSessionService.SessionAlreadyActiveWithConfiguredAccountNotice,
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task S179_la_bitacora_de_la_lectura_de_la_cuenta_nunca_escribe_un_correo_completo()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = OtherAccount;
        context.Browser.WindowClosed = true;

        await context.Service.EnsureSessionAsync();

        string log = Join(context.ExecutionLogLines());
        string errors = Join(context.ErrorLogLines());

        Assert.Contains("usuario@dominio", log, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, log, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S180_el_reingreso_con_sesion_ajena_abre_visible_solo_en_el_camino_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = OtherAccount;

        await context.ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync(mode: OutlookSessionMode.Renew);

        // La mirada corre en segundo plano; la ventana visible se abre sólo en el camino manual.
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(1, context.Browser.OpenedVisibleCount);
        Assert.Equal(2, dialog.RequestCount); // modal previo + la pregunta del buzón
    }

    [Fact]
    public async Task S180_envio_abre_visible_en_el_camino_manual_y_la_validacion_nunca()
    {
        // S180 (spec 0.73): el envío con la sesión no lista mira en segundo plano y abre la ventana visible
        // del camino manual; ya no automatiza el ingreso headless.
        using (OutlookTestContext context = new())
        {
            await context.SetEmailAsync(Account, Secret);
            RecordingConfirmationDialog dialog = new() { Response = true };
            context.Browser.Gate = OutlookBrowserGate.SessionActive;
            // S181: sin correo legible, el nombre visible del buzón avala la sesión.
            context.Browser.SessionDisplayName = "Jhonatan Pedraza";

            await context.ServiceFor(context.Browser, dialog).EnsureSessionAsync();

            Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
            Assert.Equal(1, context.Browser.OpenedHeadlessCount);
            Assert.Equal(1, context.Browser.OpenedVisibleCount);
            Assert.Equal(0, context.Browser.SignInCalls);
        }

        // S102/S174: la validación periódica tampoco abre ventana visible.
        using (OutlookTestContext context = new())
        {
            await context.SetEmailAsync(Account, Secret);
            context.Browser.Gate = OutlookBrowserGate.LoginRequired;

            await context.Service.EnsureSessionAsync(mode: OutlookSessionMode.Validation);

            Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
            Assert.Equal(0, context.Browser.OpenedVisibleCount);
        }
    }

    [Theory]
    [InlineData("seguros.fonprebel@ejemplo.test", "seguros.fonprebel@ejemplo.test", true, false)]
    [InlineData(" SEGUROS.FONPREBEL@ejemplo.test ", "seguros.fonprebel@ejemplo.test", true, false)]
    [InlineData("cuenta.anterior@ejemplo.test", "seguros.fonprebel@ejemplo.test", false, true)]
    [InlineData(null, "seguros.fonprebel@ejemplo.test", false, false)]
    [InlineData("   ", "seguros.fonprebel@ejemplo.test", false, false)]
    public void S166_la_comparacion_de_cuentas_ignora_mayusculas_y_espacios_y_no_inventa_cuenta(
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
    public void S166_el_correo_se_extrae_del_texto_visible_de_la_cuenta_y_sin_correo_no_se_inventa(
        string? text,
        string? expected)
    {
        Assert.Equal(expected, OutlookSessionAccountRules.EmailIn(text));
    }

    [Fact]
    public void S166_los_selectores_de_la_cuenta_y_del_De_cubran_el_DOM_real_de_Outlook()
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

    // ------------------------------------------------------------------
    // S181 (T129, spec 0.74): el nombre visible del buzón es la verificación de respaldo cuando el correo no
    // se puede leer del menú de la cuenta ni de las cookies.
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("Jhonatan Pedraza", "jhonatan.pedraza@ejemplo.test", true)]
    [InlineData("Viviana Nino", "viviana.nino@ejemplo.test", true)]
    [InlineData("Viviana Niño", "viviana.nino@ejemplo.test", true)]
    [InlineData("Jhonatan Pedraza", "viviana.nino@ejemplo.test", false)]
    [InlineData(null, "jhonatan.pedraza@ejemplo.test", false)]
    [InlineData("   ", "jhonatan.pedraza@ejemplo.test", false)]
    [InlineData("Jhonatan Pedraza", null, false)]
    [InlineData("Jhonatan Pedraza", "   ", false)]
    public void S181_el_nombre_visible_del_buzon_se_compara_con_el_usuario_del_correo_configurado(
        string? displayName,
        string? configured,
        bool expected)
    {
        Assert.Equal(expected, OutlookSessionAccountRules.MatchesDisplayName(displayName, configured));
    }

    [Fact]
    public async Task S181_con_la_cuenta_registrada_igual_pero_el_buzon_de_otra_cuenta_no_se_usa_esa_sesion()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // La cuenta registrada coincide con la configurada, pero el buzón abierto muestra OTRO nombre.
        context.Browser.SessionDisplayName = "Jhonatan Pedraza";

        OutlookSessionService service = context.ServiceFor(context.Browser, dialog);
        OutlookSessionResult result = await service.EnsureSessionAsync();

        // No se acepta esa sesión: se avisa en la bitácora y sigue el camino manual (ventana visible).
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Contains(
            "el buzón abierto no corresponde a la cuenta configurada",
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
        Assert.Equal(EmailSessionState.CADUCADA, (await context.ReadEmailAsync()).SessionState);
        Assert.Null(((IOutlookSessionAccountReporter)service).SignedInAccount);
    }

    [Theory]
    [InlineData("Email - Jhonatan Pedraza - Outlook", "Jhonatan Pedraza")]
    [InlineData("Correo: Edwin Madrid - Outlook", "Edwin Madrid")]
    [InlineData("Bandeja de entrada - Edwin Madrid - Outlook", "Edwin Madrid")]
    [InlineData("Outlook", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void S181_el_nombre_del_buzon_se_extrae_del_titulo_en_ingles_y_en_espanol(string? title, string? expected)
    {
        Assert.Equal(expected, OutlookSessionAccountRules.DisplayNameFromTitle(title));
    }

    private static string Join(string[] lines) => string.Join('\n', lines);
}
