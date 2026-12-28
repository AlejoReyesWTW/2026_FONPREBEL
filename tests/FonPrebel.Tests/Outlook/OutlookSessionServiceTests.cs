using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 (spec 0.73, S180): el motor de la trampilla, por su superficie pública con el doble del navegador.
/// La sesión activa de la cuenta configurada se anota en la base y en la bitácora sin abrir ventana; cualquier
/// otro estado va al camino manual (S180), la validación responde en segundo plano y el estado de la sesión
/// queda en la base con su hora.
/// </summary>
public sealed class OutlookSessionServiceTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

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

        // §2.30 r1-r2: abrió Edge con el perfil propio y no hizo falta nada a mano.
        Assert.True(context.Browser.Opened);
        // S180 (spec 0.73): con la sesión correcta no abre ventana visible ni pregunta nada.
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
    public async Task A_browser_failure_carrying_the_password_leaves_no_secret_in_any_log()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;

        // B2: una excepción del navegador que arrastra la contraseña guardada, aunque el motor ya no la teclea.
        context.Browser.OpenFailure =
            () => new InvalidOperationException($"fallo al abrir con {Secret}");

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);

        // La contraseña no queda en ninguna de las tres bitácoras; el motivo saneado sí, para el soporte.
        string execution = Join(context.ExecutionLogLines());
        string errors = Join(context.ErrorLogLines());
        string inconsistencies = Join(context.InconsistencyLogLines());

        Assert.DoesNotContain(Secret, execution, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, inconsistencies, StringComparison.Ordinal);
        Assert.Contains("fallo al abrir con ***", errors, StringComparison.Ordinal);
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
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        // S181: al terminar el ingreso, el nombre visible del buzón avala la cuenta configurada.
        context.Browser.SessionDisplayName = "Seguros Fonprebel";

        var firstService = context.ServiceFor(context.Browser, dialog);
        Task<OutlookSessionResult> first = firstService.EnsureSessionAsync();

        // La primera comprobación entra al camino manual y se queda esperando en la ventana visible.
        while (firstService.Status.Phase != OutlookSessionPhase.SigningIn)
        {
            await Task.Delay(50);
        }

        int opensWhileWaiting = context.Browser.OpenHeadlessModes.Count;
        Task<OutlookSessionResult> second = firstService.EnsureSessionAsync();

        await Task.Delay(200);

        // Mientras la primera espera, la segunda no abre otro navegador: espera su turno en el motor.
        Assert.False(second.IsCompleted);
        Assert.Equal(opensWhileWaiting, context.Browser.OpenHeadlessModes.Count);

        // La persona termina de iniciar sesión en la ventana y confirma: las dos comprobaciones terminan activas.
        context.Browser.OnInspect = () => context.Browser.Gate = OutlookBrowserGate.SessionActive;
        OutlookSessionResult firstResult = await first;
        OutlookSessionResult secondResult = await second;

        Assert.Equal(OutlookSessionOutcome.Active, firstResult.Outcome);
        Assert.Equal(OutlookSessionOutcome.Active, secondResult.Outcome);
    }

    /// <summary>S102/S180: la validación periódica abre en segundo plano y con la sesión activa no muestra ventana.</summary>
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
    /// S102/S180: la validación periódica no abre visible ni espera: si la sesión no está —ingreso, doble
    /// factor o pantalla sin reconocer— responde de inmediato que hace falta intervención y cierra el navegador.
    /// </summary>
    [Fact]
    public async Task Periodic_validation_returns_immediately_when_the_session_is_not_ready()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.TwoFactorRequired;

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

    private static string Join(string[] lines) => string.Join('\n', lines);
}
