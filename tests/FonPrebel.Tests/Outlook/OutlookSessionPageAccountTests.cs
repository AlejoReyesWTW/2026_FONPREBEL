using System.IO;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Playwright;
using Serilog.Core;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S179 (T126, spec 0.72): la lectura de la cuenta de la página de Outlook —los marcadores del control de
/// cuenta y el barrido del contenido (título del documento, HTML completo y textos visibles), mejor
/// esfuerzo—. La lectura devuelve el conjunto de correos con forma de cuenta que la página muestra, sin
/// decidir sola: la decisión la toma el motor de sesión con la cuenta configurada. Queda vacía cuando no se
/// leyó nada: nunca inventa una cuenta.
/// </summary>
public sealed class OutlookSessionPageAccountTests
{
    private const string ConfiguredAddress = "seguros.fonprebel@ejemplo.test";
    private const string OtherAddress = "jhonatan.pedraza@empresa.test";

    [Fact]
    public async Task S179_el_barrido_del_contenido_encuentra_el_correo_cuando_los_marcadores_no_lo_dan()
    {
        (PlaywrightOutlookBrowser browser, TestLogging logs) = await NewBrowser(state =>
        {
            // Ningún marcador visible: el correo sólo aparece en el contenido de la página.
            state.PageEmails.Add(ConfiguredAddress);
        });

        using (logs)
        {
            IReadOnlyList<string> emails = await browser.ReadSessionAccountEmailsAsync();

            Assert.Equal(new[] { ConfiguredAddress }, emails);
        }
    }

    [Fact]
    public async Task S179_la_lectura_combina_los_marcadores_y_el_barrido_sin_duplicar()
    {
        (PlaywrightOutlookBrowser browser, TestLogging logs) = await NewBrowser(state =>
        {
            state.VisibleSelectors.Add("#OwaMeControl");
            state.ElementTexts["#OwaMeControl"] = "Fonprebel Seguros <" + ConfiguredAddress + ">";
            state.PageEmails.Add(ConfiguredAddress);
            state.PageEmails.Add(OtherAddress);
        });

        using (logs)
        {
            IReadOnlyList<string> emails = await browser.ReadSessionAccountEmailsAsync();

            Assert.Equal(2, emails.Count);
            Assert.Contains(ConfiguredAddress, emails);
            Assert.Contains(OtherAddress, emails);
        }
    }

    [Fact]
    public async Task S179_sin_correos_en_la_pagina_la_lectura_devuelve_vacio_y_no_inventa()
    {
        (PlaywrightOutlookBrowser browser, TestLogging logs) = await NewBrowser(_ => { });

        using (logs)
        {
            Assert.Empty(await browser.ReadSessionAccountEmailsAsync());
        }
    }

    [Fact]
    public async Task S179_los_marcadores_de_la_cuenta_incluyen_el_atributo_data_user()
    {
        Assert.Contains("[data-user]", OutlookAccountSelectors.SessionAccountMarkers);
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

/// <summary>Parte de la página de mentira con el barrido del contenido de S179 (spec 0.72).</summary>
public sealed partial class FakeOutlookPageState
{
    /// <summary>S179: correos que el barrido del contenido de la página encuentra; los prepara la prueba.</summary>
    public List<string> PageEmails { get; } = [];

    /// <summary>S179: el guion del barrido se reconoce por el HTML del documento que lee.</summary>
    public bool IsPageEmailSweepScript(string expression) =>
        expression.Contains("document.documentElement", StringComparison.OrdinalIgnoreCase);
}
