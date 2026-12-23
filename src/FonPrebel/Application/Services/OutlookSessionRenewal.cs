using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// S166 (spec 0.61): el reingreso con la cuenta configurada. El botón «Iniciar sesión de nuevo con la cuenta
/// configurada» de Conexiones llega acá: toma el arriendo del perfil de Edge de Outlook —igual que una tanda
/// de envío, para no abrir dos Edge sobre la misma carpeta— y pide la sesión en modo
/// <see cref="OutlookSessionMode.Renew"/>, que descarta la sesión guardada (las cookies y el almacenamiento
/// del sitio; nunca el perfil completo ni el Edge personal) y vuelve a entrar con la cuenta configurada.
/// </summary>
/// <remarks>
/// S168: el arriendo se espera con tope. Si el perfil sigue ocupado (una tanda de envío larga, por ejemplo),
/// el reingreso **termina** con su motivo accionable y el botón vuelve a habilitarse: el analista no queda
/// con el botón muerto para nunca. La espera del ingreso y del doble factor dentro del reingreso conserva su
/// regla propia (sin tope, §2.30 r4).
/// </remarks>
public sealed class OutlookSessionRenewal : IOutlookSessionRenewal
{
    /// <summary>Tope de espera del arriendo del perfil de Edge, para que el botón nunca quede muerto (S168).</summary>
    public static readonly TimeSpan LeaseWaitLimit = TimeSpan.FromSeconds(15);

    /// <summary>S168: motivo cuando el perfil de Edge sigue ocupado y el reingreso no pudo empezar.</summary>
    public const string ProfileBusyMessage =
        "El reingreso no empezó: el perfil de Edge de la aplicación está ocupado por una comprobación " +
        "o por un envío de correos. Espera a que termine e inténtalo de nuevo.";

    private readonly IOutlookSessionService _session;
    private readonly IOutlookProfileLock _profileLock;
    private readonly TimeSpan _leaseWaitLimit;

    public OutlookSessionRenewal(
        IOutlookSessionService session,
        IOutlookProfileLock profileLock,
        TimeSpan? leaseWaitLimit = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(profileLock);
        _session = session;
        _profileLock = profileLock;
        _leaseWaitLimit = leaseWaitLimit ?? LeaseWaitLimit;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_leaseWaitLimit, TimeSpan.Zero);
    }

    /// <inheritdoc />
    public async Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default)
    {
        IDisposable lease;

        try
        {
            lease = await _profileLock
                .EnterAsync(cancellationToken)
                .WaitAsync(_leaseWaitLimit, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (TimeoutException)
        {
            Serilog.Log.Logger.Warning(
                "Reingreso de la sesión de Outlook: el perfil de Edge de la aplicación siguió ocupado {Segundos:l}; no se pidió la sesión.",
                WaitLimitText(_leaseWaitLimit));

            return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, ProfileBusyMessage);
        }

        using IDisposable held = lease;

        return await _session
            .EnsureSessionAsync(cancellationToken, OutlookSessionMode.Renew)
            .ConfigureAwait(false);
    }

    private static string WaitLimitText(TimeSpan limit)
    {
        long seconds = (long)Math.Round(limit.TotalSeconds, MidpointRounding.AwayFromZero);

        return seconds == 1 ? "1 segundo" : seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " segundos";
    }
}
