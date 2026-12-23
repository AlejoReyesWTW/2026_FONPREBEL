using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S166 (T113, spec 0.61): el reingreso con la cuenta configurada («Iniciar sesión de nuevo con la cuenta
/// configurada» en Conexiones) es la misma vía que la comprobación de sesión: toma el arriendo del perfil de
/// Edge mientras dura —igual que una tanda de envío, para no abrir dos Edge sobre la misma carpeta— y pide la
/// sesión en modo <see cref="OutlookSessionMode.Renew"/>, que descarta la sesión guardada y vuelve a entrar.
/// </summary>
public sealed class OutlookSessionRenewalTests
{
    [Fact]
    public async Task S166_la_renovacion_pide_la_sesion_en_modo_renovar_con_el_perfil_tomado()
    {
        FakeOutlookSessionService session = new();
        OutlookProfileLock profile = new();
        bool profileHeldDuringRenewal = false;

        session.UseHandler(_ =>
        {
            profileHeldDuringRenewal = profile.TryEnter() is null;

            return Task.FromResult(FakeOutlookSessionService.ActiveResult);
        });

        OutlookSessionRenewal renewal = new(session, profile);

        OutlookSessionResult result = await renewal.RenewAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(OutlookSessionMode.Renew, Assert.Single(session.Modes));
        Assert.True(profileHeldDuringRenewal, "El perfil de Edge debe quedar tomado mientras dura la renovación.");

        // Al terminar, el arriendo se soltó: otra comprobación puede tomar el perfil.
        Assert.NotNull(profile.TryEnter());
    }

    [Fact]
    public async Task S166_mientras_la_renovacion_espera_su_turno_de_perfil_nadie_mas_lo_toma()
    {
        FakeOutlookSessionService session = new()
        {
            OnEnsure = () => { },
        };
        OutlookProfileLock profile = new();

        // Una tanda de envío tiene el perfil tomado: la renovación espera su turno.
        using IDisposable lease = await profile.EnterAsync();

        Task<OutlookSessionResult> running = new OutlookSessionRenewal(session, profile).RenewAsync();

        await Task.Delay(100);

        Assert.False(running.IsCompleted);
        Assert.Equal(0, session.EnsureCalls);

        lease.Dispose();
        OutlookSessionResult result = await running;

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, session.EnsureCalls);
    }
}
