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
/// S174 (T121, spec 0.67): si el perfil de Edge de la aplicación está ocupado —por una comprobación o por un
/// envío en curso— el reingreso <b>espera a que se libere</b> en vez de rendirse y deja su aviso en la
/// bitácora cada intervalo mientras espera («… se sigue esperando a que termine la comprobación o el envío
/// de correos…»), para que el botón del analista nunca se quede pegado en silencio ni se rinda a los
/// primeros segundos. La espera del ingreso y del doble factor dentro del reingreso conserva su regla
/// propia (sin tope, §2.30 r4); la cancelación del llamador se respeta siempre.
/// </remarks>
public sealed class OutlookSessionRenewal : IOutlookSessionRenewal
{
    /// <summary>
    /// S174: cada cuánto el reingreso vuelve a avisar en la bitácora mientras el perfil de Edge de la
    /// aplicación sigue ocupado. Ya no es un tope de espera: la espera no se rinde.
    /// </summary>
    public static readonly TimeSpan LeaseWaitLimit = TimeSpan.FromSeconds(15);

    /// <summary>S174: sondeo del arriendo del perfil mientras espera que se libere.</summary>
    private static readonly TimeSpan LeasePollInterval = TimeSpan.FromMilliseconds(100);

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
        IDisposable lease = await WaitForLeaseAsync(cancellationToken).ConfigureAwait(false);

        using IDisposable held = lease;

        return await _session
            .EnsureSessionAsync(cancellationToken, OutlookSessionMode.Renew)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// S174: espera el arriendo del perfil sin tope y sin robárselo a quien lo tiene: sondea el puesto libre
    /// y, mientras siga ocupado, avisa en la bitácora cada <see cref="LeaseWaitLimit"/>. Sondea con
    /// <see cref="IOutlookProfileLock.TryEnter"/> y no encola esperas abandonadas sobre el semáforo: un
    /// sondeo que no gana el puesto no se queda debiendo un turno que nunca suelta.
    /// </summary>
    private async Task<IDisposable> WaitForLeaseAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset nextNotice = DateTimeOffset.UtcNow + _leaseWaitLimit;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_profileLock.TryEnter() is IDisposable lease)
            {
                return lease;
            }

            if (DateTimeOffset.UtcNow >= nextNotice)
            {
                Serilog.Log.Logger.Warning(
                    "Reingreso de la sesión de Outlook: el perfil de Edge de la aplicación sigue ocupado por una " +
                    "comprobación o por un envío de correos; se sigue esperando a que termine " +
                    "(aviso cada {CadaSegundos:l})…",
                    WaitLimitText(_leaseWaitLimit));
                nextNotice = DateTimeOffset.UtcNow + _leaseWaitLimit;
            }

            await Task.Delay(LeasePollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string WaitLimitText(TimeSpan limit)
    {
        long seconds = (long)Math.Round(limit.TotalSeconds, MidpointRounding.AwayFromZero);

        return seconds == 1 ? "1 segundo" : seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " segundos";
    }
}
