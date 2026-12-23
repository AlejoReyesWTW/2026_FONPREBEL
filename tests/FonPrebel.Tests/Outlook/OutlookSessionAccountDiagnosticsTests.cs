using System.IO;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Playwright;
using Serilog.Core;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S166 (T113, spec 0.61): el diagnóstico enmascarado de la cuenta de la sesión. Ya no es el mecanismo de la
/// regla —la decisión la da la cuenta registrada—, pero cada lectura de la cuenta del DOM deja en la bitácora
/// la <b>forma</b> de los candidatos encontrados: etiqueta, id, data-automationid y aria-label, con cualquier
/// correo enmascarado como «usuario@dominio» y los identificadores largos recortados. Nunca una dirección
/// completa: esas líneas son las que el analista manda para fijar los marcadores reales de la bandeja.
/// </summary>
public sealed class OutlookSessionAccountDiagnosticsTests
{
    private const string HiddenAddress = "jhonatan.pedraza@empresa.test";

    [Fact]
    public async Task S166_cuando_la_cuenta_no_se_puede_leer_la_bitacora_guarda_la_forma_de_los_candidatos_enmascarada()
    {
        (PlaywrightOutlookBrowser browser, TestLogging logs) = await NewBrowser(state =>
        {
            state.VisibleSelectors.Add("#OwaMeControl");
            state.ElementTexts["#OwaMeControl"] = "Mi cuenta";
            state.SetElementAttribute("#OwaMeControl", "data-automationid", "meControl_" + HiddenAddress);
            state.SetElementAttribute(
                "#OwaMeControl",
                "aria-label",
                "Menú de la cuenta conectada de este perfil de correo corporativo de la organización");
        });

        using (logs)
        {
            string? account = await browser.GetSignedInAccountAsync();

            Assert.Null(account);

            string log = logs.ExecutionLog();

            // La forma de los candidatos queda escrita, con el correo enmascarado y el identificador recortado.
            Assert.Contains("data-automationid=usuario@dominio", log, StringComparison.Ordinal);
            Assert.Contains("aria-label=«Menú de la cuenta conectada de este perfil", log, StringComparison.Ordinal);
            Assert.Contains("…»", log, StringComparison.Ordinal);
            Assert.Contains("texto=«Mi cuenta»", log, StringComparison.Ordinal);

            // Nunca una dirección de correo completa.
            Assert.DoesNotContain("@empresa.test", log, StringComparison.Ordinal);
            Assert.DoesNotContain("jhonatan.pedraza", log, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task S166_cuando_la_cuenta_si_se_puede_leer_la_bitacora_lo_dice_sin_escribir_la_direccion()
    {
        (PlaywrightOutlookBrowser browser, TestLogging logs) = await NewBrowser(state =>
        {
            state.VisibleSelectors.Add("#OwaMeControl");
            state.ElementTexts["#OwaMeControl"] = "Fonprebel Seguros <" + HiddenAddress + ">";
        });

        using (logs)
        {
            string? account = await browser.GetSignedInAccountAsync();

            Assert.Equal(HiddenAddress, account);

            string log = logs.ExecutionLog();

            Assert.Contains("se pudo leer", log, StringComparison.Ordinal);
            Assert.Contains("usuario@dominio", log, StringComparison.Ordinal);
            Assert.DoesNotContain("@empresa.test", log, StringComparison.Ordinal);
            Assert.DoesNotContain("jhonatan.pedraza", log, StringComparison.Ordinal);
        }
    }

    private static async Task<(PlaywrightOutlookBrowser, TestLogging)> NewBrowser(Action<FakeOutlookPageState> prepare)
    {
        TestLogging logs = new();
        FakeOutlookPageState state = new();
        prepare(state);
        IPage page = FakePlaywrightPage.Create(state);

        PlaywrightOutlookBrowser browser = new(
            Path.Combine(logs.Paths.Root, "perfil"),
            page,
            logs.Logger,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(1));

        return (browser, logs);
    }

    /// <summary>Bitácoras reales en una carpeta temporal, para leer lo que el analista va a leer.</summary>
    private sealed class TestLogging : IDisposable
    {
        private readonly TempDirectory _root = new();

        public TestLogging()
        {
            Paths = new AppPaths(_root.Path);
            Logger = FonPrebelLogging.CreateConfiguration(Paths).CreateLogger();
        }

        public AppPaths Paths { get; }

        public Serilog.Core.Logger Logger { get; }

        public string ExecutionLog() =>
            string.Join('\n', LogFileReader.ReadLastLines(Paths.ExecutionLogPath(DateOnly.FromDateTime(DateTime.Today)), 200));

        public void Dispose()
        {
            Logger.Dispose();
            _root.Dispose();
        }
    }
}
