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
/// S109/T57: cuando el envío falla, el mismo error de <c>errores.log</c> agrega un resumen enfocado del
/// compositor —estado del Asunto, candidatos de Enviar con hit-test y overlays visibles, y el barrido de
/// controles del compositor sin el corte de 160— sin volcar valores de campos ni contenido del correo.
/// </summary>
public sealed class OutlookComposerDiagnosticsTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string Recipient = "jubilado@secreto.test";
    private const string Subject = "Cuenta de cobro OCTUBRE AÑO 2026_PEREZ";
    private const string Body = "Cuerpo confidencial del correo";

    [Fact]
    public async Task El_diagnostico_del_fallo_agrega_el_resumen_del_compositor_sin_valores_ni_correo()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            AttachmentAppearsOnSetFiles = false,
            Url = "https://outlook.cloud.microsoft/mail/?code=secreto#frag",
            Title = "Email - Jhonatan Pedraza - Outlook",
            Labels = ["Skip to main content", "App launcher", "Search"],
            ComposerDiagnostics =
            [
                "Esperado: " + Subject,
                "Asunto: visibles=1 de 2 | editable=true | longitud=0 | coincide=false | sobre=div | role=dialog | aria-label=Discard message",
                "Enviar: total=1 | visibles=1 | habilitados=1",
                "Enviar primero: habilitado=true | rect=120,80,90,32 | sobre=div | role=menu | aria-label=More options",
                "Overlay: tag=div | role=dialog | aria-label=Discard message | title= | texto=Discard message",
                "Overlay: tag=div | role=listbox | aria-label= | title= | texto=" + Recipient,
                "Control: tag=input | role=textbox | aria-label=Subject | placeholder=Add a subject | id=MSG_1_SUBJECT | control=subjectInput | disabled=false",
                "Resumen: asuntoVisible=true | asuntoCoincide=false | asuntoCubierto=true | enviarVisible=true | enviarHabilitado=true | enviarCubierto=true | overlays=2",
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
            result = await NewBrowser(state, files, logger).SendEmailAsync(
                new OutlookEmailMessage(Recipient, Subject, Body, attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.AttachmentFailureReason, result.FailureReason);
        Assert.Contains("etiquetas visibles: ", errors, StringComparison.Ordinal);
        Assert.Contains("Compositor: ", errors, StringComparison.Ordinal);
        Assert.Contains("Asunto: visibles=1 de 2", errors, StringComparison.Ordinal);
        Assert.Contains("Enviar: total=1 | visibles=1 | habilitados=1", errors, StringComparison.Ordinal);
        Assert.Contains("sobre=div | role=menu | aria-label=More options", errors, StringComparison.Ordinal);
        Assert.Contains("Overlay: tag=div | role=dialog | aria-label=Discard message", errors, StringComparison.Ordinal);
        Assert.Contains("Control: tag=input | role=textbox | aria-label=Subject", errors, StringComparison.Ordinal);
        Assert.Contains("Resumen: asuntoVisible=true", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Subject, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Recipient, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, errors, StringComparison.Ordinal);
        Assert.DoesNotContain("code=secreto", errors, StringComparison.Ordinal);
        Assert.Equal(Subject, Assert.Single(state.ComposerDiagnosticArguments));
    }

    [Fact]
    public async Task El_diagnostico_de_Enviar_cubierto_por_un_overlay_lo_muestra_con_su_hit_test()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            ComposerDiagnostics =
            [
                "Enviar: total=1 | visibles=1 | habilitados=1",
                "Enviar primero: habilitado=true | rect=120,80,90,32 | sobre=div | role=menu | aria-label=More options",
                "Overlay: tag=div | role=menu | aria-label=More options | title= | texto=Discard message",
                "Resumen: asuntoVisible=true | asuntoCoincide=true | asuntoCubierto=false | enviarVisible=true | enviarHabilitado=true | enviarCubierto=true | overlays=1",
            ],
        };
        AddComposer(state, DiscardEnglish);
        state.ClickFailsFor.Add(SendEnglish);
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
                new OutlookEmailMessage(Recipient, Subject, Body, attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("No se pudo pulsar el botón «Enviar» de Outlook.", result.FailureReason);
        Assert.Contains("sobre=div | role=menu | aria-label=More options", errors, StringComparison.Ordinal);
        Assert.Contains("Overlay: tag=div | role=menu | aria-label=More options", errors, StringComparison.Ordinal);
        Assert.Contains("enviarCubierto=true", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("No se encontró el botón «Enviar»", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_diagnostico_muestra_el_Asunto_vacio_o_no_coincidente()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            ComposerDiagnostics =
            [
                "Asunto: visibles=1 de 1 | editable=false | longitud=0 | coincide=false | sobre=input | role=textbox | aria-label=Subject",
                "Resumen: asuntoVisible=true | asuntoCoincide=false | asuntoCubierto=false | enviarVisible=true | enviarHabilitado=true | enviarCubierto=false | overlays=0",
            ],
        };
        AddComposer(state, DiscardEnglish);
        state.OnFieldRead = selector =>
        {
            if (selector == SubjectEnglish)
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

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, logger).SendEmailAsync(
                new OutlookEmailMessage(Recipient, Subject, Body, attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.SubjectFailureReason, result.FailureReason);
        Assert.Contains(
            "Asunto: visibles=1 de 1 | editable=false | longitud=0 | coincide=false",
            errors,
            StringComparison.Ordinal);
        Assert.Contains("asuntoCoincide=false", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Subject, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Body, errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Si_la_evaluacion_del_compositor_falla_el_diagnostico_y_el_fallo_siguen()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            AttachmentAppearsOnSetFiles = false,
            ThrowOnComposerDiagnostic = true,
            Labels = ["Add a subject", "control=attachButton"],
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
            result = await NewBrowser(state, files, logger).SendEmailAsync(
                new OutlookEmailMessage(Recipient, Subject, Body, attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.AttachmentFailureReason, result.FailureReason);
        Assert.Contains("control=attachButton", errors, StringComparison.Ordinal);
        Assert.Contains("Compositor: ", errors, StringComparison.Ordinal);
        Assert.Contains("no disponible", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Subject, errors, StringComparison.Ordinal);
    }

    [Fact]
    public void El_script_del_compositor_barre_todo_el_DOM_con_hit_test_y_sin_cortar_en_160()
    {
        string script = Script("ComposerDiagnosticScript");

        Assert.Contains("s109-composer-diagnostic", script, StringComparison.Ordinal);
        Assert.Contains("elementFromPoint", script, StringComparison.Ordinal);
        Assert.Contains("getBoundingClientRect", script, StringComparison.Ordinal);
        Assert.Contains("__primaryActionButton", script, StringComparison.Ordinal);
        Assert.Contains("menuButton", script, StringComparison.Ordinal);
        Assert.Contains("role=\"dialog\"", script, StringComparison.Ordinal);
        Assert.Contains("role=\"alertdialog\"", script, StringComparison.Ordinal);
        Assert.Contains("role=\"listbox\"", script, StringComparison.Ordinal);
        Assert.Contains("input[aria-label=\"Subject\"]", script, StringComparison.Ordinal);
        Assert.Contains("Add a subject", script, StringComparison.Ordinal);
        Assert.Contains("Asunto", script, StringComparison.Ordinal);
        Assert.Contains("Enviar", script, StringComparison.Ordinal);
        Assert.Contains("longitud=", script, StringComparison.Ordinal);
        Assert.Contains("coincide=", script, StringComparison.Ordinal);
        Assert.DoesNotContain("slice(0, 160)", script, StringComparison.Ordinal);
        Assert.DoesNotContain("innerText", script, StringComparison.Ordinal);
        Assert.DoesNotContain("valor=", script, StringComparison.Ordinal);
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
        int timeoutMs = 900)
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
