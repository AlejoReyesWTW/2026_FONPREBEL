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
/// §2.30 r18 y S90/T38: el redactor real de Outlook web en inglés y español, el cierre del compositor cuando el
/// envío falla y el diagnóstico legible en <c>errores.log</c> sin contenido del correo.
/// </summary>
public sealed class OutlookComposerTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";

    [Fact]
    public void El_boton_de_redactar_cubre_New_email_y_sus_variantes_inglesas_y_espanolas()
    {
        string[] selectors = OutlookComposerSelectors.NewMessageButtons;
        string joined = string.Join('\n', selectors);

        Assert.Contains("New email", joined, StringComparison.Ordinal);
        Assert.Contains("Nuevo correo electrónico", joined, StringComparison.Ordinal);
        Assert.Contains("Nuevo mensaje", joined, StringComparison.Ordinal);
        Assert.Contains("Redactar", joined, StringComparison.Ordinal);
        Assert.Contains("Compose", joined, StringComparison.Ordinal);
        Assert.Contains(selectors, selector => selector.Contains("role=\"button\"", StringComparison.Ordinal)
            && selector.Contains("Nuevo correo electrónico", StringComparison.Ordinal));
        Assert.Contains(selectors, selector => selector.Contains("title=", StringComparison.Ordinal)
            && selector.Contains("New email", StringComparison.Ordinal));
        Assert.Contains(selectors, selector => selector.StartsWith("button:", StringComparison.Ordinal)
            && selector.Contains("Nuevo correo electrónico", StringComparison.Ordinal));
    }

    [Fact]
    public void Para_y_Cc_tienen_el_fallback_estructural_junto_al_boton_visible_sin_selectores_genericos()
    {
        string toXPath = Assert.Single(
            OutlookComposerSelectors.ToFields,
            selector => selector.StartsWith("xpath=", StringComparison.Ordinal)
                && selector.Contains("following::", StringComparison.Ordinal));

        Assert.Contains("To", toXPath, StringComparison.Ordinal);
        Assert.Contains("Para", toXPath, StringComparison.Ordinal);
        Assert.Contains("self::input", toXPath, StringComparison.Ordinal);
        Assert.Contains("combobox", toXPath, StringComparison.Ordinal);
        Assert.Contains("contenteditable", toXPath, StringComparison.Ordinal);
        Assert.Contains("textbox", toXPath, StringComparison.Ordinal);

        string ccXPath = Assert.Single(
            OutlookComposerSelectors.CcFields,
            selector => selector.StartsWith("xpath=", StringComparison.Ordinal)
                && selector.Contains("following::", StringComparison.Ordinal));

        Assert.Contains("Cc", ccXPath, StringComparison.Ordinal);
        Assert.Contains("Copia", ccXPath, StringComparison.Ordinal);
        Assert.Contains("following::", ccXPath, StringComparison.Ordinal);

        string[] forbidden = ["input", "[role=\"textbox\"]", "[contenteditable=\"true\"]"];
        Assert.DoesNotContain(OutlookComposerSelectors.ToFields, forbidden.Contains);
        Assert.DoesNotContain(OutlookComposerSelectors.CcFields, forbidden.Contains);
    }

    [Fact]
    public void Asunto_cuerpo_adjuntar_y_enviar_cubren_las_etiquetas_reales_en_ingles_y_espanol()
    {
        Assert.Contains(OutlookComposerSelectors.SubjectFields, selector => selector.Contains("Add a subject", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.SubjectFields, selector => selector.Contains("Agregar un asunto", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.SubjectFields, selector => selector.Contains("Añadir asunto", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.BodyFields, selector => selector.Contains("Message body", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.BodyFields, selector => selector.Contains("Cuerpo del mensaje", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.AttachButtons, selector => selector.Contains("Attach file", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.AttachButtons, selector => selector.Contains("Adjuntar archivo", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.SendButtons, selector => selector.Contains("Send", StringComparison.Ordinal));
        Assert.Contains(OutlookComposerSelectors.SendButtons, selector => selector.Contains("Enviar", StringComparison.Ordinal));
    }

    [Fact]
    public async Task El_compositor_en_ingles_se_llena_y_envia_usando_la_linea_editable_junto_a_To_y_Cc()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        string toField = StructuralSelector(OutlookComposerSelectors.ToFields);
        string ccField = StructuralSelector(OutlookComposerSelectors.CcFields);

        state.VisibleSelectors.Add(ComposeEnglish);
        state.VisibleSelectors.Add(SubjectEnglish);
        state.VisibleSelectors.Add(toField);
        state.VisibleSelectors.Add(ccField);
        state.VisibleSelectors.Add(BodyEnglish);
        state.VisibleSelectors.Add(SendEnglish);
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(new OutlookEmailMessage(
            "destinatario@ejemplo.test",
            "Asunto de prueba",
            "Cuerpo de prueba",
            attachment)
        {
            Cc = ["copia@ejemplo.test"],
        });

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("destinatario@ejemplo.test", state.FilledValues);
        Assert.Contains("copia@ejemplo.test", state.FilledValues);
        Assert.Contains("Asunto de prueba", state.FilledValues);
        Assert.Contains("Cuerpo de prueba", state.FilledValues);
        Assert.Contains(state.Actions, action => action.StartsWith("file:", StringComparison.Ordinal) && action.EndsWith(attachment, StringComparison.Ordinal));
        Assert.DoesNotContain("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Un_fallo_del_redactor_cierra_el_compositor_y_deja_el_diagnostico_en_errores_log()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.office.com/mail/deeplink/compose?ctx=token-secreto#frag",
            Title = "Bandeja de entrada - Outlook",
            Labels = ["New email", "To", "Cc", "Add a subject", "Send", "destinatario@secreto.test"],
        };

        state.VisibleSelectors.Add(ComposeEnglish);
        state.VisibleSelectors.Add(SubjectEnglish);
        state.OnDocumentKey = key =>
        {
            if (key == "Escape")
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, logger).SendEmailAsync(new OutlookEmailMessage(
                "destinatario@secreto.test",
                "Asunto confidencial 2026",
                "Cuerpo confidencial del correo",
                attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("No se encontró el campo «Para» del correo.", result.FailureReason);
        Assert.Contains("Escape", state.DocumentKeys);

        Assert.Contains("| ERROR |", errors, StringComparison.Ordinal);
        Assert.Contains("outlook.office.com/mail/deeplink/compose", errors, StringComparison.Ordinal);
        Assert.Contains("Bandeja de entrada - Outlook", errors, StringComparison.Ordinal);
        Assert.Contains("Add a subject", errors, StringComparison.Ordinal);
        Assert.Contains("No se encontró el campo «Para» del correo.", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx=", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("token-secreto", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("#frag", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("destinatario@secreto.test", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Asunto confidencial 2026", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Cuerpo confidencial del correo", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Si_el_compositor_no_se_cierra_tras_enviar_no_se_descarta_y_se_recupera_la_bandeja()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new();

        state.VisibleSelectors.Add(ComposeEnglish);
        state.VisibleSelectors.Add(SubjectEnglish);
        state.VisibleSelectors.Add("input[aria-label=\"To\"]");
        state.VisibleSelectors.Add(BodyEnglish);
        state.VisibleSelectors.Add(SendEnglish);
        state.OnDocumentKey = key =>
        {
            if (key == "Escape")
            {
                state.VisibleSelectors.Clear();
            }
        };
        state.OnGoto = _ => state.VisibleSelectors.Clear();

        OutlookSendResult result;
        using (Logger logger = new Serilog.LoggerConfiguration().CreateLogger())
        {
            result = await NewBrowser(state, files, logger).SendEmailAsync(new OutlookEmailMessage(
                "destinatario@ejemplo.test",
                "Asunto de prueba",
                "Cuerpo de prueba",
                attachment));
        }

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("Outlook no cerró el compositor: no se pudo confirmar el envío.", result.FailureReason);
        Assert.DoesNotContain("Escape", state.DocumentKeys);
        Assert.DoesNotContain(state.Actions, action => action.Contains("discard", StringComparison.OrdinalIgnoreCase)
            && action.StartsWith("click:", StringComparison.Ordinal));
        Assert.Contains(state.Actions, action => action.StartsWith("goto:https://outlook.office.com/mail/", StringComparison.Ordinal));
        Assert.DoesNotContain(SubjectEnglish, state.VisibleSelectors);
    }

    [Fact]
    public async Task Una_sesion_vencida_al_fallar_el_redactor_conserva_el_resultado_de_sesion()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add("#i0116");

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(new OutlookEmailMessage(
            "destinatario@ejemplo.test",
            "Asunto de prueba",
            "Cuerpo de prueba",
            attachment));

        Assert.Equal(OutlookSendOutcome.SessionExpired, result.Outcome);
        Assert.Empty(state.DocumentKeys);
    }

    [Fact]
    public async Task El_compositor_en_espanol_abre_Cc_adjunta_y_envia_sin_fallar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { FileInputs = 0 };
        const string showCc = "button[aria-label=\"Mostrar Cc\"]";

        state.VisibleSelectors.Add("button[aria-label=\"Nuevo correo electrónico\"]");
        state.VisibleSelectors.Add("input[aria-label=\"Para\"]");
        state.VisibleSelectors.Add("input[placeholder=\"Agregar un asunto\"]");
        state.VisibleSelectors.Add("[aria-label=\"Cuerpo del mensaje\"]");
        state.VisibleSelectors.Add("button:has-text(\"Enviar\")");
        state.VisibleSelectors.Add("button[aria-label=\"Adjuntar archivo\"]");
        state.OnClick = selector =>
        {
            if (selector == showCc)
            {
                state.VisibleSelectors.Add("input[aria-label=\"Copia\"]");
            }
            else if (selector.Contains("Adjuntar", StringComparison.Ordinal))
            {
                state.FileInputs = 1;
            }
            else if (selector.Contains("Enviar", StringComparison.Ordinal))
            {
                state.VisibleSelectors.Clear();
            }
        };
        state.VisibleSelectors.Add(showCc);

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(new OutlookEmailMessage(
            "destinatario@ejemplo.test",
            "Asunto en español",
            "Cuerpo en español",
            attachment)
        {
            Cc = ["copia@ejemplo.test"],
        });

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("destinatario@ejemplo.test", state.FilledValues);
        Assert.Contains("copia@ejemplo.test", state.FilledValues);
        Assert.Contains("Asunto en español", state.FilledValues);
        Assert.Contains("Cuerpo en español", state.FilledValues);
        Assert.Contains(state.Actions, action => action.StartsWith("file:", StringComparison.Ordinal));
        Assert.DoesNotContain("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Si_no_encuentra_el_boton_de_redactar_deja_el_diagnostico_en_errores_log()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.office.com/mail/?state=secreto#fragmento",
            Title = "Correo - Outlook",
            Labels = ["Nuevo correo electrónico", "Bandeja de entrada"],
        };

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, logger).SendEmailAsync(new OutlookEmailMessage(
                "destinatario@ejemplo.test",
                "Asunto",
                "Cuerpo",
                attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("No se encontró el botón «Nuevo mensaje» en Outlook web.", result.FailureReason);
        Assert.Empty(state.DocumentKeys);
        Assert.Contains("outlook.office.com/mail/", errors, StringComparison.Ordinal);
        Assert.Contains("Correo - Outlook", errors, StringComparison.Ordinal);
        Assert.Contains("Nuevo correo electrónico", errors, StringComparison.Ordinal);
        Assert.Contains("Nuevo mensaje", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("state=", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("fragmento", errors, StringComparison.Ordinal);
    }

    [Fact]
    public void Las_etiquetas_del_diagnostico_tienen_tope_de_cantidad_y_largo_sin_correos()
    {
        string longLabel = new('x', 300);
        IEnumerable<string> raw = new[] { "To", "To", "destinatario@ejemplo.test", longLabel }
            .Concat(Enumerable.Range(0, 100).Select(index => $"campo {index}"));

        OutlookScreenSnapshot snapshot = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.Unknown,
            "Outlook",
            "https://outlook.office.com/mail/?token=abc",
            raw);

        Assert.InRange(snapshot.Labels.Count, 1, OutlookScreenSnapshot.MaxLabels);
        Assert.All(snapshot.Labels, label => Assert.True(label.Length <= OutlookScreenSnapshot.MaxLabelLength));
        Assert.DoesNotContain(snapshot.Labels, label => label.Contains('@', StringComparison.Ordinal));
        Assert.Equal(1, snapshot.Labels.Count(label => label == "To"));
        Assert.DoesNotContain("token", snapshot.Url, StringComparison.Ordinal);
    }

    private static string CreateAttachment(TempDirectory files)
    {
        string path = Path.Combine(files.Path, "documento.pdf");
        File.WriteAllBytes(path, [0x25, 0x50, 0x44, 0x46]);

        return path;
    }

    private static string StructuralSelector(string[] selectors) =>
        selectors.First(selector => selector.StartsWith("xpath=", StringComparison.Ordinal)
            && selector.Contains("following::", StringComparison.Ordinal));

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
