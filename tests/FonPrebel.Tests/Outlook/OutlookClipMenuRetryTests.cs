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
/// S127/T72: el menú del clip se pulsa una vez y, tras una espera, un solo reintento; el diagnóstico del envío
/// (errores.log) distingue «menú visible sin selector nativo» de «no hubo menú», sin contenido del correo.
/// </summary>
public sealed class OutlookClipMenuRetryTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string Attach = "button[aria-label=\"Attach file\"]";
    private const string Browse = "[role=\"menuitem\"]:text-is(\"Browse this computer\")";
    private const string Recipient = "destinatario@ejemplo.test";

    [Fact]
    public async Task El_menu_del_clip_se_reintenta_una_sola_vez_si_el_selector_nativo_no_llega()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new() { FileInputs = 0, FileChooserTimesOut = true };
        AddComposer(state, Attach, DiscardEnglish);
        state.RevealOnClick(Attach, Browse);
        state.OnClick = selector =>
        {
            if (selector is DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, logger, timeoutMs: OutlookSendTestClock.StepMilliseconds).SendEmailAsync(
                new OutlookEmailMessage(Recipient, "Asunto confidencial 2026", "Cuerpo confidencial", attachment));
        }

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.AttachmentFailureReason, result.FailureReason);
        Assert.Equal(2, state.Actions.Count(action => action == "click:" + Browse));
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task El_diagnostico_del_envio_distingue_el_menu_visible_sin_selector_del_que_no_hubo_menu()
    {
        string visible = await AttachmentDiagnosticAsync(browseVisible: true);
        string absent = await AttachmentDiagnosticAsync(browseVisible: false);

        Assert.Contains("Adjunto: menu=visible | selectorNativo=no", visible, StringComparison.Ordinal);
        Assert.Contains("Adjunto: menu=ninguno", absent, StringComparison.Ordinal);
        Assert.DoesNotContain("Adjunto: menu=visible", absent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_diagnostico_del_adjunto_no_arrastra_el_contenido_del_correo()
    {
        string errors = await AttachmentDiagnosticAsync(browseVisible: true);

        Assert.Contains("Adjunto: menu=visible", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Recipient, errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Asunto confidencial 2026", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Cuerpo confidencial", errors, StringComparison.Ordinal);
    }

    private static async Task<string> AttachmentDiagnosticAsync(bool browseVisible)
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new() { FileInputs = 0, FileChooserTimesOut = true };
        AddComposer(state, Attach, DiscardEnglish);

        if (browseVisible)
        {
            state.RevealOnClick(Attach, Browse);
        }

        state.OnClick = selector =>
        {
            if (selector is DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            await NewBrowser(state, files, logger, timeoutMs: OutlookSendTestClock.StepMilliseconds).SendEmailAsync(
                new OutlookEmailMessage(Recipient, "Asunto confidencial 2026", "Cuerpo confidencial", attachment));
        }

        return File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));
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
        Serilog.ILogger? logger = null,
        int timeoutMs = OutlookSendTestClock.StepMilliseconds)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(files.Path, "perfil"),
            page,
            logger,
            TimeSpan.FromMilliseconds(timeoutMs),
            TimeSpan.FromMilliseconds(1));
    }
}
