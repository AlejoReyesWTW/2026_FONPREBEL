using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Email;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Batches;
using FonPrebel.Tests.Outlook;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14 (spec 0.33, S71): las líneas del chequeo del correo dicen qué cuenta de correo se está probando,
/// tanto en el mini-log de Conexiones como en la bitácora de ejecución; nunca la contraseña. Sin correo
/// configurado la línea sigue diciendo «sin configurar» y no inventa una cuenta.
/// </summary>
public sealed class EmailCheckLogAccountTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";

    private const string Password = "Clave-Que-No-Se-Debe-Ver-123";

    [Fact]
    public async Task Every_line_of_the_email_check_names_the_account_in_the_log_and_the_mini_log_and_never_the_password()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, Password);
        RecordingLogger<ConnectionMonitor> logger = new();
        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = new(
            new IConnectionProbe[] { context.CreateEmailProbe(session: new FakeOutlookSessionService()) },
            context.ConfigurationStore,
            delay,
            logger);

        await monitor.CheckNowAsync(EmailConnectionProbe.Key);

        RecordingLogger<ConnectionMonitor>.Entry[] checkLines = logger.Entries
            .Where(entry => entry.Message.Contains("Correo", StringComparison.Ordinal))
            .ToArray();

        // La bitácora lleva la línea de arranque del chequeo y la del resultado.
        Assert.True(
            checkLines.Length >= 2,
            $"Se esperaban las líneas del chequeo del correo; hubo {checkLines.Length}.");
        Assert.All(
            checkLines,
            entry => Assert.Contains(Account, entry.Message, StringComparison.Ordinal));
        Assert.All(
            logger.Entries,
            entry => Assert.DoesNotContain(Password, entry.Message, StringComparison.Ordinal));

        ConnectionProbeResult result = monitor.Snapshots[0].LastResult!;

        Assert.Contains(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, result.Message, StringComparison.Ordinal);

        // El mini-log de Conexiones sale de la misma línea del chequeo.
        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = Assert.Single(
            viewModel.Targets,
            target => target.TargetKey == EmailConnectionProbe.Key);

        Assert.Contains(Account, card.MiniLogText, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, card.MiniLogText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_stored_state_line_also_names_the_account_in_the_log_and_the_mini_log()
    {
        using ConnectionProbeTestContext context = new();
        await context.SetEmailAsync(Account, Password);
        OutlookProfileLock profile = new();
        using IDisposable lease = await profile.EnterAsync();
        RecordingLogger<ConnectionMonitor> logger = new();
        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = new(
            new IConnectionProbe[] { context.CreateEmailProbe(profile: profile) },
            context.ConfigurationStore,
            delay,
            logger);

        await monitor.CheckNowAsync(EmailConnectionProbe.Key);

        RecordingLogger<ConnectionMonitor>.Entry[] checkLines = logger.Entries
            .Where(entry => entry.Message.Contains("Correo", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(checkLines);
        Assert.All(
            checkLines,
            entry => Assert.Contains(Account, entry.Message, StringComparison.Ordinal));
        Assert.All(
            logger.Entries,
            entry => Assert.DoesNotContain(Password, entry.Message, StringComparison.Ordinal));

        ConnectionProbeResult result = monitor.Snapshots[0].LastResult!;

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Contains("todavía no se ha comprobado", result.Message, StringComparison.Ordinal);
        Assert.Contains(Account, result.Message, StringComparison.Ordinal);

        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = Assert.Single(
            viewModel.Targets,
            target => target.TargetKey == EmailConnectionProbe.Key);

        Assert.Contains(Account, card.MiniLogText, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, card.MiniLogText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_an_email_the_check_lines_keep_saying_sin_configurar_and_do_not_invent_an_account()
    {
        using ConnectionProbeTestContext context = new();
        RecordingLogger<ConnectionMonitor> logger = new();
        using StepConnectionMonitorDelay delay = new();
        using ConnectionMonitor monitor = new(
            new IConnectionProbe[] { context.CreateEmailProbe() },
            context.ConfigurationStore,
            delay,
            logger);

        await monitor.CheckNowAsync(EmailConnectionProbe.Key);

        ConnectionProbeResult result = monitor.Snapshots[0].LastResult!;

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Contains("sin configurar", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("@", result.Message, StringComparison.Ordinal);

        RecordingLogger<ConnectionMonitor>.Entry[] checkLines = logger.Entries
            .Where(entry => entry.Message.Contains("Correo", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(checkLines);
        Assert.Contains(
            checkLines,
            entry => entry.Message.Contains("sin configurar", StringComparison.Ordinal));
        Assert.All(checkLines, entry => Assert.DoesNotContain("@", entry.Message, StringComparison.Ordinal));

        using ConnectionsViewModel viewModel = new(monitor);
        ConnectionTargetViewModel card = Assert.Single(
            viewModel.Targets,
            target => target.TargetKey == EmailConnectionProbe.Key);

        Assert.Contains("sin configurar", card.MiniLogText, StringComparison.Ordinal);
        Assert.DoesNotContain("@", card.MiniLogText, StringComparison.Ordinal);
    }
}
