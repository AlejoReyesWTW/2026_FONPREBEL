using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// S166 (spec 0.61): el reingreso con la cuenta configurada. El botón «Iniciar sesión de nuevo con la cuenta
/// configurada» de Conexiones llega acá: toma el arriendo del perfil de Edge de Outlook —igual que una tanda
/// de envío, para no abrir dos Edge sobre la misma carpeta— y pide la sesión en modo
/// <see cref="OutlookSessionMode.Renew"/>, que descarta la sesión guardada (las cookies y el almacenamiento
/// del sitio; nunca el perfil completo ni el Edge personal) y vuelve a entrar con la cuenta configurada.
/// </summary>
public sealed class OutlookSessionRenewal : IOutlookSessionRenewal
{
    private readonly IOutlookSessionService _session;
    private readonly IOutlookProfileLock _profileLock;

    public OutlookSessionRenewal(IOutlookSessionService session, IOutlookProfileLock profileLock)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(profileLock);
        _session = session;
        _profileLock = profileLock;
    }

    /// <inheritdoc />
    public async Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default)
    {
        using IDisposable lease = await _profileLock.EnterAsync(cancellationToken).ConfigureAwait(false);

        return await _session
            .EnsureSessionAsync(cancellationToken, OutlookSessionMode.Renew)
            .ConfigureAwait(false);
    }
}
