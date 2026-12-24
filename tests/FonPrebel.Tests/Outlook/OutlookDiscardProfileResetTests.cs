using System.IO;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S176 (T123, spec 0.69): el descarte de la sesión en el navegador propio cierra Edge y borra la
/// carpeta del perfil propio de la aplicación, que se vuelve a crear con la pre-semilla —las cookies
/// no bastan porque el perfil de Edge está firmado con una cuenta Microsoft y esa sesión del navegador
/// vuelve a autenticar Outlook por SSO (evidencia del 24/12/2026: tras el descarte, Edge reabre directo
/// en el buzón de la otra cuenta)—. Si el perfil no se puede borrar, el descarte no se finge: falla con
/// su motivo real. Ninguna prueba abre Edge de verdad: el navegador corre sobre el conductor falso de
/// Playwright, igual que las pruebas del ciclo de vida del contexto propio (S172).
/// </summary>
public sealed class OutlookDiscardProfileResetTests : IDisposable
{
    private readonly TempDirectory _files = new();

    public void Dispose() => _files.Dispose();

    private string Profile => Path.Combine(_files.Path, "perfil");

    [Fact]
    public async Task S176_al_descartar_la_sesion_edge_se_cierra_y_el_perfil_propio_se_borra_y_recrea()
    {
        Directory.CreateDirectory(Path.Combine(Profile, "Default"));
        File.WriteAllText(Path.Combine(Profile, "Default", "Cookies"), "sesion-de-la-cuenta-registrada");

        FakePlaywrightDriver driver = new();
        PlaywrightOutlookBrowser browser = new(Profile, new EdgeProcessSourceNever());
        browser.PlaywrightOverride = driver.CreatePlaywright();

        await browser.OpenAsync();
        await browser.DiscardSessionAsync();

        // Edge se cerró antes de borrar el perfil: el contexto anterior recibió su cierre normal.
        Assert.Equal(["launch", "close"], driver.Sequence);

        // La sesión vieja no queda en el disco y el perfil vuelve a estar pre-sembrado (S169).
        Assert.False(File.Exists(Path.Combine(Profile, "Default", "Cookies")));
        Assert.True(File.Exists(Path.Combine(Profile, "Default", "First Run")));
        Assert.True(File.Exists(Path.Combine(Profile, "Default", "Preferences")));
    }

    [Fact]
    public async Task S176_si_el_perfil_no_se_puede_borrar_el_descarte_no_se_finge()
    {
        Directory.CreateDirectory(Path.Combine(Profile, "Default"));
        string locked = Path.Combine(Profile, "Default", "Cookies");
        File.WriteAllText(locked, "sesion-de-la-cuenta-registrada");

        FakePlaywrightDriver driver = new();
        PlaywrightOutlookBrowser browser = new(Profile, new EdgeProcessSourceNever());
        browser.PlaywrightOverride = driver.CreatePlaywright();
        await browser.OpenAsync();

        await using FileStream stream = new(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        OutlookProfileResetException failure = await Assert.ThrowsAsync<OutlookProfileResetException>(
            () => browser.DiscardSessionAsync());

        Assert.Equal(["launch", "close"], driver.Sequence);
        Assert.True(File.Exists(locked));
        Assert.NotNull(failure.InnerException);
        Assert.DoesNotContain('\\', failure.Message);
        Assert.DoesNotContain('/', failure.Message);
    }
}
