using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// §2.30 r1-r6 (spec 0.31, S67): motor de la sesión de Outlook por Microsoft Edge. Abre Edge con el perfil
/// propio y persistente, comprueba si la sesión ya está activa, completa la cuenta y la contraseña guardadas
/// (cifradas con DPAPI), avisa y espera el doble factor sin tope de tiempo, reintenta una vez y deja el estado
/// de la sesión (<see cref="EmailSessionState.ACTIVA"/> o <see cref="EmailSessionState.CADUCADA"/>) anotado en
/// la base local con su hora.
/// </summary>
/// <remarks>
/// <para>
/// El navegador es una dependencia de esta clase (<see cref="IOutlookBrowserFactory"/>): los selectores y
/// Playwright viven en <c>Infrastructure/Outlook</c> y las pruebas de la suite usan un doble, así que aquí no
/// hay nada que abra una ventana de verdad.
/// </para>
/// <para>
/// La contraseña sólo viaja hacia <see cref="IOutlookBrowser.SignInAsync"/>; nunca se registra, ni siquiera en
/// el mensaje de una excepción (§2.29 r3, §2.10). El código de verificación en dos pasos no pasa por esta
/// clase: lo escribe el analista en la ventana de Edge (§2.30 r4).
/// </para>
/// </remarks>
public sealed class OutlookSessionService : IOutlookSessionService
{
    /// <summary>§2.30 r6: dos intentos de ingreso como máximo.</summary>
    public const int MaxSignInAttempts = 2;

    /// <summary>§2.30 r4: texto exacto del aviso del doble factor que la pantalla muestra al analista.</summary>
    public const string TwoFactorNotice =
        "Outlook pide verificación en dos pasos: complétala en la ventana de Edge";

    /// <summary>Texto cuando no hay correo activo configurado (§2.9.3 r2).</summary>
    public const string NotConfiguredMessage =
        "Para ingresar a Outlook debe configurar un correo en Configuración.";

    /// <summary>Texto cuando el correo activo no tiene una contraseña utilizable en este perfil de Windows.</summary>
    public const string CredentialsUnavailableMessage =
        "El correo activo no tiene una contraseña utilizable: hay que escribirla de nuevo en Configuración.";

    /// <summary>Texto cuando Outlook no quedó con sesión activa después de los dos intentos.</summary>
    public const string FailedMessage =
        "Outlook no quedó con la sesión activa después de dos intentos: el envío de correos se detiene.";

    /// <summary>Texto cuando Edge u Outlook no se pudieron usar por una falla del navegador.</summary>
    public const string UnavailableMessage = "No se pudo comprobar la sesión de Outlook en Edge.";

    private readonly IEmailCredentialService _credentials;
    private readonly IOutlookBrowserFactory _browserFactory;
    private readonly ILogger<OutlookSessionService> _logger;

    private readonly SemaphoreSlim _sessionGate = new(1, 1);

    private OutlookSessionStatus _status = OutlookSessionStatus.Idle;

    public OutlookSessionService(
        IEmailCredentialService credentials,
        IOutlookBrowserFactory browserFactory,
        ILogger<OutlookSessionService> logger)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(browserFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _credentials = credentials;
        _browserFactory = browserFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public OutlookSessionStatus Status => Volatile.Read(ref _status);

    /// <inheritdoc />
    public event EventHandler<OutlookSessionStatus>? StatusChanged;

    /// <inheritdoc />
    public async Task<OutlookSessionResult> EnsureSessionAsync(CancellationToken cancellationToken = default)
    {
        // Sólo una comprobación de sesión corre a la vez: ahora la sonda de conexión puede pedirla junto a una
        // tanda de envío o a un clic manual, y dos ventanas de Edge sobre el mismo perfil se estorban.
        await _sessionGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await EnsureSessionAsyncCore(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    /// <summary>Abre el navegador y deja la sesión comprobada, con el permiso de un solo intento a la vez.</summary>
    private async Task<OutlookSessionResult> EnsureSessionAsyncCore(CancellationToken cancellationToken)
    {
        EmailLoginResult login = await _credentials
            .ReadActiveLoginAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!login.Succeeded
            || string.IsNullOrWhiteSpace(login.Account)
            || string.IsNullOrEmpty(login.Password))
        {
            return WithoutCredentials(login);
        }

        // El motor copia las referencias sólo mientras dura la comprobación: la contraseña no sale de aquí ni
        // se guarda en ningún campo de la clase.
        string account = login.Account;
        string password = login.Password;

        try
        {
            return await RunAsync(account, password, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // §2.30: al cancelar se cierra el navegador (lo hace el `await using` de RunAsync) y la cancelación
            // sigue su camino. No se anota nada en la base: cancelar no es un intento fallido.
            throw;
        }
        catch (Exception exception)
        {
            string detail = Sanitize(exception, password);

            // B2: nunca se pasa el objeto excepción crudo a la bitácora —su mensaje puede traer la contraseña—;
            // se registra sólo el texto saneado y el tipo, que no son secretos (§2.29 r3, §2.10).
            _logger.LogError(
                "No se pudo comprobar la sesión de Outlook en Edge ({Tipo:l}): {Motivo:l}",
                exception.GetType().Name,
                detail);
            Publish(OutlookSessionPhase.Unavailable, UnavailableMessage);

            return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, UnavailableMessage);
        }
    }

    /// <summary>Camino sin credenciales: no se abre el navegador ni se toca el estado de la sesión.</summary>
    private OutlookSessionResult WithoutCredentials(EmailLoginResult login)
    {
        if (string.IsNullOrWhiteSpace(login.Account))
        {
            _logger.LogWarning("Ingreso a Outlook: no hay correo activo configurado; no se abre el navegador.");
            Publish(OutlookSessionPhase.Unavailable, NotConfiguredMessage);

            return new OutlookSessionResult(OutlookSessionOutcome.NotConfigured, 0, NotConfiguredMessage);
        }

        // El registro de credenciales ya explicó el motivo (contraseña ausente o no descifrable en este perfil).
        _logger.LogWarning("Ingreso a Outlook: el correo activo no tiene una contraseña utilizable; no se abre el navegador.");
        Publish(OutlookSessionPhase.Unavailable, CredentialsUnavailableMessage);

        return new OutlookSessionResult(OutlookSessionOutcome.CredentialsUnavailable, 0, CredentialsUnavailableMessage);
    }

    /// <summary>Abre el navegador, comprueba la sesión y, si hace falta, ingresa con las credenciales.</summary>
    private async Task<OutlookSessionResult> RunAsync(string account, string password, CancellationToken cancellationToken)
    {
        await using IOutlookBrowser browser = _browserFactory.Create();

        Publish(OutlookSessionPhase.Checking, "Comprobando la sesión de Outlook en Edge.");
        await browser.OpenAsync(cancellationToken).ConfigureAwait(false);

        OutlookBrowserGate gate = await browser.InspectAsync(cancellationToken).ConfigureAwait(false);

        if (gate == OutlookBrowserGate.Unknown)
        {
            LogUnrecognizedScreen(browser, "al abrir Outlook");
        }

        if (gate == OutlookBrowserGate.SessionActive)
        {
            _logger.LogInformation(
                "Ingreso a Outlook: la ventana de Edge ya tenía la sesión iniciada; no hizo falta teclear la contraseña.");

            return await ActivateAsync(failedAttempts: 0, "La sesión de Outlook ya estaba activa.", cancellationToken)
                .ConfigureAwait(false);
        }

        if (gate == OutlookBrowserGate.TwoFactorRequired
            && await WaitForTwoFactorAsync(browser, cancellationToken).ConfigureAwait(false))
        {
            // §2.30 r6: la espera que el analista resuelve en Edge no cuenta como intento de ingreso.
            return await ActivateAsync(
                    failedAttempts: 0,
                    "La sesión de Outlook quedó activa después de la verificación en dos pasos.",
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return await SignInAsync(browser, account, password, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>§2.30 r3 y r6: completa usuario y contraseña, con un reintento si el primero no deja sesión.</summary>
    private async Task<OutlookSessionResult> SignInAsync(
        IOutlookBrowser browser,
        string account,
        string password,
        CancellationToken cancellationToken)
    {
        int failedAttempts = 0;

        while (failedAttempts < MaxSignInAttempts)
        {
            int attempt = failedAttempts + 1;

            Publish(
                OutlookSessionPhase.SigningIn,
                $"Ingresando a Outlook: intento {attempt} de {MaxSignInAttempts}.");

            _logger.LogInformation(
                "Ingreso a Outlook: intento {Intento} de {Total}.",
                attempt,
                MaxSignInAttempts);

            OutlookSignInOutcome outcome = await browser
                .SignInAsync(account, password, cancellationToken)
                .ConfigureAwait(false);

            if (outcome == OutlookSignInOutcome.SignedIn)
            {
                _logger.LogInformation(
                    "Ingreso a Outlook: intento {Intento} de {Total} con resultado correcto; la sesión quedó activa.",
                    attempt,
                    MaxSignInAttempts);

                return await ActivateAsync(
                        failedAttempts,
                        "La sesión de Outlook quedó activa.",
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (outcome == OutlookSignInOutcome.TwoFactorRequired)
            {
                if (await WaitForTwoFactorAsync(browser, cancellationToken).ConfigureAwait(false))
                {
                    // §2.30 r6: el analista completó el doble factor; esta espera no cuenta como intento.
                    return await ActivateAsync(
                            failedAttempts,
                            "La sesión de Outlook quedó activa después de la verificación en dos pasos.",
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                _logger.LogWarning(
                    "Ingreso a Outlook: intento {Intento} de {Total} fallido — la verificación en dos pasos " +
                    "terminó sin una sesión activa.",
                    attempt,
                    MaxSignInAttempts);

                failedAttempts++;

                continue;
            }

            _logger.LogWarning(
                "Ingreso a Outlook: intento {Intento} de {Total} fallido — Outlook no aceptó las credenciales y " +
                "no quedó una sesión activa.",
                attempt,
                MaxSignInAttempts);
            LogUnrecognizedScreen(browser, $"intento {attempt} sin sesión activa");

            failedAttempts++;
        }

        LogUnrecognizedScreen(browser, "dos intentos fallidos");

        // §2.30 r6: tras dos intentos fallidos la sesión queda Caducada en la base y el resultado es Fallido para
        // que la tanda de envío se detenga y el lote quede reanudable.
        await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);
        _logger.LogWarning(
            "Ingreso a Outlook: dos intentos fallidos; la sesión queda Caducada y el envío de correos se detiene.");

        return new OutlookSessionResult(OutlookSessionOutcome.Failed, failedAttempts, FailedMessage);
    }

    /// <summary>
    /// §2.30 r4: avisa que Outlook pide doble factor, lo registra y espera a que el analista lo complete en
    /// Edge. La espera no tiene tope de tiempo: sólo termina cuando hay sesión activa, cuando Outlook vuelve a
    /// pedir el ingreso o cuando se cancela.
    /// </summary>
    private async Task<bool> WaitForTwoFactorAsync(IOutlookBrowser browser, CancellationToken cancellationToken)
    {
        _logger.LogWarning(
            "{Aviso:l}. La corrida espera sin tope de tiempo hasta que se complete o se cancele.",
            TwoFactorNotice);
        Publish(OutlookSessionPhase.TwoFactorPending, TwoFactorNotice);

        bool active = await browser.WaitForSessionAsync(cancellationToken).ConfigureAwait(false);

        if (active)
        {
            _logger.LogInformation(
                "Verificación en dos pasos completada por el analista: la sesión de Outlook quedó activa.");

            return true;
        }

        _logger.LogWarning("La verificación en dos pasos terminó sin una sesión activa en Outlook.");
        LogUnrecognizedScreen(browser, "la verificación en dos pasos terminó sin sesión activa");

        return false;
    }

    /// <summary>
    /// §2.29 y §2.30 r15 (S75): cuando la pantalla no se reconoce o el ingreso falla, la bitácora dice qué
    /// pantalla se vio —título y dirección ya saneados por el navegador— sin contraseña, códigos ni consulta.
    /// </summary>
    private void LogUnrecognizedScreen(IOutlookBrowser browser, string context)
    {
        if (browser is IOutlookScreenDiagnostics { LastScreen: { } screen })
        {
            _logger.LogWarning(
                "Pantalla de Outlook no reconocida: título «{Titulo:l}», dirección {Direccion:l} (estado {Estado:l}; {Contexto:l}).",
                screen.Title,
                screen.Url,
                screen.StateLabel,
                context);
        }
    }

    /// <summary>Anota la sesión Activa en la base y publica el estado para la pantalla.</summary>
    private async Task<OutlookSessionResult> ActivateAsync(
        int failedAttempts,
        string message,
        CancellationToken cancellationToken)
    {
        await MarkSessionAsync(EmailSessionState.ACTIVA, cancellationToken).ConfigureAwait(false);

        return new OutlookSessionResult(OutlookSessionOutcome.Active, failedAttempts, message);
    }

    /// <summary>
    /// §2.30 r5: cada comprobación anota el estado de la sesión con su hora en la base local y deja la línea en
    /// la bitácora de ejecución (§2.29 «El correo y la sesión en la bitácora»).
    /// </summary>
    private async Task MarkSessionAsync(EmailSessionState state, CancellationToken cancellationToken)
    {
        DateTime checkedAtUtc = DateTime.UtcNow;
        string label = state == EmailSessionState.ACTIVA ? "Activa" : "Caducada";
        string time = checkedAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        ConfigurationWriteResult write = await _credentials
            .UpdateSessionStateAsync(state, checkedAtUtc, cancellationToken)
            .ConfigureAwait(false);

        if (write.Succeeded)
        {
            _logger.LogInformation("Sesión de Outlook: {Estado:l}, comprobada a las {Hora:l}.", label, time);
        }
        else
        {
            // La base no guardó el estado: la corrida sigue con lo que vio en Edge, pero la bitácora lo dice.
            _logger.LogWarning(
                "Sesión de Outlook: {Estado:l}, comprobada a las {Hora:l}, pero no se pudo anotar en la base local ({Resultado}).",
                label,
                time,
                write.Outcome);
        }

        Publish(
            state == EmailSessionState.ACTIVA ? OutlookSessionPhase.Active : OutlookSessionPhase.Expired,
            state == EmailSessionState.ACTIVA
                ? $"Sesión de Outlook: Activa, comprobada a las {time}."
                : $"Sesión de Outlook: Caducada, comprobada a las {time}.");
    }

    /// <summary>Publica el estado observable: primero la instantánea y después el aviso a la pantalla.</summary>
    private void Publish(OutlookSessionPhase phase, string message)
    {
        OutlookSessionStatus status = new(phase, message, DateTime.UtcNow);

        Volatile.Write(ref _status, status);
        StatusChanged?.Invoke(this, status);
    }

    /// <summary>
    /// Quita la contraseña del texto de una excepción antes de que llegue a la bitácora: una falla de
    /// Playwright no debe arrastrar el secreto a <c>errores.log</c> (§2.29 r3).
    /// </summary>
    private static string Sanitize(Exception exception, string password)
    {
        string message = exception.Message;

        return string.IsNullOrEmpty(password)
            ? message
            : message.Replace(password, "***", StringComparison.Ordinal);
    }
}
