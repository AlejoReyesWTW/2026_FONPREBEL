using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S174 (T121, spec 0.67): cuando la pantalla quedó sin reconocer, el resultado del motor —y con él el
/// mini-log de la tarjeta de Conexiones y la bitácora— dice qué se vio: título de la página, sólo el
/// dominio de la dirección y el primer control reconocible, o «ninguno de los marcadores esperados». El
/// diagnóstico es corto y seguro: sin correos (enmascarados), sin rutas del usuario y sin la contraseña.
/// </summary>
public sealed class OutlookScreenSeenTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    /// <summary>
    /// S174: dos intentos fallidos sobre una pantalla que quedó sin reconocer —el caso del analista: tras
    /// el descarte la ventana no se reconoce y el mensaje engañoso no decía qué había delante— llegan con
    /// el diagnóstico de lo que se vio, sin correos, sin rutas y sin secretos.
    /// </summary>
    [Fact]
    public async Task S174_con_la_pantalla_sin_reconocer_el_resultado_dice_que_se_vio()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.Rejected, OutlookSignInOutcome.Rejected);
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "Panel desconocido de seguros.fonprebel@ejemplo.test",
            "https://paginarara.ejemplo/panel?correo=seguros.fonprebel@ejemplo.test",
            ["el botón Comenzar"]);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Contains("Se vio: título «Panel desconocido de usuario@dominio»", result.Message, StringComparison.Ordinal);
        Assert.Contains("sitio paginarara.ejemplo", result.Message, StringComparison.Ordinal);
        Assert.Contains("se vio «el botón Comenzar»", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("panel", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("C:", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, result.Message, StringComparison.Ordinal);

        // La bitácora también dice qué se vio, con los mismos recaudos (S75 y S174).
        string log = string.Join('\n', context.ExecutionLogLines());

        Assert.Contains("se vio «el botón Comenzar»", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    /// <summary>S174: una pantalla sin controles reconocibles se informa como «ninguno de los marcadores esperados».</summary>
    [Fact]
    public async Task S174_sin_controles_reconocibles_el_diagnostico_dice_que_no_hubo_marcadores()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.Rejected, OutlookSignInOutcome.Rejected);
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "Página sin nada reconocible",
            "https://paginarara.ejemplo/panel",
            []);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Contains(
            "Se vio: título «Página sin nada reconocible», sitio paginarara.ejemplo, " +
            "ninguno de los marcadores esperados.",
            result.Message,
            StringComparison.Ordinal);
    }

    /// <summary>S174: una pantalla reconocida no agrega diagnóstico ni lo deja colgado en la siguiente operación.</summary>
    [Fact]
    public async Task S174_una_pantalla_reconocida_no_agrega_diagnostico()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.DoesNotContain("Se vio:", result.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174: el reingreso deja el resultado con el diagnóstico en la tarjeta de Conexiones vía el mini-log;
    /// acá se comprueba el texto que viaja: corto, sin correos y sin rutas.
    /// </summary>
    [Fact]
    public async Task S174_el_reingreso_lleva_el_diagnostico_en_su_mensaje()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        await context.WriteRegisteredSessionAccountAsync(OtherAccount);
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.Rejected, OutlookSignInOutcome.Rejected);
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "Panel desconocido de seguros.fonprebel@ejemplo.test",
            "https://paginarara.ejemplo/panel?correo=seguros.fonprebel@ejemplo.test",
            ["el botón Comenzar"]);

        OutlookSessionResult result = await context.Service
            .EnsureSessionAsync(mode: OutlookSessionMode.Renew)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Contains("Se vio:", result.Message, StringComparison.Ordinal);
        Assert.Contains("se vio «el botón Comenzar»", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", result.Message, StringComparison.Ordinal);
    }
}
