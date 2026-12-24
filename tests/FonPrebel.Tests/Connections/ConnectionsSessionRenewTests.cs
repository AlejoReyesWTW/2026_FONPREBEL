using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Outlook;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// S166 (T113, spec 0.61): en la tarjeta del correo de Conexiones, cuando la cuenta registrada de la sesión
/// del perfil propio no es la configurada aparece el aviso ámbar con la regla de uso honesta y el botón
/// «Iniciar sesión de nuevo con la cuenta configurada», que descarta la sesión y vuelve a entrar con la
/// cuenta configurada (la misma vía de la comprobación), y después vuelve a comprobar la conexión.
/// </summary>
public sealed class ConnectionsSessionRenewTests
{
    private const string EmailKey = "email";
    private const string FileKey = "file-server";

    [Fact]
    public async Task S166_la_tarjeta_del_correo_muestra_el_aviso_ambar_cuando_la_sesion_registrada_es_de_otra_cuenta()
    {
        using ConnectionsViewModel viewModel = new(new RecordingConnectionMonitor(), new FakeSessionRenewal());
        ConnectionTargetViewModel email = EmailCard(viewModel);

        email.Apply(SnapshotWithMismatch(EmailKey, mismatch: true));

        Assert.True(email.ShowsSessionRenewalNotice);
        Assert.Contains("Cambiaste el correo de envío", email.SessionRenewalNoticeText, StringComparison.Ordinal);
        Assert.Contains("Iniciar sesión de nuevo", email.SessionRenewalNoticeText, StringComparison.Ordinal);
        Assert.Contains(
            "no puede garantizar que el envío salga desde ese correo",
            email.SessionRenewalNoticeText,
            StringComparison.Ordinal);

        // La ayuda de la pantalla dice la regla de uso y por qué no sirve una ventana de incógnito.
        Assert.Contains("la que usa para enviar", email.RenewHintText, StringComparison.Ordinal);
        Assert.Contains("incógnito", email.RenewHintText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S166_sin_desajuste_entre_la_cuenta_registrada_y_la_configurada_no_hay_aviso()
    {
        using ConnectionsViewModel viewModel = new(new RecordingConnectionMonitor(), new FakeSessionRenewal());
        ConnectionTargetViewModel email = EmailCard(viewModel);

        email.Apply(SnapshotWithMismatch(EmailKey, mismatch: false));

        Assert.False(email.ShowsSessionRenewalNotice);
    }

    [Fact]
    public async Task S166_la_tarjeta_de_archivos_nunca_muestra_el_aviso_de_sesion()
    {
        using ConnectionsViewModel viewModel = new(new RecordingConnectionMonitor(), new FakeSessionRenewal());
        ConnectionTargetViewModel files = viewModel.Targets.Single(target => target.TargetKey == FileKey);

        files.Apply(SnapshotWithMismatch(FileKey, mismatch: true));

        Assert.False(files.ShowsSessionRenewalNotice);
    }

    [Fact]
    public async Task S166_el_boton_de_renover_esta_en_la_tarjeta_del_correo_renueva_y_vuelve_a_comprobar()
    {
        FakeSessionRenewal renewal = new();
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, renewal);
        ConnectionTargetViewModel email = EmailCard(viewModel);

        Assert.True(email.HasRenewAction);
        Assert.Equal("Iniciar sesión de nuevo con la cuenta configurada", email.RenewButtonText);

        await email.RenewCommand.ExecuteAsync(null);

        Assert.Equal(1, renewal.Calls);
        // La renovación deja su resultado a la vista: la tarjeta lo anota en el mini-log (S174) y vuelve a
        // comprobar la conexión del correo, cuyo intento también aparece.
        Assert.Equal(2, email.LogLines.Count);
        Assert.Contains(email.LogLines, line => line.Contains("Reingreso:", StringComparison.Ordinal));
        Assert.Contains(email.LogLines, line => line.Contains("Responde", StringComparison.Ordinal));
    }

    [Fact]
    public async Task S175_el_reingreso_que_no_dejo_pantalla_de_ingreso_deja_en_el_mini_log_lo_que_se_vio()
    {
        FakeSessionRenewal renewal = new()
        {
            Result = new OutlookSessionResult(
                OutlookSessionOutcome.Failed,
                0,
                "No se pudo comprobar la sesión de Outlook en Edge."
                + " Se vio: título «Bandeja de entrada», sitio outlook.cloud.microsoft, "
                + "ninguno de los marcadores esperados."),
        };
        using ConnectionsViewModel viewModel = new(new RecordingConnectionMonitor(), renewal);
        ConnectionTargetViewModel email = EmailCard(viewModel);

        await email.RenewCommand.ExecuteAsync(null);

        string miniLog = string.Join('\n', email.LogLines);
        Assert.Contains("Reingreso:", miniLog, StringComparison.Ordinal);
        Assert.Contains("Se vio:", miniLog, StringComparison.Ordinal);
        Assert.Contains("sitio outlook.cloud.microsoft", miniLog, StringComparison.Ordinal);
        Assert.DoesNotContain("@", miniLog, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", miniLog, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S166_la_tarjeta_de_archivos_no_ofrece_renovar()
    {
        using ConnectionsViewModel viewModel = new(new RecordingConnectionMonitor(), new FakeSessionRenewal());
        ConnectionTargetViewModel files = viewModel.Targets.Single(target => target.TargetKey == FileKey);

        Assert.False(files.HasRenewAction);
        Assert.False(files.RenewCommand.CanExecute(null));
    }

    [Fact]
    public async Task S180_mientras_el_motor_espera_el_ingreso_manual_la_tarjeta_del_correo_lo_dice()
    {
        FakeOutlookSessionService session = new();
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, new FakeSessionRenewal(), session);
        ConnectionTargetViewModel email = EmailCard(viewModel);

        session.Publish(OutlookSessionPhase.SigningIn, OutlookSessionService.ManualSignInWaitNotice);

        // El estado visible de la tarjeta dice que la aplicación espera el inicio de sesión en la ventana.
        Assert.Contains(
            email.LogLines,
            line => line.Contains("esperando el inicio de sesión", StringComparison.Ordinal));
    }

    [Fact]
    public async Task S166_mientras_la_renovacion_corre_el_boton_queda_deshabilitado()
    {
        TaskCompletionSource<OutlookSessionResult> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ConnectionsViewModel viewModel = new(
            new RecordingConnectionMonitor(),
            new BlockedSessionRenewal(pending.Task));
        ConnectionTargetViewModel email = EmailCard(viewModel);

        Task running = email.RenewCommand.ExecuteAsync(null);

        await Task.Delay(50);

        Assert.False(email.RenewCommand.CanExecute(null));

        pending.TrySetResult(FakeOutlookSessionService.ActiveResult);
        await running;

        Assert.True(email.RenewCommand.CanExecute(null));
    }

    [Fact]
    public async Task S166_sin_servicio_de_renovacion_la_pantalla_sigue_cargando_sin_boton()
    {
        using ConnectionsViewModel viewModel = new(new RecordingConnectionMonitor());

        Assert.All(viewModel.Targets, target => Assert.False(target.HasRenewAction));
        Assert.All(viewModel.Targets, target => Assert.False(target.ShowsSessionRenewalNotice));
    }

    private static ConnectionTargetViewModel EmailCard(ConnectionsViewModel viewModel) =>
        viewModel.Targets.Single(target => target.TargetKey == EmailKey);

    private static ConnectionTargetSnapshot SnapshotWithMismatch(string key, bool mismatch) =>
        new(
            key,
            key == EmailKey ? "Correo" : "Servidor de archivos",
            ConnectionProbeResult.Online(key, key == EmailKey ? "Correo" : "Servidor de archivos", DateTimeOffset.UtcNow, 5, "Responde.")
                with { SessionAccountMismatch = mismatch },
            IsChecking: false,
            []);

    /// <summary>Doble del reingreso: cuenta las veces que la pantalla lo pidió y responde lo que la prueba deja.</summary>
    private sealed class FakeSessionRenewal : IOutlookSessionRenewal
    {
        public int Calls { get; private set; }

        /// <summary>S175: el resultado que devuelve el reingreso; por omisión, la sesión activa.</summary>
        public OutlookSessionResult Result { get; set; } = FakeOutlookSessionService.ActiveResult;

        public Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default)
        {
            Calls++;

            return Task.FromResult(Result);
        }
    }

    /// <summary>Doble del reingreso que se queda esperando hasta que la prueba lo suelta.</summary>
    private sealed class BlockedSessionRenewal : IOutlookSessionRenewal
    {
        private readonly Task<OutlookSessionResult> _pending;

        public BlockedSessionRenewal(Task<OutlookSessionResult> pending) => _pending = pending;

        public Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default) => _pending;
    }
}
