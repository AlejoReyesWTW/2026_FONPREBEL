using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S180 (T127): contrato del navegador real con las capacidades del camino manual. En producción el
/// analista recibió «El navegador de Outlook no permite esperar el ingreso manual en una ventana visible.»
/// al pulsar «Continuar»: los métodos existían en las parciales, pero la declaración del tipo no listaba
/// las interfaces nuevas, así que los <c>is</c> del motor daban falso con el navegador de verdad. Esta
/// prueba lo atrapa por reflexión, sin abrir Edge.
/// </summary>
public sealed class OutlookBrowserCapabilitiesTests
{
    [Fact]
    public void S180_el_navegador_real_implementa_el_monitor_del_ingreso_manual_y_el_lector_de_identidad()
    {
        Assert.True(
            typeof(IOutlookManualSignInMonitor).IsAssignableFrom(typeof(PlaywrightOutlookBrowser)),
            "PlaywrightOutlookBrowser debe implementar IOutlookManualSignInMonitor: sin él el camino manual "
            + "falla con «El navegador de Outlook no permite esperar el ingreso manual en una ventana "
            + "visible.» al pulsar Continuar en el modal.");
        Assert.True(
            typeof(IOutlookSessionAccountIdentityReader).IsAssignableFrom(typeof(PlaywrightOutlookBrowser)),
            "PlaywrightOutlookBrowser debe implementar IOutlookSessionAccountIdentityReader: sin él la "
            + "aceptación de la sesión ya activa y la validación tras el «Sí» no pueden leer la identidad "
            + "del menú de la cuenta.");
    }
}
