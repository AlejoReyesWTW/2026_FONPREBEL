using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S109/T57: un clic de Enviar que lanza excepción pero cierra el compositor cuenta como clic realizado, un clic
/// que falla con el compositor abierto se reporta como clic fallido (no como botón no encontrado), y un Asunto
/// que <c>FillAsync</c> no persiste se intenta de nuevo con teclado real.
/// </summary>
public sealed class OutlookSendClickAndSubjectTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string Recipient = "destinatario@ejemplo.test";
    private const string Subject = "Cuenta de cobro OCTUBRE AÑO 2026_PEREZ";
    private const string ClickFailureReason = "No se pudo pulsar el botón «Enviar» de Outlook.";
    private const string NotFoundReason = "No se encontró el botón «Enviar» de Outlook.";

    [Fact]
    public async Task Si_el_clic_de_Enviar_lanza_pero_el_compositor_cerro_cuenta_como_clic_y_sigue()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.ClickFailsFor.Add(SendEnglish);
        state.OnClickFailure = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("clickfail:" + SendEnglish, state.Actions);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("goto:", StringComparison.Ordinal));
        Assert.NotEqual(NotFoundReason, result.FailureReason);
    }

    [Fact]
    public async Task Si_el_clic_de_Enviar_lanza_con_el_compositor_abierto_reporta_clic_fallido()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        state.ClickFailsFor.Add(SendEnglish);
        state.OnClick = selector =>
        {
            if (selector == DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(ClickFailureReason, result.FailureReason);
        Assert.NotEqual(NotFoundReason, result.FailureReason);
        Assert.Contains("clickfail:" + SendEnglish, state.Actions);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_Enviar_esta_deshabilitado_sigue_reportando_deshabilitado()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        state.DisabledSelectors.Add(SendEnglish);
        state.OnClick = selector =>
        {
            if (selector is DiscardEnglish or SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.SendDisabledReason, result.FailureReason);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_no_hay_ningun_Enviar_visible_reporta_no_encontrado()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        // El destinatario confirmado consume un sondeo de Enviar y el compositor listo exige dos seguidos: el
        // tercer sondeo ya es la antesala del clic, así que ahí desaparece el botón sin pulsarlo.
        state.OnFieldRead = selector =>
        {
            if (selector == SubjectEnglish && state.EnabledChecks >= 3)
            {
                state.VisibleSelectors.Remove(SendEnglish);
            }
        };
        state.OnClick = selector =>
        {
            if (selector is DiscardEnglish or SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(NotFoundReason, result.FailureReason);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
        Assert.DoesNotContain("clickfail:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_FillAsync_no_persiste_el_Asunto_se_llena_por_teclado_y_el_envio_sigue()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.OnFill = (selector, _) =>
        {
            if (selector == SubjectEnglish)
            {
                state.FieldTexts[SubjectEnglish] = string.Empty;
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
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("press:" + SubjectEnglish + ":Control+A", state.Actions);
        Assert.Contains("press:" + SubjectEnglish + ":Backspace", state.Actions);
        Assert.Contains("type:" + SubjectEnglish + ":" + Subject, state.Actions);
        Assert.Contains(SubjectEnglish, state.TypedFields);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Si_FillAsync_persiste_el_Asunto_no_se_teclea_de_nuevo()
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
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains(Subject, state.FilledValues);
        Assert.DoesNotContain(SubjectEnglish, state.TypedFields);
        Assert.DoesNotContain("press:" + SubjectEnglish + ":Control+A", state.Actions);
        Assert.DoesNotContain("press:" + SubjectEnglish + ":Backspace", state.Actions);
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
        int timeoutMs = 900)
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
