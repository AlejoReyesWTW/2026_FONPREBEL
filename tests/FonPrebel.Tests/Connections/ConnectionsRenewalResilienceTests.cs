using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Outlook;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// S168 (T115): la comprobación del correo siempre termina —éxito, fallo o cancelación— y la tarjeta
/// nunca queda en «Comprobando…»; tras un reingreso que falla el botón «Iniciar sesión de nuevo con la
/// cuenta configurada» vuelve a habilitarse y el motivo real del fallo se ve en el mini-log con palabras
/// cortas y accionables, sin rutas del usuario ni detalle técnico largo.
/// </summary>
public sealed class ConnectionsRenewalResilienceTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string EmailKey = "email";

    [Fact]
    public async Task S168_tras_una_comprobacion_que_falla_la_tarjeta_no_se_queda_en_comprobando()
    {
        using ConnectionProbeTestContext context = new();
        FakeConnectionProbe broken = new(
            EmailKey,
            "Correo",
            _ => throw new InvalidOperationException("la comprobación se rompió"));
        using ConnectionMonitor monitor = new(
            new IConnectionProbe[] { broken },
            context.ConfigurationStore,
            new StepConnectionMonitorDelay(),
            NullLogger<ConnectionMonitor>.Instance);

        await monitor.CheckNowAsync(EmailKey);

        ConnectionTargetSnapshot snapshot = monitor.Snapshots.Single(target => target.TargetKey == EmailKey);

        Assert.False(snapshot.IsChecking);
        Assert.Equal(ConnectionProbeStatus.Offline, snapshot.Status);
        Assert.NotEqual(ConnectionStatusText.Checking, ConnectionStatusText.For(snapshot.Status));
    }

    [Fact]
    public async Task S168_tras_una_comprobacion_cancelada_la_tarjeta_tampoco_queda_en_comprobando()
    {
        using ConnectionProbeTestContext context = new();
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        FakeConnectionProbe probe = new(EmailKey, "Correo");
        using ConnectionMonitor monitor = new(
            new IConnectionProbe[] { probe },
            context.ConfigurationStore,
            new StepConnectionMonitorDelay(),
            NullLogger<ConnectionMonitor>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => monitor.CheckNowAsync(EmailKey, cancelled.Token));

        ConnectionTargetSnapshot snapshot = monitor.Snapshots.Single(target => target.TargetKey == EmailKey);

        Assert.False(snapshot.IsChecking);
    }

    [Fact]
    public async Task S168_tras_un_reingreso_que_falla_el_boton_vuelve_a_habilitarse_y_la_tarjeta_vuelve_a_comprobar()
    {
        FailingSessionRenewal renewal = new();
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, renewal);
        ConnectionTargetViewModel email = viewModel.Targets.Single(target => target.TargetKey == EmailKey);

        await email.RenewCommand.ExecuteAsync(null);

        // El reingreso no puede fallar en silencio ni dejar el botón muerto: el resultado queda en el mini-log
        // (S174: la línea del reingreso) y el botón vuelve a estar disponible.
        Assert.Equal(1, renewal.Calls);
        Assert.True(email.RenewCommand.CanExecute(null));
        Assert.Equal(2, email.LogLines.Count);
        Assert.Contains(email.LogLines, line => line.Contains("Reingreso:", StringComparison.Ordinal));
    }

    /// <summary>
    /// S174 (T121, spec 0.67): el motivo corto y accionable del motor —por ejemplo «Hay otra ventana de Edge
    /// usando el perfil de la aplicación.» cuando un envío o el reingreso no pudo abrir Edge— llega al
    /// mini-log de la tarjeta con el resultado del reingreso que la aplicación reporta ahora mismo, sin
    /// rutas del usuario, sin correos y sin detalle técnico largo.
    /// </summary>
    [Fact]
    public async Task S174_el_motivo_accionable_del_reingreso_llega_al_mini_log_sin_datos_sensibles()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, new FixedResultSessionRenewal(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            0,
            OutlookSessionFailureReason.EdgeBusy)));
        ConnectionTargetViewModel email = viewModel.Targets.Single(target => target.TargetKey == EmailKey);

        await email.RenewCommand.ExecuteAsync(null);

        string cardLine = email.LogLines.Single(line => line.Contains("Reingreso:", StringComparison.Ordinal));

        Assert.Contains("Reingreso:", cardLine, StringComparison.Ordinal);
        Assert.Contains("otra ventana de Edge usando el perfil", cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:" + System.IO.Path.DirectorySeparatorChar, cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain("@", cardLine, StringComparison.Ordinal);
        Assert.True(email.RenewCommand.CanExecute(null));
    }

    /// <summary>S174: el reingreso que entra bien también deja su línea en el mini-log de la tarjeta.</summary>
    [Fact]
    public async Task S174_el_reingreso_con_exito_tambien_deja_su_linea_en_el_mini_log()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, new FixedResultSessionRenewal(FakeOutlookSessionService.ActiveResult));
        ConnectionTargetViewModel email = viewModel.Targets.Single(target => target.TargetKey == EmailKey);

        await email.RenewCommand.ExecuteAsync(null);

        string cardLine = email.LogLines.Single(line => line.Contains("Reingreso:", StringComparison.Ordinal));

        Assert.Contains("Reingreso:", cardLine, StringComparison.Ordinal);
        Assert.Contains("ya estaba activa", cardLine, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174: cuando la pantalla quedó sin reconocer, el mini-log de la tarjeta dice qué se vio —título,
    /// sólo el dominio y el control visto— de forma corta y sin datos sensibles.
    /// </summary>
    [Fact]
    public async Task S174_el_mini_log_dice_que_se_vio_cuando_la_pantalla_no_se_reconoce()
    {
        RecordingConnectionMonitor monitor = new();
        using ConnectionsViewModel viewModel = new(monitor, new FixedResultSessionRenewal(new OutlookSessionResult(
            OutlookSessionOutcome.Failed,
            2,
            "Outlook no quedó con la sesión activa después de dos intentos: el envío de correos se detiene. " +
            "Se vio: título «Panel desconocido de usuario@dominio», sitio paginarara.ejemplo, se vio «el botón Comenzar».")));
        ConnectionTargetViewModel email = viewModel.Targets.Single(target => target.TargetKey == EmailKey);

        await email.RenewCommand.ExecuteAsync(null);

        string cardLine = email.LogLines.Single(line => line.Contains("Reingreso:", StringComparison.Ordinal));

        Assert.Contains("Reingreso:", cardLine, StringComparison.Ordinal);
        Assert.Contains("se vio «el botón Comenzar»", cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:" + System.IO.Path.DirectorySeparatorChar, cardLine, StringComparison.Ordinal);
    }

    /// <summary>Doble del reingreso que responde con un resultado fijo, como deja el motor.</summary>
    private sealed class FixedResultSessionRenewal(OutlookSessionResult result) : IOutlookSessionRenewal
    {
        public Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    /// <summary>Doble del reingreso que falla con su resultado, como deja el motor cuando Edge no abre.</summary>
    private sealed class FailingSessionRenewal : IOutlookSessionRenewal
    {
        public int Calls { get; private set; }

        public Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default)
        {
            Calls++;

            return Task.FromResult(new OutlookSessionResult(
                OutlookSessionOutcome.Failed,
                0,
                OutlookSessionFailureReason.EdgeBusy));
        }
    }
}
