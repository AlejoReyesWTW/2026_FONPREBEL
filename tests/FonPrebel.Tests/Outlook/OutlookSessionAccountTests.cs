using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S166 (T113, spec 0.61): la app registra con qué cuenta inició sesión en su perfil propio de Edge (clave
/// <c>Outlook.SessionAccount</c>). Al comprobar la sesión: sin cuenta registrada, o con la registrada distinta
/// de la configurada, la sesión guardada se descarta (cookies y almacenamiento del sitio; nunca el perfil
/// completo ni el Edge personal) y se vuelve a entrar con la cuenta configurada; con la registrada igual se
/// usa la sesión sin pedir nada. Todo ingreso con éxito registra la cuenta con la que se entró. La decisión
/// no depende de leer el DOM: la lectura del DOM quedó como diagnóstico de apoyo (S166, enmascarado).
/// </summary>
public sealed class OutlookSessionAccountTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    [Fact]
    public async Task S166_sin_cuenta_registrada_la_sesion_activa_no_se_acepta_se_ingresa_y_se_registra()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);

        // La sesión que estaba abierta no se puede garantizar: se descarta y se entra con la configurada.
        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, context.Browser.ReceivedAccount);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);

        // El ingreso con éxito deja registrada la cuenta con la que se entró.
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
    public async Task S166_cuenta_registrada_distinta_se_descarta_y_se_vuelve_a_ingresar_con_la_configurada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, context.Browser.ReceivedAccount);

        // La sesión nueva quedó registrada con la cuenta configurada.
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S166_un_ingreso_con_exito_registra_la_cuenta_con_la_que_se_inicio_la_sesion()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
        Assert.Equal(Account, ((IOutlookSessionAccountReporter)context.Service).SignedInAccount);
    }

    [Fact]
    public async Task S166_renovar_descarta_la_sesion_registrada_y_vuelve_a_entrar_con_la_configurada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync(mode: OutlookSessionMode.Renew);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, context.Browser.ReceivedAccount);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
        Assert.Contains(
            OutlookSessionService.RenewSessionNotice,
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task S166_la_bitacora_nunca_nombra_la_cuenta_ajena_ni_la_contrasena()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        await context.Service.EnsureSessionAsync();

        string log = Join(context.ExecutionLogLines());
        string errors = Join(context.ErrorLogLines());

        Assert.Contains(OutlookSessionService.ForeignSessionNotice, log, StringComparison.Ordinal);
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
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired);

        OutlookSessionResult result = await context.Service
            .EnsureSessionAsync(mode: OutlookSessionMode.Validation)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.VerificationRequired, result.Outcome);
        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.False(context.Browser.Waited);

        // Sin ingreso consumado, la cuenta registrada sigue siendo la anterior.
        Assert.Equal(OtherAccount, await context.ReadRegisteredSessionAccountAsync());
    }

    /// <summary>
    /// S166/S177 (spec 0.70): cuando después del descarte la ventana sigue con una sesión abierta, el motor
    /// cierra la sesión de Microsoft una sola vez; si aun así la sesión vuelve a aparecer —la sesión de
    /// Windows la abre por SSO—, el resultado falla sin ingresar y la sesión queda Caducada.
    /// </summary>
    [Fact]
    public async Task S166_si_tras_descartar_la_sesion_sigue_abierta_el_resultado_falla_sin_ingresar()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // Tras el descarte la ventana sigue mostrando una sesión activa: no hay pantalla de ingreso.
        context.Browser.OnDiscard = () => context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // S177: el cierre de sesión de Microsoft tampoco la rompe —la sesión de Windows la vuelve a abrir.
        context.Browser.SignOutGate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        // El doble mantiene la pantalla: el descarte y el cierre no la cambian en este caso de prueba.
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(1, context.Browser.SignOutCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.CADUCADA, (await context.ReadEmailAsync()).SessionState);
    }

    /// <summary>
    /// S175 (spec 0.68) y S177 (spec 0.70): cuando después del descarte —y del cierre de sesión de
    /// Microsoft que S177 añade— la ventana sigue con una sesión abierta, el diagnóstico dice qué se vio
    /// —título enmascarado, sólo el dominio, sin la cuenta ni rutas ni parámetros— y acompaña al motivo que
    /// llega a la tarjeta, en el mismo formato «Se vio: …» del diagnóstico de S174.
    /// </summary>
    [Fact]
    public async Task S175_si_tras_el_descarte_sigue_la_sesion_activa_el_diagnostico_dice_que_se_vio()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.OnDiscard = () => context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // S177: el cierre de sesión de Microsoft tampoco la rompe —la sesión de Windows la vuelve a abrir.
        context.Browser.SignOutGate = OutlookBrowserGate.SessionActive;
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.SessionActive,
            "Bandeja de seguros.fonprebel@ejemplo.test",
            "https://outlook.cloud.microsoft/mail/?auth=2",
            []);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);

        Assert.Contains("Se vio: título «Bandeja de usuario@dominio»", result.Message, StringComparison.Ordinal);
        Assert.Contains("sitio outlook.cloud.microsoft", result.Message, StringComparison.Ordinal);
        Assert.Contains("ninguno de los marcadores esperados", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("auth=2", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", result.Message, StringComparison.Ordinal);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("cuenta de Windows de este equipo", log, StringComparison.Ordinal);
        Assert.Contains("se vio título «Bandeja de usuario@dominio»", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, log, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // S179 (T126, spec 0.72): con la sesión activa y sin cuenta registrada que la avale —sin registro o
    // con una registrada distinta—, la app lee la cuenta de la página de Outlook (marcadores y barrido del
    // contenido, mejor esfuerzo) y acepta la sesión si la página muestra la cuenta configurada, sin
    // descartar ni pedir credenciales; si muestra una sola cuenta distinta sigue el descarte, y si no se
    // pudo leer nada, el camino prudente de siempre. La bitácora enmascara cualquier correo.
    // ------------------------------------------------------------------

    [Fact]
    public async Task S179_sesion_activa_sin_registro_y_la_pagina_muestra_la_cuenta_configurada_se_acepta()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // La página de Outlook muestra la cuenta configurada (marcadores y barrido del contenido).
        context.Browser.PageAccountEmails.Add(Account);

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
    public async Task S179_sesion_activa_sin_registro_y_la_pagina_muestra_otra_cuenta_sigue_el_descarte()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.PageAccountEmails.Add(OtherAccount);
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        // Una sola cuenta distinta de la configurada: sesión ajena — el camino de siempre.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S179_sesion_activa_sin_registro_y_la_pagina_sin_correos_sigue_el_camino_prudente()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // La página no muestra ningún correo: no se inventa nada — camino prudente de siempre.
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.DiscardCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S179_cuenta_registrada_distinta_y_la_pagina_muestra_la_configurada_se_acepta()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.PageAccountEmails.Add(Account);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        // La página muestra la cuenta configurada: la sesión se acepta y se registra la cuenta nueva.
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
    public async Task S179_la_bitacora_de_la_lectura_de_la_pagina_nunca_escribe_un_correo_completo()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.PageAccountEmails.Add(OtherAccount);
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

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
    public async Task S179_el_reingreso_abre_la_ventana_visible_desde_la_primera_apertura()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        await context.Service.EnsureSessionAsync(mode: OutlookSessionMode.Renew);

        // La primera apertura es visible y la reapertura tras el descarte también: el analista ve el proceso.
        Assert.Equal(new[] { false, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.OpenedHeadlessCount);
        Assert.Equal(2, context.Browser.OpenedVisibleCount);
    }

    [Fact]
    public async Task S179_envio_y_validacion_mantienen_la_primera_apertura_en_segundo_plano()
    {
        // S102: el envío sigue abriendo en segundo plano; visible sólo si hace falta 2FA.
        using (OutlookTestContext context = new())
        {
            await context.SetEmailAsync(Account, Secret);
            context.Browser.Gate = OutlookBrowserGate.LoginRequired;
            context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

            await context.Service.EnsureSessionAsync();

            Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
            Assert.Equal(0, context.Browser.OpenedVisibleCount);
        }

        // S102/S174: la validación periódica tampoco abre ventana visible.
        using (OutlookTestContext context = new())
        {
            await context.SetEmailAsync(Account, Secret);
            context.Browser.Gate = OutlookBrowserGate.LoginRequired;
            context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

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

    private static string Join(string[] lines) => string.Join('\n', lines);
}
