using System.Windows.Media;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14: el monitor corre las dos sondas al iniciar y cada intervalo configurado, acota y ordena el
/// mini-log y convierte cualquier fallo en un resultado rojo sin dejar caer el bucle. Desde A52 (S44) no
/// existe umbral de conexión lenta ni estado amarillo: una respuesta lenta sigue siendo «Responde».
/// </summary>
public sealed class ConnectionMonitorTests
{
    private static readonly TimeSpan WaitBudget = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task The_startup_cycle_checks_both_targets_and_never_greens_without_configuration()
    {
        using ConnectionProbeTestContext context = new();
        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = CreateMonitor(
            new IConnectionProbe[] { context.CreateFileProbe(), context.CreateEmailProbe() },
            context,
            delay);

        await monitor.StartAsync(CancellationToken.None);
        await StepConnectionMonitorDelay.WaitUntilAsync(
            () => monitor.Snapshots.All(snapshot => snapshot.LastResult is not null),
            WaitBudget);

        Assert.Equal(2, monitor.Snapshots.Count);
        Assert.All(monitor.Snapshots, snapshot => Assert.Equal(ConnectionProbeStatus.Unknown, snapshot.Status));
        Assert.All(monitor.Snapshots, snapshot => Assert.False(snapshot.LastResult!.Responded));
        Assert.NotNull(monitor.LastCycleAtUtc);

        // Sin valor guardado, el intervalo es el único que la especificación confirma: 2 minutos.
        Assert.Equal(TimeSpan.FromMinutes(2), monitor.Interval);

        await monitor.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// S172 (T119): el interruptor «Verificar la conexión automáticamente» apagado detiene el ciclo
    /// automático (ninguna sonda corre, así que no se abre Edge cada dos minutos); la comprobación manual
    /// del botón «Comprobar conexión» sigue funcionando.
    /// </summary>
    [Fact]
    public async Task S172_con_el_interruptor_apagado_el_ciclo_automatico_no_comprueba_y_la_manual_si()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetAutoCheckEnabledAsync(false);
        using StepConnectionMonitorDelay delay = new();
        FakeConnectionProbe files = new("file-server", "Servidor de archivos");
        FakeConnectionProbe mail = new("email", "Correo");
        using ConnectionMonitor monitor = CreateMonitor(new IConnectionProbe[] { files, mail }, context, delay);

        await monitor.StartAsync(CancellationToken.None);
        await StepConnectionMonitorDelay.WaitUntilAsync(() => monitor.LastCycleAtUtc is not null, WaitBudget);

        // El ciclo corrió, pero con el interruptor apagado ninguna sonda se comprueba sola.
        Assert.NotNull(monitor.LastCycleAtUtc);
        Assert.Equal(0, files.Calls);
        Assert.Equal(0, mail.Calls);

        // La comprobación manual del analista sigue, con el interruptor apagado.
        await monitor.CheckNowAsync("file-server");
        Assert.Equal(1, files.Calls);

        await monitor.StopAsync(CancellationToken.None);
    }

    /// <summary>S172: con el interruptor encendido, o sin valor guardado, el ciclo automático corre como siempre.</summary>
    [Fact]
    public async Task S172_el_interruptor_encendido_deja_el_ciclo_automatico_como_siempre()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetAutoCheckEnabledAsync(true);
        using StepConnectionMonitorDelay delay = new();
        FakeConnectionProbe files = new("file-server", "Servidor de archivos");
        using ConnectionMonitor monitor = CreateMonitor(new IConnectionProbe[] { files }, context, delay);

        await monitor.StartAsync(CancellationToken.None);
        await StepConnectionMonitorDelay.WaitUntilAsync(() => files.Calls >= 1, WaitBudget);

        Assert.Equal(1, files.Calls);

        await monitor.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task The_interval_is_read_from_the_configuration_on_every_cycle()
    {
        using ConnectionProbeTestContext context = new();
        using StepConnectionMonitorDelay delay = new();
        FakeConnectionProbe files = new("file-server", "Servidor de archivos");
        FakeConnectionProbe mail = new("email", "Correo");
        using ConnectionMonitor monitor = CreateMonitor(new IConnectionProbe[] { files, mail }, context, delay);

        await context.SetAutoCheckMinutesAsync(2);

        await monitor.StartAsync(CancellationToken.None);
        await StepConnectionMonitorDelay.WaitUntilAsync(() => delay.Requested.Count >= 1, WaitBudget);

        Assert.Equal(TimeSpan.FromMinutes(2), delay.Requested[0]);
        Assert.Equal(1, files.Calls);

        await context.SetAutoCheckMinutesAsync(7);
        delay.Release();
        await StepConnectionMonitorDelay.WaitUntilAsync(() => delay.Requested.Count >= 2, WaitBudget);

        Assert.Equal(TimeSpan.FromMinutes(7), delay.Requested[1]);
        Assert.Equal(TimeSpan.FromMinutes(7), monitor.Interval);
        Assert.Equal(2, files.Calls);

        await monitor.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// S44 (A52): una respuesta lenta sigue siendo «Responde» en verde. La lentitud no es un estado de la
    /// pantalla, así que ningún estado se llama «Lenta» ni menciona un umbral.
    /// </summary>
    [Fact]
    public async Task A_deliberately_slow_response_is_still_reported_as_responding()
    {
        using ConnectionProbeTestContext context = new();
        FakeConnectionProbe slow = new(
            "file-server",
            "Servidor de archivos",
            async cancellationToken =>
            {
                // Retardo inyectado: la sonda tarda de verdad y además informa 30 s medidos.
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);

                return ProbeResults.Online(
                    "file-server",
                    "Servidor de archivos",
                    call: 1,
                    durationMilliseconds: 30_000);
            });

        using ConnectionMonitor monitor = CreateMonitor(new IConnectionProbe[] { slow }, context);

        await monitor.CheckNowAsync("file-server");

        ConnectionProbeResult result = monitor.Snapshots[0].LastResult!;

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.True(result.Responded);
        Assert.Equal(30_000, result.DurationMilliseconds);
        Assert.Equal("Responde", ConnectionStatusText.For(result.Status));

        // El punto de ese estado es verde, no amarillo.
        Color online = ((SolidColorBrush)ConnectionStatusText.BrushFor(result.Status)).Color;
        Assert.True(online.G > online.R && online.G > online.B, "El estado que responde debe pintarse en verde.");

        // Ningún estado visible se llama «Lenta» ni habla de lentitud o de umbrales.
        Assert.All(
            Enum.GetValues<ConnectionProbeStatus>(),
            status =>
            {
                string text = ConnectionStatusText.For(status);

                Assert.DoesNotContain("lenta", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("lento", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("umbral", text, StringComparison.OrdinalIgnoreCase);
            });
    }

    /// <summary>
    /// S44 (A52): los estados que quedan siguen diciendo lo mismo que antes de retirar la lentitud: gris sin
    /// comprobar, azul mientras comprueba y rojo con su motivo cuando no responde.
    /// </summary>
    [Fact]
    public void The_remaining_states_keep_their_text_and_colour()
    {
        Assert.Equal("Sin comprobar", ConnectionStatusText.For(ConnectionProbeStatus.Unknown));
        Assert.Equal("Comprobando…", ConnectionStatusText.For(ConnectionProbeStatus.Checking));
        Assert.Equal("No responde", ConnectionStatusText.For(ConnectionProbeStatus.Offline));

        Color uncheckedColour = ((SolidColorBrush)ConnectionStatusText.BrushFor(ConnectionProbeStatus.Unknown)).Color;
        Assert.True(
            Math.Abs(uncheckedColour.R - uncheckedColour.G) < 16 && Math.Abs(uncheckedColour.G - uncheckedColour.B) < 16,
            "El estado sin comprobar debe quedar gris.");

        Color offline = ((SolidColorBrush)ConnectionStatusText.BrushFor(ConnectionProbeStatus.Offline)).Color;
        Assert.True(offline.R > offline.G && offline.R > offline.B, "El estado que no responde debe pintarse en rojo.");
    }

    [Fact]
    public async Task A_failing_probe_becomes_a_red_result_with_its_reason_and_the_monitor_keeps_checking()
    {
        using ConnectionProbeTestContext context = new();
        using StepConnectionMonitorDelay delay = new();
        FakeConnectionProbe healthy = new("file-server", "Servidor de archivos");
        FakeConnectionProbe broken = new(
            "email",
            "Correo",
            _ => throw new InvalidOperationException("la sonda de prueba se rompió"));

        using ConnectionMonitor monitor = CreateMonitor(new IConnectionProbe[] { healthy, broken }, context, delay);

        await monitor.StartAsync(CancellationToken.None);
        await StepConnectionMonitorDelay.WaitUntilAsync(() => delay.Requested.Count >= 1, WaitBudget);

        ConnectionTargetSnapshot failing = monitor.Snapshots.Single(snapshot => snapshot.TargetKey == "email");
        Assert.Equal(ConnectionProbeStatus.Offline, failing.Status);
        Assert.Contains("la sonda de prueba se rompió", failing.LastResult!.Reason!);
        Assert.Equal(ConnectionProbeStatus.Online, monitor.Snapshots.Single(s => s.TargetKey == "file-server").Status);

        delay.Release();
        await StepConnectionMonitorDelay.WaitUntilAsync(() => broken.Calls >= 2, WaitBudget);

        Assert.Equal(2, broken.Calls);
        Assert.Equal(2, monitor.Snapshots.Single(snapshot => snapshot.TargetKey == "email").Entries.Count);

        await monitor.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// §2.14: un destino que ya se está comprobando no se comprueba dos veces a la vez. La comprobación manual
    /// espera su turno y el ciclo automático salta el destino ocupado y lo reintenta en el ciclo siguiente.
    /// </summary>
    [Fact]
    public async Task The_automatic_cycle_skips_a_target_in_flight_while_a_manual_check_waits_its_turn()
    {
        using ConnectionProbeTestContext context = new();
        using StepConnectionMonitorDelay delay = new();
        TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeConnectionProbe probe = new(
            "email",
            "Correo",
            async cancellationToken =>
            {
                started.TrySetResult(true);
                await release.Task.WaitAsync(cancellationToken);

                return ProbeResults.Online("email", "Correo", call: 1);
            });
        using ConnectionMonitor monitor = CreateMonitor(new IConnectionProbe[] { probe }, context, delay);

        Task manual = monitor.CheckNowAsync("email");
        await started.Task.WaitAsync(WaitBudget);

        await monitor.StartAsync(CancellationToken.None);
        await StepConnectionMonitorDelay.WaitUntilAsync(() => monitor.LastCycleAtUtc is not null, WaitBudget);

        // El ciclo automático pasó por el destino ocupado y lo saltó en vez de comprobarlo por segunda vez.
        Assert.Equal(1, probe.Calls);

        release.TrySetResult(true);
        await manual.WaitAsync(WaitBudget);

        Assert.Equal(1, probe.Calls);
        Assert.Equal(ConnectionProbeStatus.Online, monitor.Snapshots[0].Status);

        delay.Release();
        await StepConnectionMonitorDelay.WaitUntilAsync(() => probe.Calls >= 2, WaitBudget);

        Assert.Equal(2, probe.Calls);

        await monitor.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task The_mini_log_keeps_the_last_entries_in_order()
    {
        using ConnectionProbeTestContext context = new();
        using ConnectionMonitor monitor = CreateMonitor(
            new IConnectionProbe[] { new FakeConnectionProbe("file-server", "Servidor de archivos") },
            context);

        for (int attempt = 0; attempt < ConnectionMonitor.MaxLogEntries + 5; attempt++)
        {
            await monitor.CheckNowAsync("file-server");
        }

        IReadOnlyList<ConnectionProbeResult> entries = monitor.Snapshots[0].Entries;

        Assert.Equal(ConnectionMonitor.MaxLogEntries, entries.Count);
        Assert.Contains("intento 6", entries[0].Message);
        Assert.Contains("intento 35", entries[^1].Message);

        for (int index = 1; index < entries.Count; index++)
        {
            Assert.True(
                entries[index - 1].AttemptedAtUtc <= entries[index].AttemptedAtUtc,
                "El mini-log debe quedar en orden cronológico.");
        }
    }

    private static ConnectionMonitor CreateMonitor(
        IEnumerable<IConnectionProbe> probes,
        ConnectionProbeTestContext context,
        IConnectionMonitorDelay? delay = null) =>
        new(
            probes,
            context.ConfigurationStore,
            delay ?? new StepConnectionMonitorDelay(),
            NullLogger<ConnectionMonitor>.Instance);
}
