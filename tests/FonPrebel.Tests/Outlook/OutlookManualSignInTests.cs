using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S180 (T127, spec 0.73): la regla única del camino de sesión y su detección por <b>botón de confirmación</b>
/// con la <b>identidad oficial</b> del menú de la cuenta (<c>#mectrl_currentAccount_secondary</c>, el DOM real
/// que capturó el analista). Con la sesión activa de la cuenta configurada —registrada, o leída del menú de la
/// cuenta al arrancar el flujo— todo sigue en segundo plano, sin ventana; con <b>cualquier otro estado</b>
/// —sesión de otra cuenta, pantalla de ingreso, doble factor, pantalla sin reconocer— la aplicación muestra el
/// <b>modal de confirmación</b>, abre Edge <b>visible</b> en Outlook y <b>espera sin tope de tiempo</b>, con
/// sondeos cada ~2 segundos. Cuando la página ya es el buzón, pregunta «¿Ya iniciaste sesión con …?» con
/// Sí/No; tras el «Sí» <b>valida de inmediato</b> leyendo la identidad del menú: coincide ⇒ registra la
/// cuenta, deja la sesión ACTIVA y cierra Edge; es otra cuenta o no se pudo leer ⇒ avisa y sigue esperando.
/// Nada del contenido de la página decide nada; nada se teclea solo.
/// </summary>
public sealed class OutlookManualSignInTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    // ------------------------------------------------------------------
    // El camino manual: apertura visible, aviso, espera sin tope y detección por el botón con validación.
    // ------------------------------------------------------------------

    [Fact]
    public async Task S180_ingreso_pendiente_abre_visible_pregunta_y_con_el_si_valida_y_cierra()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        // El buzón sin identidad legible al arrancar: no se acepta sola — camino manual; al llegar acá la
        // aplicación pregunta y el analista confirma.
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // Tras el «Sí», la lectura del menú de la cuenta avala la cuenta configurada.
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

        OutlookSessionService service = context.ServiceFor(context.Browser, dialog);
        OutlookSessionResult result = await service.EnsureSessionAsync();

        // Dos preguntas: el modal de confirmación antes de abrir y la pregunta del buzón.
        Assert.Equal(2, dialog.RequestCount);
        Assert.Contains(OutlookSessionService.ManualSignInQuestionPrefix, dialog.LastMessage, StringComparison.Ordinal);
        Assert.Contains(Account, dialog.LastMessage, StringComparison.Ordinal);
        Assert.Equal(2, context.Browser.MenuReadCalls);
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);

        // Miró en segundo plano y reabrió VISIBLE para el ingreso manual; nunca teclea credenciales ni descarta.
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.True(context.Browser.Disposed);

        // La cuenta quedó registrada y la sesión marcada ACTIVA.
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
        Assert.Equal(Account, ((IOutlookSessionAccountReporter)service).SignedInAccount);

        // El aviso para el analista llegó con el texto exacto.
        Assert.Contains(
            OutlookSessionService.ManualSignInWaitNotice,
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task S180_con_el_si_y_otra_cuenta_en_el_menú_no_cierra_avisa_y_sigue_esperando()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // El analista dice Sí, pero el menú de la cuenta sigue mostrando la otra cuenta: no se confía.
        context.Browser.MenuIdentity = OtherAccount;
        bool firstInspect = true;
        context.Browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            context.Browser.WindowClosed = true;
        };

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // No se cerró por el «Sí»: la aplicación avisó y siguió esperando hasta que la ventana se cerró.
        Assert.Equal(2, dialog.RequestCount);
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(
            OutlookSessionService.WindowClosedBeforeSignInMessage,
            result.Message);
        Assert.Contains(
            "La sesión abierta es de otra cuenta",
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
        Assert.Contains(
            $"sigue esperando a que entres con {Account}",
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);

        // La cuenta configurada no quedó registrada: la sesión que hay no es la suya.
        Assert.Null(await context.ReadRegisteredSessionAccountAsync());
        Assert.Equal(EmailSessionState.CADUCADA, (await context.ReadEmailAsync()).SessionState);
    }

    [Fact]
    public async Task S180_con_el_si_y_la_identidad_ilegible_no_cierra_avisa_y_sigue_esperando()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // El menú no dejó leer la identidad: tampoco se confía — aviso y la espera sigue.
        context.Browser.MenuIdentity = null;
        bool firstInspect = true;
        context.Browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            context.Browser.WindowClosed = true;
        };

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        Assert.Equal(2, dialog.RequestCount);
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Contains(
            "No se pudo comprobar la cuenta de la sesión",
            Join(context.ExecutionLogLines()),
            StringComparison.Ordinal);
        Assert.Null(await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S180_sesion_de_otra_cuenta_va_al_camino_manual_sin_descartar_ni_ingresar_solo()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = OtherAccount;
        bool firstInspect = true;
        context.Browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            context.Browser.WindowClosed = true;
        };

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // El menú de la cuenta muestra la ajena: no se acepta sola — camino manual; aquí la ventana se cerró.
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(OtherAccount, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S180_el_doble_factor_se_completa_en_la_ventana_y_un_clic_de_confirmar_sigue()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.TwoFactorRequired;
        context.Browser.MenuIdentity = Account;
        // La persona completa la verificación en la ventana: la página pasa a ser el buzón.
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

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // La espera del doble factor ya no la hace el motor con su espera antigua: la persona la completa en
        // la ventana visible y un clic de «Sí» —avalado por el menú de la cuenta— continúa.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.False(context.Browser.Waited);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
    }

    [Fact]
    public async Task S180_pantalla_sin_reconocer_tambien_va_al_camino_manual_visible()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.Unknown;
        context.Browser.MenuIdentity = Account;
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

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.SignInCalls);
    }

    [Fact]
    public async Task S180_el_reingreso_usa_el_mismo_camino_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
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

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync(mode: OutlookSessionMode.Renew);

        // El reingreso no descarta ni automatiza nada: abre visible y espera la confirmación del analista.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S180_el_reingreso_con_la_sesion_ya_correcta_no_abre_ventana()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync(mode: OutlookSessionMode.Renew);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(0, dialog.RequestCount);
    }

    [Fact]
    public async Task S180_la_espera_no_tiene_tope_y_se_puede_cancelar()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        using CancellationTokenSource cancellation = new();
        cancellation.CancelAfter(TimeSpan.FromSeconds(3));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => context.ServiceFor(context.Browser, dialog).EnsureSessionAsync(cancellation.Token));

        // Sondeó varias veces (~2 segundos entre sondeos) sin rendirse por un tope de tiempo, sin preguntar
        // nada mientras la página sigue siendo de ingreso.
        Assert.True(context.Browser.WindowOpenCheckCalls >= 2);
        Assert.Equal(1, dialog.RequestCount);
        Assert.True(context.Browser.Disposed);

        // Cancelar no es un intento fallido: la sesión no queda marcada en la base.
        Assert.Null((await context.ReadEmailAsync()).SessionState);
    }

    // ------------------------------------------------------------------
    // La página decide por el elemento dedicado del menú de la cuenta; el contenido no acepta nada.
    // ------------------------------------------------------------------

    [Fact]
    public async Task S180_mientras_la_pagina_es_de_ingreso_o_2fa_no_se_pregunta_nada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.TwoFactorRequired;
        context.Browser.WindowClosed = true;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // La única pregunta fue el modal previo a abrir la ventana: en la espera, con la página de 2FA,
        // no se propone nada.
        Assert.Equal(1, dialog.RequestCount);
        Assert.Equal(OutlookSessionService.ManualSignInDialogMessage, dialog.LastMessage);
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task S180_la_sesion_activa_con_la_cuenta_configurada_en_el_menu_se_acepta_sin_ventana()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        // El elemento dedicado del menú de la cuenta muestra la cuenta configurada; sin registro que avale,
        // la aplicación pregunta antes de mirar, pero la ventana visible jamás se abre.
        context.Browser.MenuIdentity = Account;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.Equal(1, dialog.RequestCount);
        Assert.Equal(1, context.Browser.MenuReadCalls);
        Assert.Contains("ya estaba activa", result.Message, StringComparison.Ordinal);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.Equal(Account, await context.ReadRegisteredSessionAccountAsync());
    }

    [Fact]
    public async Task S180_con_la_cuenta_registrada_que_aval_la_sesion_correcta_es_todo_silencio()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // La cuenta registrada es la configurada: se acepta sin ventana, sin modal y sin leer el menú.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, dialog.RequestCount);
        Assert.Equal(0, context.Browser.MenuReadCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
    }

    [Fact]
    public async Task S180_la_sesion_activa_con_otro_correo_en_el_menu_va_al_camino_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = OtherAccount;
        context.Browser.WindowClosed = true;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // El menú muestra la ajena: no se acepta sola — camino manual; aquí la ventana se cerró sin entrar.
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(0, context.Browser.DiscardCalls);
        Assert.Contains("usuario@dominio", Join(context.ExecutionLogLines()), StringComparison.Ordinal);
        Assert.DoesNotContain(OtherAccount, Join(context.ExecutionLogLines()), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // El modal de confirmación antes de abrir el navegador.
    // ------------------------------------------------------------------

    [Fact]
    public async Task S180_sin_aval_de_la_cuenta_registrada_el_modal_aparece_antes_de_abrir_el_navegador()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = false };
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // Preguntó antes de abrir nada y, al cancelar, no se abrió ninguna ventana.
        Assert.Equal(1, dialog.RequestCount);
        Assert.Equal(OutlookSessionService.ManualSignInDialogTitle, dialog.LastTitle);
        Assert.Equal(OutlookSessionService.ManualSignInDialogMessage, dialog.LastMessage);
        Assert.Equal(0, context.Browsers.Created);
        Assert.False(context.Browser.Opened);
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(OutlookSessionService.ManualSignInCancelledMessage, result.Message);

        // Nada cambió en la base: la cancelación no marca la sesión.
        Assert.Null((await context.ReadEmailAsync()).SessionState);
        Assert.Equal(0, context.Browser.SignInCalls);
    }

    [Fact]
    public async Task S180_al_continuar_despues_del_modal_se_abre_edge_y_se_espera_el_ingreso_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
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

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        Assert.Equal(2, dialog.RequestCount);
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(new[] { true, false }, context.Browser.OpenHeadlessModes);
        Assert.True(context.Browser.Opened);
    }

    [Fact]
    public async Task S180_con_sesion_caducada_y_cuenta_registrada_el_modal_se_muestra_antes_de_la_ventana()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        RecordingConfirmationDialog dialog = new() { Response = false };
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // La cuenta registrada avala la cuenta, pero la sesión ya no está: el modal pide confirmación
        // antes de abrir la ventana visible.
        Assert.Equal(1, dialog.RequestCount);
        Assert.False(context.Browser.OpenedVisible);
        Assert.Equal(OutlookSessionService.ManualSignInCancelledMessage, result.Message);
    }

    [Fact]
    public async Task S180_con_la_sesion_ya_correcta_no_se_muestra_ningun_modal()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(Account);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // Guard: la sesión correcta sigue siendo silenciosa — ni ventana ni pregunta.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, dialog.RequestCount);
        Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
    }

    [Fact]
    public async Task S180_la_validacion_nunca_muestra_el_modal_ni_abre_ventana()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync(mode: OutlookSessionMode.Validation);

        // Guard S174/S180: la validación corre en segundo plano y no pregunta nada.
        Assert.Equal(OutlookSessionOutcome.VerificationRequired, result.Outcome);
        Assert.Equal(0, dialog.RequestCount);
        Assert.Equal(new[] { true }, context.Browser.OpenHeadlessModes);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.Equal(0, context.Browser.SignInCalls);
    }

    // ------------------------------------------------------------------
    // El aviso visible mientras espera.
    // ------------------------------------------------------------------

    [Fact]
    public async Task S180_mientras_espera_la_pantalla_recibe_el_aviso_del_ingreso_manual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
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
        List<OutlookSessionStatus> statuses = new();
        OutlookSessionService service = context.ServiceFor(context.Browser, dialog);
        service.StatusChanged += (_, status) => statuses.Add(status);

        await service.EnsureSessionAsync();

        Assert.Contains(
            statuses,
            status => status.Phase == OutlookSessionPhase.SigningIn
                && status.Message == OutlookSessionService.ManualSignInWaitNotice);
    }

    // ------------------------------------------------------------------
    // El camino manual funciona sin contraseña utilizable: la persona la escribe en la ventana.
    // ------------------------------------------------------------------

    [Fact]
    public async Task S180_sin_contrasena_utilizable_el_camino_manual_funciona_igual()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, password: null);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.MenuIdentity = Account;

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync();

        // Sin contraseña guardada el motor igual abre el navegador y va al camino manual: la persona
        // escribe sus credenciales en la ventana y confirma con el botón.
        Assert.True(context.Browser.Opened);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
    }

    private static string Join(string[] lines) => string.Join('\n', lines);
}

/// <summary>
/// Doble del diálogo modal de confirmación para el motor de sesión: registra cada pregunta —título y
/// mensaje— y responde lo que la prueba fija, sin abrir ventanas.
/// </summary>
public sealed class RecordingConfirmationDialog : IConfirmationDialog
{
    /// <summary>Respuesta que devuelve el diálogo cuando no hay cola; por omisión el analista confirma.</summary>
    public bool Response { get; set; } = true;

    /// <summary>
    /// Respuestas en orden —primero el modal de confirmación, después cada pregunta del buzón—; agotada la
    /// cola, vale <see cref="Response"/>.
    /// </summary>
    public Queue<bool> Responses { get; } = new();

    /// <summary>Cantidad de veces que se pidió confirmación.</summary>
    public int RequestCount { get; private set; }

    /// <summary>Título de la última pregunta.</summary>
    public string LastTitle { get; private set; } = string.Empty;

    /// <summary>Mensaje de la última pregunta.</summary>
    public string LastMessage { get; private set; } = string.Empty;

    public bool Confirm(string title, string message)
    {
        RequestCount++;
        LastTitle = title;
        LastMessage = message;

        return Responses.Count > 0 ? Responses.Dequeue() : Response;
    }

    public void Acknowledge(string title, string message)
    {
        // El camino manual no usa avisos informativos; el doble lo registra igual por completitud.
        AcknowledgeCount++;
    }

    /// <summary>Cantidad de avisos informativos mostrados; el camino manual no los usa.</summary>
    public int AcknowledgeCount { get; private set; }
}
