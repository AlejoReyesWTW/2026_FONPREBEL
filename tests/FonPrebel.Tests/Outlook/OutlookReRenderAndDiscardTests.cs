using System.IO;
using System.Reflection;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S95/T43: el contenido del compositor se verifica de vuelta y sobrevive al re-render, el adjunto sólo cuenta
/// visible y cargado, el modal «Please wait to send» se cierra con OK y se reintenta, y un fallo previo cierra
/// de verdad el compositor antes del siguiente destinatario.
/// </summary>
public sealed class OutlookReRenderAndDiscardTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string Recipient = "destinatario@ejemplo.test";
    private const string ConfirmDiscard = "button:has-text(\"Discard\")";
    private const string DiscardDialog = "[role=\"dialog\"]";


    [Fact]
    public async Task El_re_render_que_borra_Asunto_y_cuerpo_una_vez_se_rellena_al_reintentar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        bool wiped = false;
        state.OnFieldRead = selector =>
        {
            if (!wiped
                && selector == BodyEnglish
                && state.FieldTexts.TryGetValue(BodyEnglish, out string? written)
                && written.Length > 0)
            {
                wiped = true;
                state.FieldTexts[SubjectEnglish] = string.Empty;
                state.FieldTexts[BodyEnglish] = string.Empty;
            }
        };
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };
        const string body = "Primer párrafo\n\nSegundo párrafo";

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 700).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto verificado", body, attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.True(wiped);
        Assert.True(state.FilledValues.Count(value => value == "Asunto verificado") >= 2);
        Assert.True(state.FilledValues.Count(value => value == "Primer párrafo") >= 2);
        Assert.Contains("Segundo párrafo", state.InsertedTexts);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task El_adjunto_solo_en_un_nodo_oculto_no_cuenta_y_falla_sin_pulsar_Enviar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { AttachmentAppearsOnSetFiles = false, HiddenAttachmentName = "documento.pdf" };
        AddComposer(state, DiscardEnglish);
        state.OnClick = selector =>
        {
            if (selector is DiscardEnglish or SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.AttachmentFailureReason, result.FailureReason);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);

        string script = Script("AttachmentVisibleScript");
        Assert.Contains("getClientRects", script, StringComparison.Ordinal);
        Assert.Contains("display", script, StringComparison.Ordinal);
        Assert.Contains("visibility", script, StringComparison.Ordinal);
        Assert.Contains("parentElement", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SubjectEnglish, "No se pudo escribir el asunto en Outlook.")]
    [InlineData(BodyEnglish, "No se pudo escribir el cuerpo del correo en Outlook.")]
    public async Task No_se_pulsa_Enviar_si_falta_Asunto_o_cuerpo(string field, string expectedReason)
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        state.OnFieldRead = selector =>
        {
            if (selector == field)
            {
                state.FieldTexts[selector] = string.Empty;
            }
        };
        state.OnClick = selector =>
        {
            if (selector is DiscardEnglish or SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(expectedReason, result.FailureReason);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Un_compositor_abierto_al_empezar_se_cierra_y_recupera_en_el_host_actual_antes_de_buscar_Nuevo_mensaje()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { Url = "https://outlook.cloud.microsoft/mail/" };
        state.VisibleSelectors.Add(SubjectEnglish);
        state.VisibleSelectors.Add(ToEnglish);
        state.VisibleSelectors.Add(BodyEnglish);
        state.VisibleSelectors.Add(SendEnglish);
        state.OnGoto = _ =>
        {
            state.VisibleSelectors.Clear();
            state.VisibleSelectors.Add(ComposeEnglish);
        };
        state.RevealOnClick(ComposeEnglish, SubjectEnglish, ToEnglish, BodyEnglish, SendEnglish);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        int gotoIndex = state.Actions.IndexOf("goto:https://outlook.cloud.microsoft/mail/");
        int composeIndex = state.Actions.IndexOf("click:" + ComposeEnglish);
        Assert.True(gotoIndex >= 0);
        Assert.True(composeIndex > gotoIndex);
    }

    [Fact]
    public async Task Un_fallo_previo_con_el_compositor_abierto_se_limpia_en_el_siguiente_destinatario()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { AttachmentAppearsOnSetFiles = false, Url = "https://outlook.cloud.microsoft/mail/" };
        AddComposer(state);
        bool recovered = false;
        state.OnGoto = _ =>
        {
            if (recovered)
            {
                state.VisibleSelectors.Clear();
                state.VisibleSelectors.Add(ComposeEnglish);
            }
        };
        state.OnClick = selector =>
        {
            if (selector == ComposeEnglish)
            {
                state.VisibleSelectors.Remove(ComposeEnglish);
            }
            else if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        PlaywrightOutlookBrowser browser = NewBrowser(state, files, timeoutMs: 450);
        OutlookSendResult first = await browser.SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));
        Assert.Equal(OutlookSendOutcome.Failed, first.Outcome);
        Assert.True(state.IsVisible(SubjectEnglish));

        recovered = true;
        state.AttachmentAppearsOnSetFiles = true;
        int mark = state.Actions.Count;
        OutlookSendResult second = await browser.SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, second.Outcome);
        List<string> secondActions = [.. state.Actions.Skip(mark)];
        int gotoIndex = secondActions.IndexOf("goto:https://outlook.cloud.microsoft/mail/");
        int composeIndex = secondActions.IndexOf("click:" + ComposeEnglish);
        Assert.True(gotoIndex >= 0);
        Assert.True(composeIndex > gotoIndex);
    }

    [Fact]
    public async Task El_dialogo_Discard_message_se_confirma_con_OK_y_cierra_el_compositor()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        const string confirmOk = "button:has-text(\"OK\")";
        FakeOutlookPageState state = new() { AttachmentAppearsOnSetFiles = false };
        AddComposer(state, DiscardEnglish);
        state.OnClick = selector =>
        {
            if (selector == DiscardEnglish)
            {
                state.VisibleSelectors.Add(DiscardDialog);
                state.VisibleSelectors.Add(confirmOk);
            }
            else if (selector == confirmOk)
            {
                state.VisibleSelectors.Clear();
            }
            else if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.AttachmentFailureReason, result.FailureReason);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);
        Assert.Contains("click:" + confirmOk, state.Actions);
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("goto:", StringComparison.Ordinal));
        Assert.DoesNotContain("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Al_descartar_tras_un_fallo_se_confirma_el_dialogo_y_se_verifica_el_cierre()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { AttachmentAppearsOnSetFiles = false };
        AddComposer(state, DiscardEnglish);
        state.OnClick = selector =>
        {
            if (selector == DiscardEnglish)
            {
                state.VisibleSelectors.Add(DiscardDialog);
                state.VisibleSelectors.Add(ConfirmDiscard);
            }
            else if (selector == ConfirmDiscard)
            {
                state.VisibleSelectors.Clear();
            }
            else if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.AttachmentFailureReason, result.FailureReason);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);
        Assert.Contains("click:" + ConfirmDiscard, state.Actions);
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("goto:", StringComparison.Ordinal));
        Assert.DoesNotContain("Escape", state.DocumentKeys);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    private static string Script(string fieldName)
    {
        FieldInfo field = typeof(PlaywrightOutlookBrowser).GetField(
            fieldName,
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"No existe el script {fieldName}.");

        return (string)field.GetValue(null)!;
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
        int timeoutMs)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(files.Path, "perfil"),
            page,
            logger: null,
            TimeSpan.FromMilliseconds(timeoutMs),
            TimeSpan.FromMilliseconds(1));
    }
}
