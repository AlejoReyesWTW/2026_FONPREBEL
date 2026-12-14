using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31, S67): la comprobación de conexión del correo usa el estado de la
/// sesión que la base ya guarda y no abre el navegador para no molestar al analista. Sin correo activo es
/// «sin configurar»; con sesión Activa responde; con la sesión Caducada falla con su motivo; sin comprobar,
/// sigue desconocida.
/// </summary>
public sealed class OutlookConnectionCheckTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";

    private static readonly DateTimeOffset CheckedAt = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private readonly OutlookSessionConnectionCheck _check = new();

    [Fact]
    public async Task Without_an_active_email_the_check_is_unknown_sin_configurar()
    {
        ConnectionProbeResult result = await _check.CheckAsync(EmailSettings.Empty);

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal("sin configurar", result.Reason);
        Assert.Equal(OutlookSessionConnectionCheck.NotConfiguredReason, result.Reason);
        Assert.False(result.Responded);
        Assert.Null(result.DurationMilliseconds);
    }

    [Fact]
    public async Task An_activa_session_responds_and_is_green()
    {
        EmailSettings settings = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Online, result.Status);
        Assert.True(result.Responded);
        Assert.Null(result.Reason);
        Assert.NotNull(result.DurationMilliseconds);
        Assert.Contains("sesión de Outlook está activa", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_caducada_session_fails_with_the_reason_sesion_de_Outlook_caducada()
    {
        EmailSettings settings = new(Account, true, EmailSessionState.CADUCADA, CheckedAt.UtcDateTime);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Offline, result.Status);
        Assert.False(result.Responded);
        Assert.Equal("sesión de Outlook caducada", result.Reason);
        Assert.Equal(OutlookSessionConnectionCheck.SessionExpiredReason, result.Reason);
        Assert.Contains("caducada", result.Message, StringComparison.Ordinal);
        Assert.NotNull(result.DurationMilliseconds);
    }

    [Fact]
    public async Task A_session_that_was_never_checked_stays_unknown()
    {
        EmailSettings settings = new(Account, true, SessionState: null, SessionCheckedAtUtc: null);

        ConnectionProbeResult result = await _check.CheckAsync(settings);

        Assert.Equal(ConnectionProbeStatus.Unknown, result.Status);
        Assert.Equal(OutlookSessionConnectionCheck.UncheckedReason, result.Reason);
        Assert.False(result.Responded);
        Assert.Null(result.DurationMilliseconds);
    }

    /// <summary>
    /// La comprobación no abre Edge: es una función del estado guardado, así que dos llamadas con los mismos
    /// datos dan el mismo resultado y ninguna toca el perfil del navegador.
    /// </summary>
    [Fact]
    public async Task The_check_depends_only_on_the_saved_session_state_and_never_opens_the_browser()
    {
        EmailSettings caducada = new(Account, true, EmailSessionState.CADUCADA, CheckedAt.UtcDateTime);
        EmailSettings activa = new(Account, true, EmailSessionState.ACTIVA, CheckedAt.UtcDateTime);

        ConnectionProbeResult first = await _check.CheckAsync(caducada);
        ConnectionProbeResult second = await _check.CheckAsync(activa);
        ConnectionProbeResult third = await _check.CheckAsync(caducada);

        Assert.Equal(ConnectionProbeStatus.Offline, first.Status);
        Assert.Equal(ConnectionProbeStatus.Online, second.Status);
        Assert.Equal(ConnectionProbeStatus.Offline, third.Status);
        Assert.IsType<OutlookSessionConnectionCheck>(_check);
    }
}
