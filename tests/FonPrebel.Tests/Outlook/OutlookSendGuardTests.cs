using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;
using Serilog.Core;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S93/T41: el PDF se adjunta por el control correcto y se confirma en el compositor, el cuerpo sale en
/// párrafos legibles, el destinatario queda confirmado, el botón Enviar habilitado manda y un compositor que no
/// cierra tras enviar no se descarta (R4-001) sino que se recupera la bandeja.
/// </summary>
public sealed class OutlookSendGuardTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";

    [Fact]
    public async Task El_adjunto_excluye_el_control_de_imagenes_y_elige_el_de_pdf_tras_pulsar_Adjuntar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        const string attach = "button[aria-label=\"Attach file\"]";
        FakeOutlookPageState state = new();
        state.FileInputAccepts.Add("image/*");
        AddComposer(state, attach);
        state.OnClick = selector =>
        {
            if (selector == attach)
            {
                state.FileInputAccepts.Add("application/pdf");
            }
            else if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage("destinatario@ejemplo.test", "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        (int index, string selector, string path) = Assert.Single(state.FileSets);
        Assert.Equal(1, index);
        Assert.Equal(OutlookComposerSelectors.FileInputSelector, selector);
        Assert.Equal(attachment, path);

        int attachAction = state.Actions.IndexOf("click:" + attach);
        int fileAction = state.Actions.FindIndex(action => action.StartsWith("file:", StringComparison.Ordinal));
        int sendAction = state.Actions.IndexOf("click:" + SendEnglish);

        Assert.True(attachAction >= 0);
        Assert.True(fileAction > attachAction);
        Assert.True(sendAction > fileAction);
    }

    [Fact]
    public async Task El_adjunto_prefiere_el_control_que_admite_pdf_sobre_el_de_accept_vacio()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.FileInputAccepts.Add(string.Empty);
        state.FileInputAccepts.Add(".pdf,application/pdf");
        AddComposer(state);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage("destinatario@ejemplo.test", "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Equal(1, Assert.Single(state.FileSets).Index);
    }

    [Fact]
    public async Task Si_el_pdf_no_aparece_en_el_compositor_falla_sin_pulsar_Enviar_y_descarta()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new() { AttachmentAppearsOnSetFiles = false };
        AddComposer(state, DiscardEnglish);
        state.OnClick = selector =>
        {
            if (selector == DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, logger).SendEmailAsync(
                new OutlookEmailMessage("destinatario@ejemplo.test", "Asunto", "Cuerpo", attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("No se pudo adjuntar el PDF en Outlook.", result.FailureReason);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);
        Assert.Contains("No se pudo adjuntar el PDF en Outlook.", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_cuerpo_se_inserta_como_parrafos_con_Enter_y_InsertText()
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

        EmailSendPeriod period = new("NOVIEMBRE", 2026);
        string body = EmailSendText.Body(period);
        string[] expected =
        [
            "Estimado Afiliad@",
            "Adjunto encontrará la cuenta de cobro correspondiente al mes de NOVIEMBRE de 2026 con relación " +
            "a los compromisos adquiridos con FONPREBEL.",
            "La contraseña del documento es su documento de Identidad sin puntos ni comas.",
            "Nota: Importante realizar la consignación a la cuenta corriente número 016-924-379-06, el soporte " +
            "de pago debe ser enviado al correo: lina.cardona@prebel.com.co",
            "Agradecemos abstenerse de efectuar el pago hasta recibir la correspondiente cuenta de cobro",
            "Cualquier duda e inquietud con gusto será atendida.",
            "Cordialmente;",
        ];

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage("destinatario@ejemplo.test", "Asunto", body, attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("Cordial saludo", state.FilledValues);
        Assert.Equal(expected, state.InsertedTexts);
        Assert.DoesNotContain(body, state.FilledValues);
        Assert.Equal(
            expected.Length * 2,
            state.Actions.Count(action => action == $"press:{BodyEnglish}:Enter"));
        Assert.Contains("destinatario@ejemplo.test", state.ConfirmedRecipients);
    }

    [Fact]
    public async Task Si_el_destinatario_no_se_confirma_reintenta_Enter_y_falla_antes_de_seguir()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false };
        AddComposer(state);
        state.OnDocumentKey = key =>
        {
            if (key == "Escape")
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage("destinatario@ejemplo.test", "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("No se pudo confirmar el destinatario en Outlook.", result.FailureReason);
        Assert.True(state.Actions.Count(action => action == $"press:{ToEnglish}:Enter") >= 2);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("fill:" + SubjectEnglish, StringComparison.Ordinal));
        Assert.Contains("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Si_Enviar_esta_deshabilitado_falla_sin_pulsarlo_y_descarta()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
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

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, logger).SendEmailAsync(
                new OutlookEmailMessage("destinatario@ejemplo.test", "Asunto", "Cuerpo", attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("Outlook no habilitó el botón «Enviar».", result.FailureReason);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.Contains("click:" + DiscardEnglish, state.Actions);
        Assert.Contains("Outlook no habilitó el botón «Enviar».", errors, StringComparison.Ordinal);
    }

    private static void AddComposer(FakeOutlookPageState state, params string[] extraSelectors)
    {
        state.VisibleSelectors.Add(ComposeEnglish);
        state.VisibleSelectors.Add(SubjectEnglish);
        state.VisibleSelectors.Add(ToEnglish);
        state.VisibleSelectors.Add(BodyEnglish);
        state.VisibleSelectors.Add(SendEnglish);

        foreach (string selector in extraSelectors)
        {
            state.VisibleSelectors.Add(selector);
        }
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
            TimeSpan.FromMilliseconds(80),
            TimeSpan.FromMilliseconds(1));
    }
}
