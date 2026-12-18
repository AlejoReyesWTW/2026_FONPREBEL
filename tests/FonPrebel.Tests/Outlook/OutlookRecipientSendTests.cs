using System.IO;
using System.Reflection;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S94/T42: el destinatario se escribe con teclado real y sólo queda confirmado cuando el campo se vacía o
/// aparece una ficha real, y el botón Enviar se espera hasta que algún candidato visible quede habilitado.
/// S137/T83: además, el doble de página vive en cada prueba (nada de estado estático) y el plazo de cada paso
/// del envío tiene holgura para que un turno del hilo que llega tarde no cambie el resultado del guion.
/// </summary>
public sealed class OutlookRecipientSendTests
{
    /// <summary>S137/T83: retraso simulado de un turno del hilo bajo la suite completa en paralelo.</summary>
    private static readonly TimeSpan RetrasoDelPool = TimeSpan.FromMilliseconds(400);

    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string DisabledSend = "[data-automationid=\"splitButtonPrimaryButton\"]";
    private const string Recipient = "destinatario@ejemplo.test";

    [Fact]
    public async Task Texto_escrito_en_To_sin_chip_no_cuenta_como_confirmado_y_falla_sin_pulsar_Enviar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false };
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state, DiscardEnglish);
        state.OnClick = selector =>
        {
            if (selector == DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.RecipientFailureReason, result.FailureReason);
        Assert.Contains("type:" + ToEnglish + ":" + Recipient, state.Actions);
        Assert.DoesNotContain("fill:" + ToEnglish, state.Actions);
        Assert.Equal(Recipient, state.FieldTexts[ToEnglish]);
        Assert.DoesNotContain(Recipient, state.ConfirmedRecipients);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);
    }

    [Fact]
    public async Task Tecleo_real_y_Enter_confirman_el_destinatario_y_habilitan_Enviar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.DisabledSelectors.Add(SendEnglish);
        state.OnPress = (selector, key) =>
        {
            if (selector == ToEnglish
                && key == "Enter"
                && state.ConfirmedRecipients.Contains(Recipient))
            {
                state.DisabledSelectors.Remove(SendEnglish);
            }
        };
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("type:" + ToEnglish + ":" + Recipient, state.Actions);
        Assert.DoesNotContain("fill:" + ToEnglish, state.Actions);
        Assert.Contains("press:" + ToEnglish + ":Enter", state.Actions);
        Assert.Contains(Recipient, state.ConfirmedRecipients);
        Assert.Equal(string.Empty, state.FieldTexts[ToEnglish]);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_Enter_no_vacia_el_campo_prueba_Tab_una_vez_mas_y_confirma()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false, ConfirmEmailOnTab = true };
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state);
        state.OnPress = (selector, key) =>
        {
            if (selector == ToEnglish && key == "Tab" && state.ConfirmedRecipients.Contains(Recipient))
            {
                state.DisabledSelectors.Remove(SendEnglish);
            }
        };
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("press:" + ToEnglish + ":Tab", state.Actions);
        Assert.Contains(Recipient, state.ConfirmedRecipients);
        Assert.Equal(string.Empty, state.FieldTexts[ToEnglish]);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_Enviar_nunca_se_habilita_espera_el_plazo_y_devuelve_el_motivo_estable()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state, DiscardEnglish);
        state.OnClick = selector =>
        {
            if (selector == DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.SendDisabledReason, result.FailureReason);
        Assert.True(state.EnabledChecks >= 2);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_Enviar_se_habilita_tras_unos_sondeos_se_pulsa_el_habilitado()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state);
        int probes = 0;
        state.OnEnabledCheck = selector =>
        {
            if (selector == SendEnglish && ++probes >= 2)
            {
                state.DisabledSelectors.Remove(SendEnglish);
            }
        };
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.True(probes >= 2);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_un_selector_Enviar_visible_esta_deshabilitado_pero_otro_visible_habilitado_se_usa_el_habilitado()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.VisibleSelectors.Add(DisabledSend);
        state.DisabledSelectors.Add(DisabledSend);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + SendEnglish, state.Actions);
        Assert.DoesNotContain("click:" + DisabledSend, state.Actions);
    }

    [Fact]
    public void El_estado_del_doble_vive_en_cada_prueba_y_no_en_campos_estaticos()
    {
        foreach (Type doble in new[] { typeof(FakeOutlookPageState), typeof(FakeOutlookBrowser) })
        {
            FieldInfo[] estaticos = [.. doble
                .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(campo => !campo.IsInitOnly && !campo.IsLiteral)];

            Assert.Empty(estaticos);
        }
    }

    [Fact]
    public async Task Sesion_abierta_y_sesion_cerrada_en_paralelo_no_se_pisan_el_estado()
    {
        const int Rondas = 8;
        Task<(OutlookSendResult Result, FakeOutlookPageState State)[]> abiertas =
            Task.Run(() => RepetirAsync(Rondas, EnviarConSesionAbiertaAsync));
        Task<(OutlookSendResult Result, FakeOutlookPageState State)[]> cerradas =
            Task.Run(() => RepetirAsync(Rondas, EnviarConSesionCerradaAsync));

        (OutlookSendResult Result, FakeOutlookPageState State)[][] guiones =
            await Task.WhenAll(abiertas, cerradas);

        Assert.All(guiones[0], guion =>
        {
            Assert.Equal(OutlookSendOutcome.Sent, guion.Result.Outcome);
            Assert.Contains("click:" + SendEnglish, guion.State.Actions);
            Assert.DoesNotContain("#i0116", guion.State.VisibleSelectors);
        });
        Assert.All(guiones[1], guion =>
        {
            Assert.Equal(OutlookSendOutcome.SessionExpired, guion.Result.Outcome);
            Assert.Empty(guion.State.Actions);
            Assert.Contains("#i0116", guion.State.VisibleSelectors);
        });
    }

    [Fact]
    public async Task Un_turno_del_hilo_que_llega_tarde_no_cambia_el_resultado_del_envio()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };
        int escrituras = 0;
        // S137/T83: el primer llenado del Asunto se revierte 400 ms tarde, como cuando la suite completa tiene
        // el pool ocupado; el reintento tiene que seguir dentro del plazo del paso.
        state.OnFill = (selector, _) =>
        {
            if (selector == SubjectEnglish && escrituras++ == 0)
            {
                Thread.Sleep(RetrasoDelPool);
                state.FieldTexts[selector] = string.Empty;
            }
        };
        state.OnType = selector =>
        {
            if (selector == SubjectEnglish)
            {
                state.FieldTexts[selector] = string.Empty;
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + SendEnglish, state.Actions);
        Assert.Equal(2, escrituras);
    }

    private static async Task<(OutlookSendResult Result, FakeOutlookPageState State)[]> RepetirAsync(
        int rondas,
        Func<Task<(OutlookSendResult Result, FakeOutlookPageState State)>> guion)
    {
        List<(OutlookSendResult Result, FakeOutlookPageState State)> resultados = [];

        for (int ronda = 0; ronda < rondas; ronda++)
        {
            resultados.Add(await guion());
        }

        return [.. resultados];
    }

    private static async Task<(OutlookSendResult Result, FakeOutlookPageState State)> EnviarConSesionAbiertaAsync()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        return (result, state);
    }

    private static async Task<(OutlookSendResult Result, FakeOutlookPageState State)> EnviarConSesionCerradaAsync()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add("#i0116");
        AddComposer(state);

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        return (result, state);
    }

    private static void AddComposer(FakeOutlookPageState state, params string[] extraSelectors)
    {
        state.VisibleSelectors.Add(ComposeEnglish);
        state.RevealOnClick(
            ComposeEnglish,
            [SubjectEnglish, ToEnglish, BodyEnglish, SendEnglish, .. extraSelectors]);
    }

    private static string CreateAttachment(TempDirectory files)
    {
        string path = Path.Combine(files.Path, "documento.pdf");
        File.WriteAllBytes(path, [0x25, 0x50, 0x44, 0x46]);

        return path;
    }

    private static PlaywrightOutlookBrowser NewBrowser(
        FakeOutlookPageState state,
        TempDirectory files,
        Serilog.ILogger? logger = null)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(files.Path, "perfil"),
            page,
            logger,
            TimeSpan.FromMilliseconds(OutlookSendTestClock.StepMilliseconds),
            TimeSpan.FromMilliseconds(OutlookSendTestClock.PollMilliseconds));
    }
}
