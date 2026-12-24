using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S168 (T115): el motivo real del fallo al abrir Edge llega a la tarjeta con palabras cortas y
/// accionables —sin rutas del usuario, sin correos y sin detalle técnico largo—, y el reingreso no se
/// queda esperando para siempre un perfil ocupado. La clasificación se decide con evidencia (los
/// procesos que usan el perfil) y con patrones del mensaje, nunca adivinando; la bitácora conserva el
/// detalle técnico completo y jamás la contraseña (§2.29 r3).
/// </summary>
public sealed class OutlookLaunchFailureReasonTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string Profile = @"C:\Users\Nadie\AppData\Local\FonPrebel\Edge\Outlook";

    [Fact]
    public void S168_con_un_proceso_vivo_sobre_el_perfil_el_motivo_dice_que_hay_otra_ventana()
    {
        RecordingProcessSource processes = new(new OutlookEdgeProcessSnapshot(
            10,
            $@"msedge.exe --user-data-dir=""{Profile}"""));

        Exception failure = new PlaywrightException("Target page, context or browser has been closed");

        Assert.Equal(
            OutlookSessionFailureReason.EdgeBusy,
            OutlookSessionFailureReason.Describe(failure, Profile, processes));
    }

    [Fact]
    public void S168_un_mensaje_de_perfil_en_uso_tambien_basta_para_el_motivo_de_ventana_ocupada()
    {
        Exception failure = new PlaywrightException(
            "Failed to launch msedge.exe because the user data directory is already in use by another process");

        Assert.Equal(
            OutlookSessionFailureReason.EdgeBusy,
            OutlookSessionFailureReason.Describe(failure, Profile, new RecordingProcessSource()));
    }

    [Fact]
    public void S168_si_no_se_encuentra_edge_el_motivo_lo_dice()
    {
        Exception failure = new PlaywrightException(
            @"Chromium distribution 'msedge' is not installed at C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe");

        Assert.Equal(
            OutlookSessionFailureReason.EdgeMissing,
            OutlookSessionFailureReason.Describe(failure, Profile, new RecordingProcessSource()));
    }

    [Fact]
    public void S168_sin_otra_ventana_y_sin_patron_conocido_el_motivo_es_el_perfil_no_se_pudo_abrir()
    {
        Exception failure = new PlaywrightException("Target closed");

        Assert.Equal(
            OutlookSessionFailureReason.ProfileUnopenable,
            OutlookSessionFailureReason.Describe(failure, Profile, new RecordingProcessSource()));
    }

    [Fact]
    public void S168_los_motivos_son_cortos_y_no_arrastan_rutas_ni_correos()
    {
        foreach (string reason in new[]
                 {
                     OutlookSessionFailureReason.EdgeBusy,
                     OutlookSessionFailureReason.EdgeMissing,
                     OutlookSessionFailureReason.ProfileUnopenable,
                 })
        {
            Assert.DoesNotContain("\\", reason, StringComparison.Ordinal);
            Assert.DoesNotContain("/", reason, StringComparison.Ordinal);
            Assert.DoesNotContain("@", reason, StringComparison.Ordinal);
            Assert.True(reason.Length <= 80, $"El motivo debe quedar corto: {reason}");
        }
    }

    [Fact]
    public void S168_el_fallo_de_apertura_viaja_con_el_motivo_corto_y_el_original_como_detalle()
    {
        Exception original = new PlaywrightException("mensaje original de Playwright");
        OutlookEdgeLaunchFailure failure = new(OutlookSessionFailureReason.EdgeBusy, original);

        Assert.Equal(OutlookSessionFailureReason.EdgeBusy, failure.Message);
        Assert.Same(original, failure.InnerException);
    }

    [Fact]
    public async Task S168_con_el_perfil_ocupado_la_sesion_falla_con_el_motivo_accionable_y_la_bitacora_guarda_el_detalle()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.OpenFailure = () => new OutlookEdgeLaunchFailure(
            OutlookSessionFailureReason.EdgeBusy,
            new PlaywrightException(
                @"Failed to launch msedge.exe because the user data directory C:\Users\Nadie\AppData\Local\FonPrebel\Edge\Outlook is already in use"));

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(0, result.FailedAttempts);
        Assert.Equal(OutlookSessionFailureReason.EdgeBusy, result.Message);
        Assert.DoesNotContain("\\", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("@", result.Message, StringComparison.Ordinal);
        Assert.Equal(OutlookSessionPhase.Unavailable, context.Service.Status.Phase);

        // La bitácora de errores guarda el detalle técnico completo, sin la contraseña.
        string errors = string.Join(Environment.NewLine, context.ErrorLogLines());
        Assert.Contains("detalle técnico", errors, StringComparison.Ordinal);
        Assert.Contains("user data directory", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S168_un_mensaje_con_rutas_no_llega_a_la_tarjeta_y_queda_el_motivo_de_siempre()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.OpenFailure = () => new PlaywrightException(
            "Page.GotoAsync: Timeout 30000ms exceeded - navigating to https://outlook.cloud.microsoft/mail/");

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(OutlookSessionService.UnavailableMessage, result.Message);
        Assert.DoesNotContain("https", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S168_un_mensaje_que_arrastra_la_contraseña_no_llega_a_la_tarjeta()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.OpenFailure = () => new PlaywrightException($"fallo al abrir con {Secret}");

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionService.UnavailableMessage, result.Message);
        Assert.DoesNotContain(Secret, result.Message, StringComparison.Ordinal);
        string errors = string.Join(Environment.NewLine, context.ErrorLogLines());
        Assert.DoesNotContain(Secret, errors, StringComparison.Ordinal);
        Assert.Contains("fallo al abrir con ***", errors, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174 (T121, spec 0.67): el reingreso con el perfil de Edge ocupado por una comprobación o por un
    /// envío <b>no se rinde</b>: espera a que se libere y entra cuando llega su turno, en vez de terminar a
    /// los 15 segundos con «El reingreso no empezó…» (el botón del analista se quedaba sin hacer nada).
    /// Mientras espera deja su aviso en la bitácora, así que no queda pegado en silencio.
    /// </summary>
    [Fact]
    public async Task S174_con_el_perfil_ocupado_el_reingreso_espera_en_lugar_de_rendirse()
    {
        FakeOutlookSessionService session = new();
        OutlookProfileLock profile = new();
        using IDisposable lease = await profile.EnterAsync();
        OutlookSessionRenewal renewal = new(session, profile, TimeSpan.FromMilliseconds(50));

        Task<OutlookSessionResult> running = renewal.RenewAsync();

        // Pasado lo que antes era el tope de 15 segundos (aquí 50 ms de aviso), el reingreso sigue esperando
        // y no se rinde con el motivo del perfil ocupado.
        await Task.Delay(150);
        Assert.False(running.IsCompleted);
        Assert.Equal(0, session.EnsureCalls);

        lease.Dispose();

        OutlookSessionResult result = await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, session.EnsureCalls);
        Assert.Equal(OutlookSessionMode.Renew, Assert.Single(session.Modes));
    }

    /// <summary>S174: el reingreso que espera el perfil no lo roba: el arriendo sigue siendo de quien lo tiene.</summary>
    [Fact]
    public async Task S174_mientras_el_reingreso_espera_el_perfil_no_se_lo_roba_a_quien_lo_tiene()
    {
        FakeOutlookSessionService session = new();
        OutlookProfileLock profile = new();
        using IDisposable lease = await profile.EnterAsync();
        OutlookSessionRenewal renewal = new(session, profile, TimeSpan.FromMilliseconds(50));

        Task<OutlookSessionResult> running = renewal.RenewAsync();
        await Task.Delay(120);

        // El dueño del arriendo sigue teniéndolo: el reingreso espera sin forzarlo.
        Assert.Null(profile.TryEnter());

        lease.Dispose();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>Doble de la fuente de procesos que recuerda si se le preguntó.</summary>
    private sealed class RecordingProcessSource(params OutlookEdgeProcessSnapshot[] processes) : IOutlookEdgeProcessSource
    {
        public int Queries { get; private set; }

        public IReadOnlyList<OutlookEdgeProcessSnapshot> ListEdgeProcesses()
        {
            Queries++;

            return processes;
        }

        public bool TryCloseWindow(int processId, TimeSpan wait) => true;

        public bool TryForceKill(int processId) => true;
    }
}
