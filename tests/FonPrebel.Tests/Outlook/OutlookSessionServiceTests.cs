using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r1-r6 y §2.29 «El correo y la sesión en la bitácora» (spec 0.31, S67): el motor de la trampilla.
/// Todo se prueba por la superficie pública de <see cref="Application.Services.OutlookSessionService"/> con el
/// doble del navegador: sesión ya activa, ingreso con cuenta y contraseña, doble factor avisado y esperado sin
/// tope, dos intentos, estado de la sesión en la base y las líneas de la bitácora de ejecución.
/// </summary>
public sealed class OutlookSessionServiceTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    /// <summary>Texto exacto del aviso del doble factor que la pantalla muestra (§2.30 r4).</summary>
    private const string TwoFactorNotice =
        "Outlook pide verificación en dos pasos: complétala en la ventana de Edge";

    [Fact]
    public async Task An_active_session_is_recorded_as_Activa_in_the_database_and_in_the_log()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        // S166: la sesión del perfil propio sólo se reutiliza cuando la cuenta registrada es la configurada.
        await context.WriteRegisteredSessionAccountAsync(Account);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        DateTime before = DateTime.UtcNow;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.True(result.SessionActive);
        Assert.Equal(0, result.FailedAttempts);

        // §2.30 r5: la sesión queda Activa en la base con el momento en que se comprobó.
        EmailSettings saved = await context.ReadEmailAsync();
        Assert.Equal(EmailSessionState.ACTIVA, saved.SessionState);
        Assert.NotNull(saved.SessionCheckedAtUtc);
        Assert.InRange(saved.SessionCheckedAtUtc!.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));

        // §2.30 r1-r2: abrió Edge con el perfil propio y no hizo falta teclear nada, ni cerrar el navegador a mano.
        Assert.True(context.Browser.Opened);
        // S102: el envío usa el perfil en segundo plano; con la sesión ya activa no abre ventana visible.
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.False(context.Browser.Waited);
        Assert.True(context.Browser.Disposed);

        // §2.29: el cambio de estado de la sesión deja su línea con la hora.
        string log = Join(context.ExecutionLogLines());
        Assert.Contains("Sesión de Outlook: Activa", log, StringComparison.Ordinal);
        Assert.Contains("comprobada a las", log, StringComparison.Ordinal);
        Assert.Empty(context.ErrorLogLines());
    }

    [Fact]
    public async Task Signing_in_completes_account_and_password_once_and_the_password_never_reaches_the_log()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.True(result.SessionActive);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, context.Browser.ReceivedAccount);
        Assert.Equal(Secret, context.Browser.ReceivedPassword);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.True(context.Browser.Disposed);
        // S102: el ingreso con credenciales guardadas se intenta en headless; no necesita ventana visible.
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("Ingreso a Outlook: intento 1 de 2", log, StringComparison.Ordinal);
        Assert.Contains("resultado correcto", log, StringComparison.Ordinal);
        Assert.Contains("Sesión de Outlook: Activa", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        Assert.Empty(context.ErrorLogLines());
    }

    [Fact]
    public async Task Two_factor_is_announced_and_logged_and_finishes_when_the_session_becomes_active()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired);
        List<OutlookSessionStatus> statuses = new();
        context.Service.StatusChanged += (_, status) => statuses.Add(status);

        Task<OutlookSessionResult> running = context.Service.EnsureSessionAsync();

        // El analista completa la verificación en la ventana de Edge: el código nunca pasa por la aplicación.
        await context.Browser.WaitStarted.Task;
        context.Browser.SessionSignal.SetResult(true);
        OutlookSessionResult result = await running;

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);

        // §2.30 r6: la espera del doble factor no cuenta como intento de ingreso.
        Assert.Equal(0, result.FailedAttempts);
        Assert.True(context.Browser.Waited);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        // S102: si el headless pide 2FA, recién ahí se reabre Edge visible para la intervención humana.
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(1, context.Browser.OpenedVisibleCount);

        // §2.30 r4: el aviso es observable para la pantalla y dice qué hacer.
        OutlookSessionStatus notice = Assert.Single(statuses, status => status.Phase == OutlookSessionPhase.TwoFactorPending);
        Assert.Equal(TwoFactorNotice, notice.Message);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("verificación en dos pasos", log, StringComparison.Ordinal);
        Assert.Contains("completada por el analista", log, StringComparison.Ordinal);
        Assert.Contains("Sesión de Outlook: Activa", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_open_window_already_asking_for_verification_waits_without_typing_credentials_or_counting_an_attempt()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.TwoFactorRequired;

        Task<OutlookSessionResult> running = context.Service.EnsureSessionAsync();
        await context.Browser.WaitStarted.Task;
        context.Browser.SessionSignal.SetResult(true);
        OutlookSessionResult result = await running;

        // §2.30 r4 y r6 (S74): la verificación pendiente no teclea credenciales ni cuenta como intento.
        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, result.FailedAttempts);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.True(context.Browser.Waited);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(1, context.Browser.OpenedVisibleCount);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("verificación en dos pasos", log, StringComparison.Ordinal);
        Assert.Contains("completada por el analista", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_failed_attempts_leave_the_session_Caducada_logged_and_the_result_Failed()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.Rejected, OutlookSignInOutcome.Rejected);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        // §2.30 r6: dos intentos y el resultado Fallido para que la tanda se detenga.
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.False(result.SessionActive);
        Assert.Equal(2, result.FailedAttempts);
        Assert.Equal(2, context.Browser.SignInCalls);
        Assert.True(context.Browser.Disposed);
        Assert.Equal(OutlookSessionPhase.Expired, context.Service.Status.Phase);

        EmailSettings saved = await context.ReadEmailAsync();
        Assert.Equal(EmailSessionState.CADUCADA, saved.SessionState);
        Assert.NotNull(saved.SessionCheckedAtUtc);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("Ingreso a Outlook: intento 1 de 2 fallido", log, StringComparison.Ordinal);
        Assert.Contains("Ingreso a Outlook: intento 2 de 2 fallido", log, StringComparison.Ordinal);
        Assert.Contains("dos intentos fallidos", log, StringComparison.Ordinal);
        Assert.Contains("Sesión de Outlook: Caducada", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_attempt_is_retried_once_and_the_second_attempt_leaves_the_session_activa()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.Rejected, OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, result.FailedAttempts);
        Assert.Equal(2, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("Ingreso a Outlook: intento 1 de 2 fallido", log, StringComparison.Ordinal);
        Assert.Contains("Ingreso a Outlook: intento 2 de 2 con resultado correcto", log, StringComparison.Ordinal);
        Assert.DoesNotContain("Sesión de Outlook: Caducada", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_two_factor_wait_that_ends_without_a_session_counts_as_a_failed_attempt()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired, OutlookSignInOutcome.SignedIn);
        context.Browser.EnqueueWait(false);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, result.FailedAttempts);
        Assert.Equal(2, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("terminó sin una sesión activa", log, StringComparison.Ordinal);
        Assert.Contains("Ingreso a Outlook: intento 2 de 2 con resultado correcto", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_while_outlook_asks_for_two_factor_closes_the_browser_and_propagates()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired);
        using CancellationTokenSource cancellation = new();

        Task<OutlookSessionResult> running = context.Service.EnsureSessionAsync(cancellation.Token);
        await context.Browser.WaitStarted.Task;
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        Assert.True(context.Browser.Disposed);

        // Cancelar no es un intento fallido: la sesión no queda Caducada en la base.
        Assert.Null((await context.ReadEmailAsync()).SessionState);
    }

    [Fact]
    public async Task Without_an_active_email_the_browser_is_not_opened_and_the_result_is_NotConfigured()
    {
        using OutlookTestContext context = new();

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.NotConfigured, result.Outcome);
        Assert.False(result.SessionActive);
        Assert.Equal(0, context.Browsers.Created);
        Assert.False(context.Browser.Opened);
        Assert.Equal(OutlookSessionPhase.Unavailable, context.Service.Status.Phase);
    }

    [Fact]
    public async Task An_active_email_without_a_saved_password_is_CredentialsUnavailable_and_does_not_open_the_browser()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, password: null);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.CredentialsUnavailable, result.Outcome);
        Assert.False(result.SessionActive);
        Assert.Equal(0, context.Browsers.Created);
        Assert.False(context.Browser.Opened);
    }

    [Fact]
    public async Task A_browser_failure_carrying_the_password_leaves_no_secret_in_any_log()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;

        // B2: una excepción del navegador que arrastra lo tecleado, como el mensaje «fallo al ingresar con …».
        context.Browser.SignInFailure =
            password => new InvalidOperationException($"fallo al ingresar con {password}");

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);

        // La contraseña no queda en ninguna de las tres bitácoras; el motivo saneado sí, para el soporte.
        string execution = Join(context.ExecutionLogLines());
        string errors = Join(context.ErrorLogLines());
        string inconsistencies = Join(context.InconsistencyLogLines());

        Assert.DoesNotContain(Secret, execution, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, inconsistencies, StringComparison.Ordinal);
        Assert.Contains("fallo al ingresar con ***", errors, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), errors, StringComparison.Ordinal);
    }

    /// <summary>
    /// §2.14 y §2.30: la sonda de conexión puede pedir la sesión mientras otra comprobación o una tanda de
    /// envío ya la está pidiendo. Sólo una comprobación de sesión corre a la vez para no abrir dos ventanas de
    /// Edge sobre el mismo perfil: la segunda espera su turno y luego comprueba con su propio navegador.
    /// </summary>
    [Fact]
    public async Task Two_concurrent_session_checks_do_not_open_two_browsers_at_the_same_time()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired);

        Task<OutlookSessionResult> first = context.Service.EnsureSessionAsync();
        await context.Browser.WaitStarted.Task;
        Task<OutlookSessionResult> second = context.Service.EnsureSessionAsync();

        await Task.Delay(200);

        Assert.Equal(1, context.Browsers.Created);
        Assert.False(second.IsCompleted);

        context.Browser.SessionSignal.SetResult(true);
        OutlookSessionResult firstResult = await first;
        OutlookSessionResult secondResult = await second;

        Assert.Equal(OutlookSessionOutcome.Active, firstResult.Outcome);
        Assert.Equal(OutlookSessionOutcome.Active, secondResult.Outcome);
        Assert.Equal(2, context.Browsers.Created);
    }

    /// <summary>S102: la validación periódica abre en segundo plano y con la sesión activa no muestra ventana.</summary>
    [Fact]
    public async Task Periodic_validation_opens_headless_and_never_a_visible_window()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        // S166: con la cuenta registrada igual a la configurada, la sesión activa se reutiliza sin ingreso.
        await context.WriteRegisteredSessionAccountAsync(Account);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;

        OutlookSessionResult result = await context.Service.EnsureSessionAsync(mode: OutlookSessionMode.Validation);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.True(context.Browser.Disposed);
    }

    /// <summary>
    /// S102: la validación periódica no abre visible ni espera 2FA: si el headless lo pide, responde de
    /// inmediato que hace falta verificación y cierra el navegador.
    /// </summary>
    [Fact]
    public async Task Periodic_validation_returns_immediately_when_two_factor_is_required_without_visible_or_wait()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.TwoFactorRequired);

        OutlookSessionResult result = await context.Service
            .EnsureSessionAsync(mode: OutlookSessionMode.Validation)
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(OutlookSessionOutcome.VerificationRequired, result.Outcome);
        Assert.False(result.SessionActive);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.False(context.Browser.Waited);
        Assert.False(context.Browser.WaitStarted.Task.IsCompleted);
        Assert.True(context.Browser.Disposed);
        Assert.Null((await context.ReadEmailAsync()).SessionState);
    }

    /// <summary>S102: una pantalla de 2FA abierta en headless también responde de inmediato, sin teclear ni esperar.</summary>
    [Fact]
    public async Task Periodic_validation_on_a_two_factor_screen_does_not_sign_in_or_wait()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.TwoFactorRequired;

        OutlookSessionResult result = await context.Service
            .EnsureSessionAsync(mode: OutlookSessionMode.Validation)
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(OutlookSessionOutcome.VerificationRequired, result.Outcome);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.False(context.Browser.Waited);
        Assert.Equal(1, context.Browser.OpenedHeadlessCount);
        Assert.Equal(0, context.Browser.OpenedVisibleCount);
        Assert.True(context.Browser.Disposed);
    }

    private static string Join(string[] lines) => string.Join('\n', lines);
}
