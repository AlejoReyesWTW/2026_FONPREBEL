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

        // El reingreso no puede fallar en silencio ni dejar el botón muerto: el resultado se pide de nuevo
        // y el botón vuelve a estar disponible.
        Assert.Equal(1, renewal.Calls);
        Assert.True(email.RenewCommand.CanExecute(null));
        Assert.Single(email.LogLines);
    }

    /// <summary>
    /// El camino completo del defecto del analista: Edge no abre (perfil ocupado), el servicio devuelve el
    /// motivo accionable, la comprobación lo traduce y el mini-log de la tarjeta lo muestra tal cual.
    /// </summary>
    [Fact]
    public async Task S168_con_el_perfil_ocupado_el_mini_log_de_la_tarjeta_muestra_el_motivo_accionable()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.OpenFailure = () => new OutlookEdgeLaunchFailure(
            OutlookSessionFailureReason.EdgeBusy,
            new PlaywrightException(
                @"Failed to launch msedge.exe because the user data directory C:\Users\Nadie\AppData\Local\FonPrebel\Edge\Outlook is already in use"));
        OutlookSessionConnectionCheck check = new(
            context.Service,
            new OutlookProfileLock(),
            context.ConfigurationStore);
        EmailSettings settings = await context.ReadEmailAsync();

        ConnectionProbeResult result = await check.CheckAsync(settings);

        // La línea que arma el mini-log de la tarjeta (ConnectionTargetViewModel.ReplaceLog).
        string cardLine =
            $"{result.AttemptedAtUtc.ToLocalTime():HH:mm:ss} · {ConnectionStatusText.For(result.Status)}: {result.Message}";

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        // El motivo de siempre queda como respaldo en el campo de motivo de la tarjeta.
        Assert.Equal(OutlookSessionConnectionCheck.BrowserFailureReason, result.Reason);
        Assert.Contains("otra ventana de Edge usando el perfil", cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain("C:", cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain("msedge.exe", cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain("user data directory", cardLine, StringComparison.Ordinal);
        // La regla de siempre se conserva: la línea nombra la cuenta que se probó y nunca la contraseña.
        Assert.Contains(Account, cardLine, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, cardLine, StringComparison.Ordinal);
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
