using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S137/T83: reloj de las pruebas que manejan <c>PlaywrightOutlookBrowser</c> con el doble de página
/// (<see cref="FakeOutlookPageState"/>). El guion de éxito del envío gasta entre 30 y 80 ms de reloj real
/// —cada sondeo del motor es un <c>Task.Delay</c> que espera turno del pool—, así que un plazo de paso de
/// 180-300 ms deja dos o tres veces de margen: con la suite completa en paralelo el mismo guion se retrasa,
/// el plazo vence antes de tiempo y el envío devuelve un motivo que la prueba no esperaba («Outlook no abrió
/// el compositor del correo.» en vez de «Outlook no habilitó el botón «Enviar».»).
/// </summary>
/// <remarks>
/// El estado del doble no es el problema: <see cref="FakeOutlookPageState"/> y <see cref="FakeOutlookBrowser"/>
/// guardan su guion en campos de instancia y no tienen ningún campo estático mutable, así que dos pruebas en
/// paralelo no pueden pisarse (lo fijan las pruebas de aislamiento de <c>OutlookRecipientSendTests</c>). El
/// plazo de abajo da veinte veces de margen y no cambia lo que cada prueba comprueba: las que esperan un plazo
/// lo siguen esperando, sólo que con holgura.
/// </remarks>
internal static class OutlookSendTestClock
{
    /// <summary>Plazo de cada paso del envío: 1500 ms en vez de 180-500 ms.</summary>
    public const int StepMilliseconds = 1500;

    /// <summary>Sondeo entre intentos, el mismo de siempre: 1 ms.</summary>
    public const int PollMilliseconds = 1;
}

/// <summary>
/// §2.30 r1-r6 (spec 0.31): doble del navegador. Ninguna prueba de la suite abre Edge de verdad: este doble
/// anota lo que el motor le pidió y responde lo que la prueba preparó, igual que lo haría la ventana real.
/// S177 (spec 0.70): también implementa el cierre de sesión de Microsoft, para que las pruebas preparen
/// lo que la ventana muestra después del cierre (el ingreso, otra vez sesión activa, o un cierre fallido).
/// </summary>
internal sealed class FakeOutlookBrowser : IOutlookBrowser, IOutlookScreenDiagnostics, IOutlookMicrosoftSignOut, IOutlookSessionPageAccountReader
{
    private readonly Queue<OutlookSignInOutcome> _signInOutcomes = new();
    private readonly Queue<bool> _waitResults = new();
    private readonly Queue<OutlookSendResult> _sendResults = new();

    /// <summary>Lo que la ventana muestra al abrir Outlook web.</summary>
    public OutlookBrowserGate Gate { get; set; } = OutlookBrowserGate.LoginRequired;

    /// <summary>
    /// S150: la cuenta que la ventana reporta como iniciada; nula es «no se pudo leer» (nunca la configurada).
    /// </summary>
    public string? SignedInAccount { get; set; }

    /// <summary>S150: cuántas veces el motor pidió descartar la sesión guardada en el perfil propio.</summary>
    public int DiscardCalls { get; private set; }

    /// <summary>S150: se ejecuta al descartar la sesión, por si la prueba quiere preparar el estado siguiente.</summary>
    public Action? OnDiscard { get; set; }

    /// <summary>S177: cuántas veces el motor pidió cerrar la sesión de Microsoft; una operación pide una sola.</summary>
    public int SignOutCalls { get; private set; }

    /// <summary>S177: se ejecuta al cerrar la sesión de Microsoft, por si la prueba quiere cambiar la pantalla.</summary>
    public Action? OnSignOut { get; set; }

    /// <summary>
    /// S177: el estado que el cierre de sesión de Microsoft deja en la ventana; por omisión, la pantalla de
    /// ingreso (como pasa de verdad cuando el cierre rompe la firma silenciosa). Nulo simula un cierre que
    /// no se pudo hacer; <see cref="OutlookBrowserGate.SessionActive"/> simula la sesión de Windows que
    /// volvió a abrir el buzón a pesar del cierre.
    /// </summary>
    public OutlookBrowserGate? SignOutGate { get; set; } = OutlookBrowserGate.LoginRequired;

    /// <summary>Se completa cuando el motor entra a esperar el doble factor (§2.30 r4).</summary>
    public TaskCompletionSource<bool> WaitStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Lo completa la prueba cuando el analista termina el doble factor en la ventana de Edge.</summary>
    public TaskCompletionSource<bool> SessionSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Opened { get; private set; }

    /// <summary>S102: cuántas veces se abrió en segundo plano (headless).</summary>
    public int OpenedHeadlessCount { get; private set; }

    /// <summary>S102: cuántas veces se abrió con ventana visible.</summary>
    public int OpenedVisibleCount { get; private set; }

    /// <summary>S102: verdadero si alguna apertura fue headless.</summary>
    public bool OpenedHeadless => OpenedHeadlessCount > 0;

    /// <summary>S102: verdadero si alguna apertura fue visible.</summary>
    public bool OpenedVisible => OpenedVisibleCount > 0;

    /// <summary>S102: modo pedido en cada apertura, en orden.</summary>
    public List<bool> OpenHeadlessModes { get; } = [];

    public int SignInCalls { get; private set; }

    public string? ReceivedAccount { get; private set; }

    public string? ReceivedPassword { get; private set; }

    public bool Waited { get; private set; }

    public bool Disposed { get; private set; }

    /// <summary>Correos que el servicio pidió enviar, en orden, con su destinatario, asunto, cuerpo y adjunto.</summary>
    public List<OutlookEmailMessage> SentMessages { get; } = [];

    public int SendCalls { get; private set; }

    /// <summary>Se ejecuta dentro del envío, antes de devolver el resultado: sirve para mirar la base en ese instante.</summary>
    public Action<OutlookEmailMessage>? OnSend { get; set; }

    /// <summary>Resultado a medida de un envío; nulo usa la cola de <see cref="EnqueueSend"/> o «enviado».</summary>
    public Func<OutlookEmailMessage, OutlookSendResult>? SendHandler { get; set; }

    /// <summary>
    /// Envío a medida que puede esperar sin bloquear un hilo: lo usa la prueba del arriendo del perfil (S69).
    /// Nulo usa <see cref="SendHandler"/>, la cola de <see cref="EnqueueSend"/> o «enviado».
    /// </summary>
    public Func<OutlookEmailMessage, CancellationToken, Task<OutlookSendResult>>? SendAsyncHandler { get; set; }

    /// <summary>
    /// Falla a pedido dentro del ingreso; recibe la contraseña para poder armar un mensaje que la incluya, como
    /// una excepción de Playwright que arrastra lo tecleado (B2).
    /// </summary>
    public Func<string, Exception?>? SignInFailure { get; set; }

    /// <summary>
    /// S168: falla a pedido al abrir Edge, como lo hace el lanzamiento real cuando otra ventana de Edge
    /// usa el perfil (el proceso muere al instante y Playwright lanza la excepción).
    /// </summary>
    public Func<Exception?>? OpenFailure { get; set; }

    /// <summary>Se ejecuta al cerrarse el navegador: sirve para observar el orden de la reautenticación (B6).</summary>
    public Action? OnDispose { get; set; }

    /// <summary>
    /// S174 (spec 0.67): la última pantalla inspeccionada, como la deja el navegador real; la prueba la
    /// prepara para comprobar el diagnóstico de «qué se vio» cuando la pantalla quedó sin reconocer.
    /// </summary>
    public OutlookScreenSnapshot? LastScreen { get; set; }

    /// <summary>
    /// S179: correos que el barrido del contenido de la página entrega; los prepara la prueba. La lectura
    /// del doble combina la cuenta de los marcadores (<see cref="SignedInAccount"/>) con estos correos,
    /// como el navegador real combina los marcadores con el barrido del contenido.
    /// </summary>
    public List<string> PageAccountEmails { get; } = [];

    /// <summary>S179: cuántas veces el motor pidió la lectura de la cuenta de la página.</summary>
    public int PageAccountReadCalls { get; private set; }

    /// <summary>Resultados de ingreso, en orden: el primero es el intento 1 y el segundo el intento 2.</summary>
    public void EnqueueSignIn(params OutlookSignInOutcome[] outcomes)
    {
        foreach (OutlookSignInOutcome outcome in outcomes)
        {
            _signInOutcomes.Enqueue(outcome);
        }
    }

    /// <summary>Resultados de la espera del doble factor, para el camino que termina sin sesión activa.</summary>
    public void EnqueueWait(params bool[] results)
    {
        foreach (bool result in results)
        {
            _waitResults.Enqueue(result);
        }
    }

    /// <summary>Resultados del envío de correos, en orden: uno por cada correo que el servicio pida.</summary>
    public void EnqueueSend(params OutlookSendResult[] results)
    {
        foreach (OutlookSendResult result in results)
        {
            _sendResults.Enqueue(result);
        }
    }

    public Task OpenAsync(CancellationToken cancellationToken = default, bool headless = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Opened = true;
        OpenHeadlessModes.Add(headless);

        if (headless)
        {
            OpenedHeadlessCount++;
        }
        else
        {
            OpenedVisibleCount++;
        }

        if (OpenFailure?.Invoke() is Exception failure)
        {
            throw failure;
        }

        return Task.CompletedTask;
    }

    public Task<OutlookBrowserGate> InspectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(Gate);
    }

    public Task<string?> GetSignedInAccountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(SignedInAccount);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ReadSessionAccountEmailsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PageAccountReadCalls++;

        List<string> emails = [];

        if (SignedInAccount is not null)
        {
            emails.Add(SignedInAccount);
        }

        emails.AddRange(PageAccountEmails);

        return Task.FromResult<IReadOnlyList<string>>(emails);
    }

    /// <summary>
    /// S150: descartar la sesión deja la ventana en la pantalla de ingreso y sin cuenta reportada, como pasa
    /// de verdad al limpiar cookies y almacenamiento del perfil propio.
    /// </summary>
    public Task DiscardSessionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DiscardCalls++;
        SignedInAccount = null;
        Gate = OutlookBrowserGate.LoginRequired;
        OnDiscard?.Invoke();

        return Task.CompletedTask;
    }

    /// <summary>
    /// S177: cerrar la sesión de Microsoft deja la ventana en la pantalla de ingreso y sin cuenta reportada,
    /// como pasa de verdad cuando el cierre rompe la firma silenciosa de la cuenta de Windows.
    /// </summary>
    public Task<OutlookBrowserGate?> SignOutMicrosoftAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SignOutCalls++;
        OnSignOut?.Invoke();

        return Task.FromResult(SignOutGate);
    }

    public Task<OutlookSignInOutcome> SignInAsync(
        string account,
        string password,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        SignInCalls++;
        ReceivedAccount = account;
        ReceivedPassword = password;

        if (SignInFailure?.Invoke(password) is Exception failure)
        {
            throw failure;
        }

        return Task.FromResult(
            _signInOutcomes.Count > 0 ? _signInOutcomes.Dequeue() : OutlookSignInOutcome.SignedIn);
    }

    public async Task<bool> WaitForSessionAsync(CancellationToken cancellationToken = default)
    {
        Waited = true;
        WaitStarted.TrySetResult(true);

        if (_waitResults.Count > 0)
        {
            return _waitResults.Dequeue();
        }

        return await SessionSignal.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<OutlookSendResult> SendEmailAsync(
        OutlookEmailMessage message,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        SendCalls++;
        SentMessages.Add(message);
        OnSend?.Invoke(message);

        if (SendAsyncHandler is not null)
        {
            return await SendAsyncHandler(message, cancellationToken).ConfigureAwait(false);
        }

        if (SendHandler is not null)
        {
            return SendHandler(message);
        }

        return _sendResults.Count > 0 ? _sendResults.Dequeue() : OutlookSendResult.Sent;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        OnDispose?.Invoke();

        return ValueTask.CompletedTask;
    }
}

/// <summary>Fábrica de mentira: devuelve el mismo doble y cuenta cuántos navegadores pidió el motor.</summary>
internal sealed class FakeOutlookBrowserFactory : IOutlookBrowserFactory
{
    public FakeOutlookBrowserFactory(FakeOutlookBrowser browser)
    {
        ArgumentNullException.ThrowIfNull(browser);

        Browser = browser;
    }

    /// <summary>Navegador que se entrega en cada <see cref="Create"/>.</summary>
    public FakeOutlookBrowser Browser { get; }

    /// <summary>Cuántas veces el motor pidió un navegador: cero cuando no hay correo que usar.</summary>
    public int Created { get; private set; }

    /// <summary>Se ejecuta al entregar un navegador: sirve para observar el orden de la reautenticación (B6).</summary>
    public Action? OnCreate { get; set; }

    private readonly Queue<FakeOutlookBrowser> _queued = new();

    /// <summary>Navegadores que se entregan en orden antes de volver a <see cref="Browser"/>.</summary>
    public void Enqueue(params FakeOutlookBrowser[] browsers)
    {
        foreach (FakeOutlookBrowser browser in browsers)
        {
            _queued.Enqueue(browser);
        }
    }

    public IOutlookBrowser Create()
    {
        Created++;
        OnCreate?.Invoke();

        return _queued.Count > 0 ? _queued.Dequeue() : Browser;
    }
}
