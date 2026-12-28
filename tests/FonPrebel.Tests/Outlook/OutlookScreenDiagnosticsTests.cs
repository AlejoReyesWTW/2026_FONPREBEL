using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.29 y §2.30 r15 (spec 0.33, S75): cuando la pantalla no se reconoce o el ingreso falla, la bitácora de
/// ejecución anota qué pantalla se vio —estado reconocido, título y dirección sin parámetros de consulta— sin
/// contenido del correo, sin contraseña y sin códigos. Lo que se prueba aquí es la lógica pura de la dirección y
/// lo que el motor de sesión escribe con el doble del navegador que expone el diagnóstico opcional; la lectura
/// real de título y dirección en Edge queda para la validación manual.
/// </summary>
public sealed class OutlookScreenDiagnosticsTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    [Theory]
    [InlineData("https://outlook.office.com/mail/", "outlook.office.com/mail/")]
    [InlineData("https://login.microsoftonline.com/common/resume?ctx=abc&code=123", "login.microsoftonline.com/common/resume")]
    [InlineData("https://outlook.office.com/mail/?state=secreto#anchor", "outlook.office.com/mail/")]
    [InlineData("https://usuario:clave@outlook.office.com/mail/?token=xyz", "outlook.office.com/mail/")]
    [InlineData("/mail/?x=1", "/mail/")]
    public void The_address_is_kept_without_characteristic_scheme_query_or_fragment(string url, string expected)
    {
        Assert.Equal(expected, OutlookScreenSnapshot.SanitizeUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_address_is_described_without_inventing_one(string? url)
    {
        Assert.Equal(OutlookScreenSnapshot.EmptyUrl, OutlookScreenSnapshot.SanitizeUrl(url));
    }

    [Fact]
    public void The_screen_description_sanitises_the_address_and_the_title()
    {
        OutlookScreenSnapshot screen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "  Compruebe   su\nidentidad  ",
            "https://login.microsoftonline.com/common/resume?ctx=secreto&code=123456#frag");

        Assert.Equal(OutlookBrowserGate.Unknown, screen.Gate);
        Assert.Equal("Compruebe su identidad", screen.Title);
        Assert.Equal("login.microsoftonline.com/common/resume", screen.Url);
        Assert.DoesNotContain("?", screen.Url, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto", screen.Url, StringComparison.Ordinal);
        Assert.DoesNotContain("123456", screen.Url, StringComparison.Ordinal);
        Assert.DoesNotContain("frag", screen.Url, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_title_and_a_very_long_title_stay_short_and_readable()
    {
        OutlookScreenSnapshot empty = OutlookScreenSnapshot.Create(OutlookBrowserGate.Unknown, "   ", null);
        OutlookScreenSnapshot longTitle = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.LoginRequired,
            new string('x', 300),
            "https://outlook.office.com/mail/");

        Assert.Equal(OutlookScreenSnapshot.EmptyTitle, empty.Title);
        Assert.Equal(OutlookScreenSnapshot.EmptyUrl, empty.Url);
        Assert.True(longTitle.Title.Length <= OutlookScreenSnapshot.MaxTitleLength);
        Assert.EndsWith("…", longTitle.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_screen_when_the_check_opens_leaves_its_title_and_clean_address_in_the_log()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        DiagnosticOutlookBrowser browser = new()
        {
            Gate = OutlookBrowserGate.Unknown,
            LastScreen = OutlookScreenSnapshot.Create(
                OutlookBrowserGate.Unknown,
                "Microsoft account",
                "https://login.microsoftonline.com/common/resume?ctx=SECRETO123&code=999999"),
        };
        // S180: el motor ya no automatiza el ingreso; la persona cerró la ventana sin entrar.
        browser.WindowClosed = true;

        OutlookSessionResult result = await context.ServiceFor(browser).EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(0, browser.SignInCalls);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("Pantalla de Outlook no reconocida", log, StringComparison.Ordinal);
        Assert.Contains("título «Microsoft account»", log, StringComparison.Ordinal);
        Assert.Contains("dirección login.microsoftonline.com/common/resume", log, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETO123", log, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx=", log, StringComparison.Ordinal);
        Assert.DoesNotContain("code=", log, StringComparison.Ordinal);
        Assert.DoesNotContain("999999", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_screen_is_logged_even_when_the_sign_in_then_works()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        DiagnosticOutlookBrowser browser = new()
        {
            Gate = OutlookBrowserGate.Unknown,
            LastScreen = OutlookScreenSnapshot.Create(
                OutlookBrowserGate.Unknown,
                "Outlook",
                "https://outlook.office.com/mail/inbox?state=privado"),
        };
        // S180: la persona deja la sesión en la ventana visible y confirma con el botón; el bucle espera
        // a que la página sea el buzón (la primera inspección abre el flujo, la segunda ya es la espera).
        browser.MenuIdentity = Account;
        bool firstInspect = true;
        browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            browser.Gate = OutlookBrowserGate.SessionActive;
        };

        OutlookSessionResult result = await context
            .ServiceFor(browser, new RecordingConfirmationDialog { Response = true })
            .EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, browser.SignInCalls);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("Pantalla de Outlook no reconocida", log, StringComparison.Ordinal);
        Assert.Contains("título «Outlook»", log, StringComparison.Ordinal);
        Assert.Contains("dirección outlook.office.com/mail/inbox", log, StringComparison.Ordinal);
        Assert.DoesNotContain("privado", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S180_con_la_pantalla_de_ingreso_y_la_ventana_cerrada_no_hay_intentos_y_el_motivo_es_claro()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        DiagnosticOutlookBrowser browser = new()
        {
            Gate = OutlookBrowserGate.LoginRequired,
            LastScreen = OutlookScreenSnapshot.Create(
                OutlookBrowserGate.LoginRequired,
                "Iniciar sesión",
                "https://login.live.com/oauth20_authorize.srf?client_id=secreto&username=cuenta"),
        };
        // S180: el motor ya no automatiza el ingreso; la persona cerró la ventana antes de entrar.
        browser.WindowClosed = true;

        OutlookSessionResult result = await context
            .ServiceFor(browser, new RecordingConfirmationDialog { Response = true })
            .EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(0, browser.SignInCalls);
        Assert.Equal(OutlookSessionService.WindowClosedBeforeSignInMessage, result.Message);

        string log = Join(context.ExecutionLogLines());
        Assert.DoesNotContain("client_id", log, StringComparison.Ordinal);
        Assert.DoesNotContain("username", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S180_la_espera_que_arranca_en_pantalla_sin_reconocer_deja_el_diagnostico()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        DiagnosticOutlookBrowser browser = new()
        {
            Gate = OutlookBrowserGate.Unknown,
            LastScreen = OutlookScreenSnapshot.Create(
                OutlookBrowserGate.Unknown,
                "Compruebe su identidad",
                "https://login.microsoftonline.com/common/resume?sso_reload=true"),
        };
        // S180: la verificación en dos pasos se completa en la ventana visible y el analista confirma.
        browser.MenuIdentity = Account;
        bool firstInspect = true;
        browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            browser.Gate = OutlookBrowserGate.SessionActive;
        };

        OutlookSessionResult result = await context
            .ServiceFor(browser, new RecordingConfirmationDialog { Response = true })
            .EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(0, result.FailedAttempts);
        Assert.Equal(0, browser.SignInCalls);

        string log = Join(context.ExecutionLogLines());
        Assert.Contains("Pantalla de Outlook no reconocida", log, StringComparison.Ordinal);
        Assert.Contains("título «Compruebe su identidad»", log, StringComparison.Ordinal);
        Assert.Contains("dirección login.microsoftonline.com/common/resume", log, StringComparison.Ordinal);
        Assert.DoesNotContain("sso_reload", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    private static string Join(string[] lines) => string.Join('\n', lines);

    /// <summary>
    /// Doble del navegador que además expone el diagnóstico opcional de la última pantalla vista. El doble de
    /// siempre (<see cref="FakeOutlookBrowser"/>) no lo implementa y sigue funcionando igual.
    /// </summary>
    private sealed class DiagnosticOutlookBrowser :
        IOutlookBrowser,
        IOutlookScreenDiagnostics,
        IOutlookManualSignInMonitor,
        IOutlookSessionAccountIdentityReader
    {
        public OutlookBrowserGate Gate { get; set; } = OutlookBrowserGate.Unknown;

        public OutlookScreenSnapshot? LastScreen { get; set; }

        /// <summary>S180/S181: la identidad que el elemento dedicado del menú de la cuenta muestra.</summary>
        public string? MenuIdentity { get; set; }

        /// <inheritdoc />
        public Task<string?> ReadSignedInAccountIdentityAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(MenuIdentity);
        }

        public Queue<OutlookSignInOutcome> Outcomes { get; } = new();

        public Queue<bool> Watches { get; } = new();

        /// <summary>S180: cambia la pantalla entre sondeos, como la dejaría la persona al entrar.</summary>
        public Action? OnInspect { get; set; }

        /// <summary>S180: la ventana del camino manual se cerró antes de entrar.</summary>
        public bool WindowClosed { get; set; }

        public int SignInCalls { get; private set; }

        public bool Waited { get; private set; }

        public bool Disposed { get; private set; }

        public Task OpenAsync(CancellationToken cancellationToken = default, bool headless = false)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.CompletedTask;
        }

        public Task<OutlookBrowserGate> InspectAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OnInspect?.Invoke();

            return Task.FromResult(Gate);
        }

        /// <inheritdoc />
        public Task<bool> IsWindowOpenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(!WindowClosed);

        public Task<OutlookSignInOutcome> SignInAsync(
            string account,
            string password,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SignInCalls++;

            return Task.FromResult(
                Outcomes.Count > 0 ? Outcomes.Dequeue() : OutlookSignInOutcome.SignedIn);
        }

        public Task<bool> WaitForSessionAsync(CancellationToken cancellationToken = default)
        {
            Waited = true;

            return Task.FromResult(Watches.Count > 0 && Watches.Dequeue());
        }

        public Task<OutlookSendResult> SendEmailAsync(
            OutlookEmailMessage message,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OutlookSendResult.Failed("El doble del diagnóstico no envía correos."));

        /// <summary>S150: el doble del diagnóstico no lee la cuenta de la sesión: la cuenta es desconocida.</summary>
        public Task<string?> GetSignedInAccountAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        /// <summary>S150: el doble del diagnóstico no descarta ninguna sesión.</summary>
        public Task DiscardSessionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            Disposed = true;

            return ValueTask.CompletedTask;
        }
    }

}
