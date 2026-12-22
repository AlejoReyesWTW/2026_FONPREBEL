using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r27, r28 y r29 (spec 0.53, S150): la cuenta con la que está iniciada la sesión se lee del DOM real de
/// Outlook web (nunca se supone la configurada) y, con el mensaje ya compuesto, el «De» se comprueba antes de
/// pulsar «Enviar»: si no es la cuenta configurada, no se envía y el motivo lo dice.
/// </summary>
public sealed class OutlookComposerFromTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string FromButton = "[data-automationid=\"fromButton\"]";
    private const string AccountControl = "#OwaMeControl";
    private const string Recipient = "destinatario@ejemplo.test";
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string OtherAccount = "cuenta.anterior@ejemplo.test";

    [Fact]
    public async Task S150_un_De_distinto_del_configurado_no_pulsa_Enviar_y_devuelve_el_motivo()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, FromButton);
        state.ElementTexts[FromButton] = "Fonprebel anterior <" + OtherAccount + ">";
        state.OnClick = selector =>
        {
            if (selector is SendEnglish or DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment) { ExpectedFrom = Account });

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.FromMismatchReason, result.FailureReason);
        Assert.DoesNotContain("@", result.FailureReason!, StringComparison.Ordinal);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);
    }

    [Fact]
    public async Task S150_un_De_igual_al_configurado_envia_como_antes()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, FromButton);
        state.ElementTexts[FromButton] = "FONPREBEL <" + Account.ToUpperInvariant() + ">";
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment) { ExpectedFrom = Account });

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    /// <summary>
    /// Criterio conservador cuando el campo «De» no se puede leer: Outlook de una sola cuenta no siempre pinta la
    /// fila del remitente, así que no se inventa un «De» ni se bloquea el envío; la primera barrera —la cuenta de
    /// la sesión comprobada— sigue en pie y el envío continúa como antes.
    /// </summary>
    [Fact]
    public async Task S150_sin_De_legible_el_envio_sigue_apoyado_en_la_cuenta_de_la_sesion_comprobada()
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
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment) { ExpectedFrom = Account });

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task S150_sin_remitente_esperado_en_el_mensaje_el_compositor_no_cambia_su_comportamiento()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, FromButton);
        state.ElementTexts[FromButton] = OtherAccount;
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
    }

    [Fact]
    public async Task S150_la_cuenta_de_la_sesion_se_lee_del_control_de_cuenta_del_DOM_real()
    {
        using TempDirectory files = new();
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add(AccountControl);
        state.ElementTexts[AccountControl] = "FONPREBEL Seguros " + OtherAccount;

        PlaywrightOutlookBrowser browser = NewBrowser(state, files);

        Assert.Equal(OtherAccount, await browser.GetSignedInAccountAsync());
    }

    [Fact]
    public async Task S150_la_cuenta_de_la_sesion_tambien_se_lee_de_su_aria_label()
    {
        using TempDirectory files = new();
        const string AccountButton = "button[aria-label*=\"Cuenta\" i]";
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add(AccountButton);
        state.SetElementAttribute(AccountButton, "aria-label", "Cuenta: " + OtherAccount);

        PlaywrightOutlookBrowser browser = NewBrowser(state, files);

        Assert.Equal(OtherAccount, await browser.GetSignedInAccountAsync());
    }

    [Fact]
    public async Task S150_sin_control_de_cuenta_legible_la_cuenta_de_la_sesion_es_desconocida_y_no_la_configurada()
    {
        using TempDirectory files = new();
        FakeOutlookPageState state = new();

        PlaywrightOutlookBrowser browser = NewBrowser(state, files);

        Assert.Null(await browser.GetSignedInAccountAsync());
    }

    private static void AddComposer(FakeOutlookPageState state, params string[] extraSelectors)
    {
        state.VisibleSelectors.Add(ComposeEnglish);
        state.RevealOnClick(
            ComposeEnglish,
            [SubjectEnglish, ToEnglish, BodyEnglish, SendEnglish, DiscardEnglish, .. extraSelectors]);
    }

    private static string CreateAttachment(TempDirectory files)
    {
        string path = Path.Combine(files.Path, "documento.pdf");
        File.WriteAllBytes(path, [0x25, 0x50, 0x44, 0x46]);

        return path;
    }

    private static PlaywrightOutlookBrowser NewBrowser(FakeOutlookPageState state, TempDirectory files)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(files.Path, "perfil"),
            page,
            logger: null,
            TimeSpan.FromMilliseconds(OutlookSendTestClock.StepMilliseconds),
            TimeSpan.FromMilliseconds(OutlookSendTestClock.PollMilliseconds));
    }
}
