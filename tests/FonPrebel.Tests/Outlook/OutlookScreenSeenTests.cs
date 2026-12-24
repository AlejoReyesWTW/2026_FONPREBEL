using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S174 (T121, spec 0.67) ajustado a S180 (spec 0.73): cuando la pantalla queda sin reconocer al abrir
/// Outlook, la bitácora dice qué se vio —título de la página, sólo el dominio de la dirección y el primer
/// control reconocible, o «ninguno de los marcadores esperados»— sin correos, sin rutas del usuario y sin la
/// contraseña. El motivo que llega a la tarjeta en el camino manual es el texto exacto de S180; el
/// diagnóstico de lo que se vio vive en la bitácora de ejecución, que es donde el analista lo revisa.
/// </summary>
public sealed class OutlookScreenSeenTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    [Fact]
    public async Task S174_con_la_pantalla_sin_reconocer_la_bitacora_dice_que_se_vio()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.Unknown;
        context.Browser.WindowClosed = true;
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "Panel desconocido de seguros.fonprebel@ejemplo.test",
            "https://paginarara.ejemplo/panel?correo=seguros.fonprebel@ejemplo.test",
            ["el botón Comenzar"]);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        // El motivo de la tarjeta es el texto exacto del camino manual; aquí la ventana se cerró antes de entrar.
        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(
            OutlookSessionService.WindowClosedBeforeSignInMessage,
            result.Message);
        Assert.DoesNotContain(Account, result.Message, StringComparison.Ordinal);

        // La bitácora dice qué se vio, con los mismos recaudos (S75 y S174).
        string log = string.Join('\n', context.ExecutionLogLines());

        Assert.Contains("Pantalla de Outlook no reconocida", log, StringComparison.Ordinal);
        Assert.Contains("título «Panel desconocido de usuario@dominio»", log, StringComparison.Ordinal);
        Assert.Contains("dirección paginarara.ejemplo/panel", log, StringComparison.Ordinal);
        Assert.Contains("se vio «el botón Comenzar»", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, log, StringComparison.Ordinal);
        Assert.DoesNotContain("correo=", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
    }

    /// <summary>S174: una pantalla sin controles reconocibles se informa como «ninguno de los marcadores esperados».</summary>
    [Fact]
    public async Task S174_sin_controles_reconocibles_el_diagnostico_dice_que_no_hubo_marcadores()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.Unknown;
        context.Browser.WindowClosed = true;
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "Página sin nada reconocible",
            "https://paginarara.ejemplo/panel",
            []);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);

        string log = string.Join('\n', context.ExecutionLogLines());

        Assert.Contains(
            "se vio título «Página sin nada reconocible», sitio paginarara.ejemplo, " +
            "ninguno de los marcadores esperados",
            log);
    }

    /// <summary>S174: una pantalla reconocida no agrega diagnóstico ni lo deja colgado en la siguiente operación.</summary>
    [Fact]
    public async Task S174_una_pantalla_reconocida_no_agrega_diagnostico()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        RecordingConfirmationDialog dialog = new() { Response = true };
        context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.MenuIdentity = Account;
        bool firstInspect = true;
        context.Browser.OnInspect = () =>
        {
            if (firstInspect)
            {
                firstInspect = false;

                return;
            }

            context.Browser.Gate = OutlookBrowserGate.SessionActive;
        };

        OutlookSessionResult result = await context
            .ServiceFor(context.Browser, dialog)
            .EnsureSessionAsync()
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.DoesNotContain("Se vio:", result.Message, StringComparison.Ordinal);

        string log = string.Join('\n', context.ExecutionLogLines());

        Assert.DoesNotContain("Pantalla de Outlook no reconocida", log, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174/S180: el reingreso que termina con la ventana cerrada deja en la tarjeta el motivo exacto del
    /// camino manual y en la bitácora el diagnóstico de lo que se vio.
    /// </summary>
    [Fact]
    public async Task S174_el_reingreso_deja_el_motivo_exacto_y_la_bitacora_dice_que_se_vio()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.Unknown;
        context.Browser.WindowClosed = true;
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "Panel desconocido de seguros.fonprebel@ejemplo.test",
            "https://paginarara.ejemplo/panel?correo=seguros.fonprebel@ejemplo.test",
            ["el botón Comenzar"]);

        OutlookSessionResult result = await context.Service
            .EnsureSessionAsync(mode: OutlookSessionMode.Renew)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(
            OutlookSessionService.WindowClosedBeforeSignInMessage,
            result.Message);
        Assert.DoesNotContain(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", result.Message, StringComparison.Ordinal);

        string log = string.Join('\n', context.ExecutionLogLines());

        Assert.Contains("se vio «el botón Comenzar»", log, StringComparison.Ordinal);
    }
}
