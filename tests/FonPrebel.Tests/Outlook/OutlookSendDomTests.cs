using System.IO;
using System.Reflection;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;
using Serilog.Core;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S108/T56: el envío reconoce el DOM real del botón Enviar y del asunto, normaliza el texto del Asunto y
/// tolera campos duplicados u ocultos recorriendo todas las coincidencias visibles, sin volcar contenido
/// sensible en el diagnóstico.
/// </summary>
public sealed class OutlookSendDomTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string SendPrimaryById = "button[id$=\"__primaryActionButton\"]";
    private const string SendPrimaryByClass = "button[class*=\"fui-SplitButton__primaryActionButton\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string Recipient = "destinatario@ejemplo.test";

    [Fact]
    public void Los_selectores_de_Enviar_cubren_el_boton_partido_real_sin_id_dinamico()
    {
        string[] selectors = OutlookComposerSelectors.SendButtons;

        Assert.Contains("button[aria-label=\"Send\"]", selectors);
        Assert.Contains(SendPrimaryById, selectors);
        Assert.Contains(SendPrimaryByClass, selectors);
        Assert.Contains("button[class*=\"SplitButton__primaryActionButton\"]", selectors);
        Assert.DoesNotContain(selectors, selector => selector.Contains("menuButton", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(selectors, selector => selector.Contains("r2k8", StringComparison.Ordinal));
    }

    [Fact]
    public async Task El_asunto_con_espacios_dobles_y_saltos_coincide_y_se_llena()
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
        const string subject = "Cuenta de cobro  OCTUBRE\nAÑO  2026";

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 900).SendEmailAsync(
            new OutlookEmailMessage(Recipient, subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains(subject, state.FilledValues);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Un_primer_campo_Asunto_oculto_no_impide_encontrar_el_visible_y_llenarlo()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.SetupDuplicatedField(SubjectEnglish, visibleIndex: 1, "asunto viejo", string.Empty);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 900).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto visible", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Equal("Asunto visible", state.IndexedFieldTexts[SubjectEnglish][1]);
        Assert.Equal("asunto viejo", state.IndexedFieldTexts[SubjectEnglish][0]);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Theory]
    [InlineData(SendPrimaryById)]
    [InlineData(SendPrimaryByClass)]
    public async Task El_boton_Enviar_del_DOM_real_se_detecta_y_pulsa(string sendSelector)
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add(ComposeEnglish);
        state.RevealOnClick(ComposeEnglish, SubjectEnglish, ToEnglish, BodyEnglish, sendSelector);
        state.OnClick = selector =>
        {
            if (selector == sendSelector)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 900).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + sendSelector, state.Actions);
    }

    [Fact]
    public async Task Una_primera_coincidencia_oculta_de_Enviar_no_tapa_la_visible()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.SetupMultipleMatches(SendEnglish, total: 2, visibleIndex: 1);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 900).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Theory]
    [InlineData("[role=\"menuitem\"]:text-is(\"Browse this computer\")")]
    [InlineData("[role=\"menuitem\"]:text-is(\"Examinar este equipo\")")]
    public async Task El_clip_abre_el_menu_y_la_opcion_de_explorar_el_equipo_adjunta_el_PDF(string browse)
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        const string attach = "button[aria-label=\"Attach file\"]";
        FakeOutlookPageState state = new() { FileInputs = 0 };
        AddComposer(state, attach);
        state.RevealOnClick(attach, browse);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 900).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + attach, state.Actions);
        Assert.Contains("click:" + browse, state.Actions);
        Assert.Equal(attachment, Assert.Single(state.FileChooserPaths));
        Assert.Empty(state.FileSets);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task El_input_de_archivo_directo_sigue_adjuntando_sin_pasar_por_el_menu_del_clip()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        const string attach = "button[aria-label=\"Attach file\"]";
        const string browse = "[role=\"menuitem\"]:text-is(\"Browse this computer\")";
        FakeOutlookPageState state = new();
        AddComposer(state, attach);
        state.RevealOnClick(attach, browse);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 900).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Equal(attachment, Assert.Single(state.FileSets).Path);
        Assert.Empty(state.FileChooserPaths);
        Assert.DoesNotContain("click:" + attach, state.Actions);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public void Los_selectores_del_menu_del_clip_prefieren_explorar_el_equipo_y_no_OneDrive()
    {
        string[] selectors = OutlookComposerSelectors.AttachMenuBrowseOptions;

        Assert.Contains(selectors, selector => selector.Contains("Browse this computer", StringComparison.Ordinal));
        Assert.Contains(selectors, selector => selector.Contains("Examinar este equipo", StringComparison.Ordinal));
        Assert.Contains(selectors, selector => selector.Contains("menuitem", StringComparison.Ordinal));
        Assert.DoesNotContain(selectors, selector => selector.Contains("OneDrive", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(selectors, selector => selector.Contains("Upload and share", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task El_fallo_al_adjuntar_deja_el_diagnostico_del_compositor_sin_contenido_sensible()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            AttachmentAppearsOnSetFiles = false,
            Url = "https://outlook.cloud.microsoft/mail/?code=secreto#frag",
            Title = "Correo - Outlook",
            Labels =
            [
                "Add a subject",
                "adjunto accept=application/pdf",
                "adjunto simple",
                "control=attachButton",
                "id=MSG_123_SUBJECT",
                "destinatario@secreto.test",
                "Asunto confidencial 2026",
            ],
        };
        AddComposer(state, DiscardEnglish);
        state.OnClick = selector =>
        {
            if (selector is DiscardEnglish or SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, logger, timeoutMs: 900).SendEmailAsync(
                new OutlookEmailMessage(
                    "destinatario@secreto.test",
                    "Asunto confidencial 2026",
                    "Cuerpo confidencial del correo",
                    attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.AttachmentFailureReason, result.FailureReason);
        Assert.Contains("adjunto accept=application/pdf", errors, StringComparison.Ordinal);
        Assert.Contains("control=attachButton", errors, StringComparison.Ordinal);
        Assert.Contains("id=MSG_123_SUBJECT", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("destinatario@secreto.test", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Asunto confidencial 2026", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Cuerpo confidencial del correo", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("code=secreto", errors, StringComparison.Ordinal);
    }

    [Fact]
    public void El_script_de_etiquetas_del_diagnostico_lee_atributos_del_compositor_sin_valores()
    {
        string script = Script("ControlLabelsScript");

        Assert.Contains("data-automationid", script, StringComparison.Ordinal);
        Assert.Contains("accept", script, StringComparison.Ordinal);
        Assert.Contains("multiple", script, StringComparison.Ordinal);
        Assert.Contains("aria-label", script, StringComparison.Ordinal);
        Assert.Contains("menuitem", script, StringComparison.Ordinal);
        Assert.DoesNotContain("el.value", script, StringComparison.Ordinal);
        Assert.DoesNotContain("innerText", script, StringComparison.Ordinal);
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
        Serilog.ILogger? logger = null,
        int timeoutMs = 300)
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
