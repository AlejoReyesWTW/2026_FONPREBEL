using System.IO;
using System.Text.Json;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S176 (T123, spec 0.69): el descarte de la sesión de Outlook borra <b>exactamente</b> la carpeta del
/// perfil propio de la aplicación y la vuelve a crear con la pre-semilla de S169. Las cookies no bastan:
/// el perfil de Edge está firmado con una cuenta Microsoft y esa sesión del navegador vuelve a
/// autenticar Outlook por SSO después de limpiar sólo cookies (evidencia del 24/12/2026: tras el
/// descarte, Edge reabre directo en el buzón de la otra cuenta, «Email - … - Outlook»). Las reglas de
/// seguridad son innegociables: sólo se borra la carpeta cuyo camino llega exacto —jamás el Edge
/// personal del analista, nunca una carpeta parecida (<c>Outlook2</c>, <c>Outlook_Bak</c>) y nada fuera
/// del perfil propio—; el borrado es tolerante a archivos que Edge tarda en soltar; y si aun así no se
/// puede borrar, el descarte <b>no se finge</b>: el fallo se informa con su motivo real.
/// </summary>
public sealed class EdgeProfileResetTests : IDisposable
{
    private readonly TempDirectory _root = new();

    public void Dispose() => _root.Dispose();

    /// <summary>La carpeta padre del perfil propio, como el <c>Edge</c> real dentro de los datos locales.</summary>
    private string EdgeRoot => Path.Combine(_root.Path, "Edge");

    /// <summary>La carpeta exacta del perfil propio de la aplicación.</summary>
    private string Profile => Path.Combine(EdgeRoot, "Outlook");

    private static void SeedSessionProfile(string profileDirectory)
    {
        Directory.CreateDirectory(Path.Combine(profileDirectory, "Default"));
        File.WriteAllText(Path.Combine(profileDirectory, "Default", "Cookies"), "sesion-de-la-cuenta-registrada");
        File.WriteAllText(Path.Combine(profileDirectory, "Local State"), "{\"os_crypt\":{}}");
        File.WriteAllText(
            Path.Combine(profileDirectory, "Default", "Preferences"),
            "{\"profile\":{\"exit_type\":\"Crashed\"}}");
    }

    [Fact]
    public void S176_descartar_borra_el_perfil_propio_y_lo_vuelve_a_crear_con_la_pre_semilla()
    {
        SeedSessionProfile(Profile);
        string cookies = Path.Combine(Profile, "Default", "Cookies");

        EdgeProfileInitializer.ResetForDiscardAsync(Profile).GetAwaiter().GetResult();

        // La sesión vieja no queda en el disco: cookies, estado local y preferencias del perfil viejo, fuera.
        Assert.False(File.Exists(cookies));
        Assert.False(File.Exists(Path.Combine(Profile, "Local State")));

        // La carpeta vuelve a existir, vacía y con la pre-semilla de S169 (sin pantalla de bienvenida).
        Assert.True(File.Exists(Path.Combine(Profile, "Default", "First Run")));
        using JsonDocument document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(Profile, "Default", "Preferences")));

        Assert.True(document.RootElement.GetProperty("profile").GetProperty("exited_cleanly").GetBoolean());
        Assert.Equal(
            new[] { "First Run", "Preferences" },
            Directory
                .GetFiles(Path.Combine(Profile, "Default"), "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Fact]
    public void S176_las_carpetas_vecinas_del_perfil_jamas_se_tocan()
    {
        SeedSessionProfile(Profile);
        SeedSessionProfile(Path.Combine(EdgeRoot, "Outlook2"));
        SeedSessionProfile(Path.Combine(EdgeRoot, "Outlook_Bak"));
        SeedSessionProfile(Path.Combine(_root.Path, "Microsoft", "Edge"));

        EdgeProfileInitializer.ResetForDiscardAsync(Profile).GetAwaiter().GetResult();

        // «Outlook2», «Outlook_Bak» y el Edge personal del analista (otro árbol) siguen intactos.
        Assert.True(File.Exists(Path.Combine(EdgeRoot, "Outlook2", "Default", "Cookies")));
        Assert.True(File.Exists(Path.Combine(EdgeRoot, "Outlook_Bak", "Default", "Cookies")));
        Assert.True(File.Exists(Path.Combine(_root.Path, "Microsoft", "Edge", "Default", "Cookies")));
        Assert.True(File.Exists(Path.Combine(EdgeRoot, "Outlook2", "Local State")));
        Assert.True(File.Exists(Path.Combine(EdgeRoot, "Outlook_Bak", "Local State")));
    }

    [Fact]
    public void S176_nada_fuera_de_la_carpeta_exacta_del_perfil_propio_se_borra()
    {
        SeedSessionProfile(Profile);
        string outsideFile = Path.Combine(_root.Path, "documento-ajeno.txt");
        File.WriteAllText(outsideFile, "no es del perfil");
        string siblingFile = Path.Combine(EdgeRoot, "ajeno.txt");
        File.WriteAllText(siblingFile, "hermano del perfil, no es del perfil");

        EdgeProfileInitializer.ResetForDiscardAsync(Profile).GetAwaiter().GetResult();

        Assert.True(File.Exists(outsideFile));
        Assert.True(File.Exists(siblingFile));
        Assert.False(File.Exists(Path.Combine(Profile, "Default", "Cookies")));
    }

    [Fact]
    public async Task S176_con_un_archivo_del_perfil_bloqueado_el_descarte_no_se_finge()
    {
        SeedSessionProfile(Profile);
        string locked = Path.Combine(Profile, "Default", "Cookies");
        await using FileStream stream = new(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        OutlookProfileResetException failure = await Assert.ThrowsAsync<OutlookProfileResetException>(
            () => EdgeProfileInitializer.ResetForDiscardAsync(Profile));

        // El perfil no quedó borrado y presentado como descartado: el fallo se informa.
        Assert.True(File.Exists(locked));
        Assert.NotNull(failure.InnerException);

        // El motivo público es corto y seguro, sin rutas del usuario; el detalle técnico queda en la interna.
        Assert.DoesNotContain('\\', failure.Message);
        Assert.DoesNotContain('/', failure.Message);
    }
}
