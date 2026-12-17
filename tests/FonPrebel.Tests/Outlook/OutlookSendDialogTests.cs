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
public sealed class OutlookSendDialogTests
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
    public async Task El_dialogo_Please_wait_to_send_se_cierra_con_OK_y_se_reintenta_Enviar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        string waitMarker = OutlookComposerSelectors.WaitToSendMarkers[0];
        string okButton = OutlookComposerSelectors.WaitToSendOkButtons[0];
        int sendClicks = 0;
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                sendClicks++;
                if (sendClicks == 1)
                {
                    state.VisibleSelectors.Add(waitMarker);
                    state.VisibleSelectors.Add(okButton);
                    state.DisabledSelectors.Add(SendEnglish);
                }
                else
                {
                    state.VisibleSelectors.Clear();
                }
            }
            else if (selector == okButton)
            {
                state.VisibleSelectors.Remove(waitMarker);
                state.VisibleSelectors.Remove(okButton);
                state.DisabledSelectors.Remove(SendEnglish);
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Equal(2, sendClicks);
        Assert.Contains("click:" + okButton, state.Actions);
        Assert.DoesNotContain("Escape", state.DocumentKeys);
        Assert.DoesNotContain(state.Actions, action => action == "click:" + DiscardEnglish);
        Assert.True(
            state.Actions.IndexOf("click:" + okButton) < state.Actions.LastIndexOf("click:" + SendEnglish));
    }

    [Fact]
    public async Task El_modal_Please_wait_repetido_falla_en_intentos_acotados_sin_descartar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        string waitMarker = OutlookComposerSelectors.WaitToSendMarkers[0];
        string okButton = OutlookComposerSelectors.WaitToSendOkButtons[0];
        int sendClicks = 0;
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                sendClicks++;
                state.VisibleSelectors.Add(waitMarker);
                state.VisibleSelectors.Add(okButton);
                state.DisabledSelectors.Add(SendEnglish);
            }
            else if (selector == okButton)
            {
                state.VisibleSelectors.Remove(waitMarker);
                state.VisibleSelectors.Remove(okButton);
                state.DisabledSelectors.Remove(SendEnglish);
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.SendRetryLimitReason, result.FailureReason);
        Assert.Equal(3, sendClicks);
        Assert.DoesNotContain(state.Actions, action => action == "click:" + DiscardEnglish);
    }

    [Fact]
    public async Task El_adjunto_cargando_mantiene_Enviar_deshabilitado_hasta_terminar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        bool sentEarly = false;
        state.OnSetFiles = _ =>
        {
            state.AttachmentLoadingPolls = 3;
            state.DisabledSelectors.Add(SendEnglish);
        };
        state.OnAttachmentReady = () => state.DisabledSelectors.Remove(SendEnglish);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                sentEarly |= state.AttachmentReadyChecks < 4;
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.False(sentEarly);
        Assert.True(state.AttachmentReadyChecks >= 4);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Recuperacion_tras_Enviar_usa_el_host_actual_cloud_microsoft()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.cloud.microsoft/mail/deeplink/compose?ctx=secreto",
        };
        AddComposer(state);
        state.OnClick = selector =>
        {
            if (selector == ComposeEnglish)
            {
                state.VisibleSelectors.Remove(ComposeEnglish);
            }
        };
        state.OnGoto = _ => state.VisibleSelectors.Clear();

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 450).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("Outlook no cerró el compositor: no se pudo confirmar el envío.", result.FailureReason);
        Assert.Contains("goto:https://outlook.cloud.microsoft/mail/", state.Actions);
        Assert.DoesNotContain("Escape", state.DocumentKeys);
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("click:", StringComparison.Ordinal)
            && action.Contains("discard", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task No_se_pulsa_Enviar_hasta_que_Send_este_habilitado_en_dos_sondeos_seguidos()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.DisabledSelectors.Add(SendEnglish);
        int checksAtSend = 0;
        state.OnEnabledCheck = selector =>
        {
            if (selector == SendEnglish)
            {
                state.DisabledSelectors.Remove(SendEnglish);
            }
        };
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                checksAtSend = state.EnabledChecks;
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 500).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.True(checksAtSend >= 3);
        Assert.Contains("click:" + SendEnglish, state.Actions);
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
