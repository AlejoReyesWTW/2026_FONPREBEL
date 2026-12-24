using System.IO;
using System.Reflection;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S172 (T119, spec 0.66): el ciclo de vida del contexto del navegador propio. El reingreso y el descarte
/// vuelven a abrir Edge sobre el mismo objeto (<c>OpenAsync</c> dos veces); el defecto del analista del
/// 23/12/2026 (bitácora de las 22:45) era que la segunda apertura **sobrescribía** el contexto anterior sin
/// cerrarlo —cada re-apertura dejaba el Edge anterior vivo, los 9-10 procesos huérfanos de la bitácora— y
/// el limpiador de huérfanas, llamado antes de lanzar, mataba **también** la ventana viva de la propia
/// aplicación (por eso «no abre el edge»). Las reglas: (1) <c>OpenAsync</c> **cierra el contexto anterior**
/// con su cierre normal antes de abrir otro (cero huérfanos y la app nunca se mata a sí misma); (2) el
/// cierre del contexto anterior **tolera** el fallo y la apertura continúa; y (3) al destruir el navegador
/// no queda nada abierto. Ninguna prueba abre Edge de verdad: el conductor falso de Playwright entrega
/// contextos de mentira que anotan cada llamada, igual que el doble de página que ya usa la suite.
/// </summary>
public sealed class OutlookBrowserContextLifecycleTests : IDisposable
{
    private readonly TempDirectory _files = new();

    public void Dispose() => _files.Dispose();

    [Fact]
    public async Task S172_la_segunda_apertura_cierra_el_contexto_anterior_antes_de_abrir_otro()
    {
        FakePlaywrightDriver driver = new();
        PlaywrightOutlookBrowser browser = NewBrowser(driver);

        await browser.OpenAsync();
        await browser.OpenAsync();

        // Dos aperturas, dos contextos: el segundo no sobrescribe al primero sin cerrarlo.
        Assert.Equal(["launch", "close", "launch"], driver.Sequence);
        Assert.Equal(2, driver.Contexts.Count);
        Assert.Equal(1, driver.Contexts[0].CloseCalls);
        Assert.Equal(0, driver.Contexts[1].CloseCalls);
    }

    [Fact]
    public async Task S172_si_el_cierre_del_contexto_anterior_falla_la_apertura_sigue()
    {
        FakePlaywrightDriver driver = new();
        PlaywrightOutlookBrowser browser = NewBrowser(driver);

        await browser.OpenAsync();
        driver.Contexts[0].FailClose = true;

        // El cierre anterior puede fallar (la ventana ya se fue, por ejemplo): la apertura continúa.
        await browser.OpenAsync();

        Assert.Equal(2, driver.Contexts.Count);
        OutlookBrowserGate gate = await browser.InspectAsync();
        Assert.NotEqual(OutlookBrowserGate.Unknown, gate);
    }

    [Fact]
    public async Task S172_al_destruir_el_navegador_no_queda_nada_abierto()
    {
        FakePlaywrightDriver driver = new();
        PlaywrightOutlookBrowser browser = NewBrowser(driver);
        await browser.OpenAsync();

        await browser.DisposeAsync();

        Assert.Equal(["launch", "close"], driver.Sequence);
        Assert.Equal(1, driver.Contexts[0].CloseCalls);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => browser.InspectAsync());
    }

    private PlaywrightOutlookBrowser NewBrowser(FakePlaywrightDriver driver)
    {
        PlaywrightOutlookBrowser browser = new(
            Path.Combine(_files.Path, "perfil"),
            new EdgeProcessSourceNever());
        browser.PlaywrightOverride = driver.CreatePlaywright();

        return browser;
    }

    /// <summary>Fuente de procesos sin procesos: el limpiador no tiene nada que cerrar en estas pruebas.</summary>
    private sealed class EdgeProcessSourceNever : IOutlookEdgeProcessSource
    {
        public IReadOnlyList<OutlookEdgeProcessSnapshot> ListEdgeProcesses() => [];

        public bool TryCloseWindow(int processId, TimeSpan wait) => true;

        public bool TryForceKill(int processId) => true;
    }
}
