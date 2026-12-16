using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r3 (spec 0.33, S76/T24): el vencimiento de un clic o un relleno de Playwright es un fallo de candidato
/// más, no una excepción que aborte la comprobación; y el tope de la acción es corto.
/// </summary>
public sealed class OutlookPlaywrightWaitTests
{
    [Fact]
    public void El_vencimiento_de_net_es_un_fallo_de_candidato()
    {
        Assert.True(OutlookPlaywrightWait.IsCandidateFailure(new TimeoutException("element is not visible")));
    }

    [Fact]
    public void La_cancelacion_no_se_traga_como_fallo_de_candidato()
    {
        Assert.False(OutlookPlaywrightWait.IsCandidateFailure(new OperationCanceledException()));
    }

    [Fact]
    public void Otros_fallos_no_se_tragan_como_fallo_de_candidato()
    {
        Assert.False(OutlookPlaywrightWait.IsCandidateFailure(new InvalidOperationException("no hay página")));
    }

    [Fact]
    public void El_tope_de_la_accion_es_corto_y_positivo()
    {
        Assert.InRange(OutlookPlaywrightWait.ActionTimeoutMilliseconds, 1000, 10000);
    }
}
