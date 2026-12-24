using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Outlook;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// S169 (T116, spec 0.63): el botón «Iniciar sesión de nuevo con la cuenta configurada» queda
/// disponible siempre que haya un correo configurado —incluso con la comprobación fallida—, porque
/// es justamente el botón que repara la sesión; sólo se deshabilita mientras dura la operación
/// (el reingreso en curso) y en las tarjetas que no lo ofrecen.
/// </summary>
public sealed class ConnectionsRenewalAvailabilityTests
{
    private const string EmailKey = "email";
    private const string FileKey = "file-server";

    [Fact]
    public async Task S169_con_la_comprobacion_fallida_el_boton_de_reingreso_sigue_disponible()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, new FakeSessionRenewal());
        ConnectionTargetViewModel email = EmailCard(viewModel);

        email.Apply(FailedSnapshot(EmailKey));

        Assert.True(email.HasRenewAction);
        Assert.True(email.RenewCommand.CanExecute(null));
    }

    [Fact]
    public async Task S169_el_boton_solo_se_deshabilita_mientras_dura_la_operacion()
    {
        TaskCompletionSource<OutlookSessionResult> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, new BlockedSessionRenewal(pending.Task));
        ConnectionTargetViewModel email = EmailCard(viewModel);

        email.Apply(FailedSnapshot(EmailKey));
        Assert.True(email.RenewCommand.CanExecute(null));

        Task running = email.RenewCommand.ExecuteAsync(null);
        await Task.Delay(50);

        Assert.False(email.RenewCommand.CanExecute(null));

        pending.TrySetResult(FakeOutlookSessionService.ActiveResult);
        await running;

        Assert.True(email.RenewCommand.CanExecute(null));
    }

    [Fact]
    public async Task S169_la_tarjeta_de_archivos_nunca_ofrece_el_reingreso()
    {
        using ConnectionsViewModel viewModel = new(new RecordingConnectionMonitor(), new FakeSessionRenewal());
        ConnectionTargetViewModel files = viewModel.Targets.Single(target => target.TargetKey == FileKey);

        files.Apply(FailedSnapshot(FileKey));

        Assert.False(files.HasRenewAction);
        Assert.False(files.RenewCommand.CanExecute(null));
    }

    /// <summary>
    /// S180 (spec 0.73): tras un reingreso que terminó mal —por ejemplo con la ventana cerrada antes de
    /// entrar— los dos botones de la tarjeta quedan habilitados de nuevo; sólo se deshabilitan mientras
    /// hay una operación en curso.
    /// </summary>
    [Fact]
    public async Task S180_tras_un_reingreso_fallido_los_dos_botones_quedan_habilitados()
    {
        FakeSessionRenewal renewal = new()
        {
            Result = new OutlookSessionResult(
                OutlookSessionOutcome.Failed,
                0,
                OutlookSessionService.WindowClosedBeforeSignInMessage),
        };
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, renewal);
        ConnectionTargetViewModel email = EmailCard(viewModel);

        await email.RenewCommand.ExecuteAsync(null);

        Assert.True(email.RenewCommand.CanExecute(null));
        Assert.True(email.CheckCommand.CanExecute(null));
    }

    /// <summary>Un resultado rojo con su motivo, como deja una comprobación que falló.</summary>
    private static ConnectionTargetSnapshot FailedSnapshot(string key) =>
        new(
            key,
            key == EmailKey ? "Correo" : "Servidor de archivos",
            ConnectionProbeResult.Offline(
                key,
                key == EmailKey ? "Correo" : "Servidor de archivos",
                DateTimeOffset.UtcNow,
                5,
                "no se pudo comprobar la sesión en Edge",
                "No responde: no se pudo comprobar la sesión de Outlook en Edge."),
            IsChecking: false,
            []);

    private static ConnectionTargetViewModel EmailCard(ConnectionsViewModel viewModel) =>
        viewModel.Targets.Single(target => target.TargetKey == EmailKey);

    private sealed class FakeSessionRenewal : IOutlookSessionRenewal
    {
        public int Calls { get; private set; }

        /// <summary>S180: el resultado que devuelve el reingreso; por omisión, la sesión activa.</summary>
        public OutlookSessionResult Result { get; set; } = FakeOutlookSessionService.ActiveResult;

        public Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default)
        {
            Calls++;

            return Task.FromResult(Result);
        }
    }

    private sealed class BlockedSessionRenewal : IOutlookSessionRenewal
    {
        private readonly Task<OutlookSessionResult> _pending;

        public BlockedSessionRenewal(Task<OutlookSessionResult> pending) => _pending = pending;

        public Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default) => _pending;
    }
}
