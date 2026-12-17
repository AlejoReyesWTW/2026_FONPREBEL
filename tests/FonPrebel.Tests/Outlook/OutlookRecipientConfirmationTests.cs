using System.IO;
using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;
using Serilog.Core;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S96/T44: la confirmación del destinatario reconoce el chip real con su X, el campo vacío leído por
/// <c>value</c>, el botón Send habilitado o la opción de sugerencia exacta; el reintento no hace clic en el
/// campo ni Tab+Enter, y el desplegable de sugerencias no bloquea Asunto/cuerpo.
/// </summary>
public sealed class OutlookRecipientConfirmationTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string Recipient = "destinatario@ejemplo.test";

    [Fact]
    public async Task Chip_visible_con_su_X_confirma_aunque_el_campo_siga_con_texto_y_Send_este_deshabilitado()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false };
        state.ShowRecipientChip(Recipient);
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state, DiscardEnglish);
        state.OnClick = ClearOnDiscard(state);

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 220).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.NotEqual(EmailSendText.RecipientFailureReason, result.FailureReason);
        Assert.Equal(EmailSendText.SendDisabledReason, result.FailureReason);
        Assert.Contains("fill:" + SubjectEnglish, state.Actions);
        string script = Script("RecipientChipScript");
        Assert.Contains("aria-label", script, StringComparison.Ordinal);
        Assert.Contains("title", script, StringComparison.Ordinal);
        Assert.Contains("contenteditable", script, StringComparison.Ordinal);
    }

    [Fact]
    public void El_script_de_chip_no_acepta_texto_suelto_no_editable()
    {
        string script = Script("RecipientChipScript");

        Assert.DoesNotContain("createTreeWalker", script, StringComparison.Ordinal);
        Assert.DoesNotContain("SHOW_TEXT", script, StringComparison.Ordinal);
        Assert.Contains("if (!isButton(el)) continue;", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Campo_vacio_por_value_confirma_aunque_el_contenedor_tenga_el_texto_del_correo()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false };
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state, DiscardEnglish);
        state.OnType = selector =>
        {
            if (selector == ToEnglish)
            {
                state.FieldTexts[ToEnglish] = string.Empty;
                state.ContainerTexts[ToEnglish] = Recipient;
            }
        };
        state.OnClick = ClearOnDiscard(state);

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 220).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.NotEqual(EmailSendText.RecipientFailureReason, result.FailureReason);
        Assert.Equal(EmailSendText.SendDisabledReason, result.FailureReason);
        Assert.Contains("fill:" + SubjectEnglish, state.Actions);
    }

    [Fact]
    public async Task Send_visible_y_habilitado_es_senal_de_destinatario_confirmado()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false };
        AddComposer(state);
        state.OnClick = ClearOnSend(state);

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 300).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Empty(state.ConfirmedRecipients);
        Assert.Contains("fill:" + SubjectEnglish, state.Actions);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Texto_tecleado_en_el_campo_no_confirma_sin_chip_campo_vacio_ni_Send_habilitado()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false };
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state, DiscardEnglish);
        state.OnClick = ClearOnDiscard(state);

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 220).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.RecipientFailureReason, result.FailureReason);
        Assert.Equal(Recipient, state.FieldTexts[ToEnglish]);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Enter_confirma_el_destinatario_y_continua_con_el_compositor()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state);
        state.OnPress = (selector, key) =>
        {
            if (selector == ToEnglish && key == "Enter" && state.ConfirmedRecipients.Contains(Recipient))
            {
                state.DisabledSelectors.Remove(SendEnglish);
            }
        };
        state.OnClick = ClearOnSend(state);

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 300).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("press:" + ToEnglish + ":Enter", state.Actions);
        Assert.Contains(Recipient, state.ConfirmedRecipients);
        Assert.Contains("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Opcion_de_sugerencia_visible_con_el_correo_exacto_se_pulsa_y_confirma()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false };
        state.SuggestionOptions.Add($"Edwin Madrid <{Recipient}>");
        AddComposer(state);
        state.OnClick = selector =>
        {
            if (selector.Contains("[role=\"option\"]", StringComparison.Ordinal)
                && selector.Contains(Recipient, StringComparison.Ordinal))
            {
                state.ConfirmedRecipients.Add(Recipient);
                state.FieldTexts[ToEnglish] = string.Empty;
                state.SuggestionOptions.Clear();
            }
            else if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 300).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains(
            state.Actions,
            action => action.StartsWith("click:", StringComparison.Ordinal)
                && action.Contains("[role=\"option\"]", StringComparison.Ordinal)
                && action.Contains(Recipient, StringComparison.Ordinal));
        Assert.DoesNotContain("press:" + ToEnglish + ":Enter", state.Actions);
    }

    [Fact]
    public async Task Fallback_Tab_pulsa_Tab_una_vez_sin_clic_en_el_campo_ni_Enter_despues()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new() { ConfirmEmailOnEnter = false, ConfirmEmailOnTab = false };
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state, DiscardEnglish);
        state.OnClick = ClearOnDiscard(state);

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 180).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto", "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.RecipientFailureReason, result.FailureReason);
        Assert.Equal(1, state.Actions.Count(action => action == "press:" + ToEnglish + ":Tab"));
        int firstEnterIndex = state.Actions.IndexOf("press:" + ToEnglish + ":Enter");
        Assert.True(firstEnterIndex >= 0);
        Assert.DoesNotContain(
            state.Actions.Skip(firstEnterIndex + 1),
            action => action.StartsWith("click:", StringComparison.Ordinal)
                && action.Contains(ToEnglish, StringComparison.Ordinal));
        int tabIndex = state.Actions.IndexOf("press:" + ToEnglish + ":Tab");
        Assert.True(tabIndex >= 0);
        Assert.DoesNotContain("press:" + ToEnglish + ":Enter", state.Actions.Skip(tabIndex + 1));
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Desplegable_de_sugerencias_abierto_tras_confirmar_se_cierra_y_no_bloquea_Asunto_ni_cuerpo()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state);
        state.OnPress = (selector, key) =>
        {
            if (selector == ToEnglish && key == "Enter" && state.ConfirmedRecipients.Contains(Recipient))
            {
                state.SuggestionDropdownOpen = true;
            }
        };
        state.OnFill = (selector, _) =>
        {
            if (state.SuggestionDropdownOpen && selector is SubjectEnglish or BodyEnglish)
            {
                state.FieldTexts[selector] = string.Empty;
            }
        };
        state.OnDocumentKey = key =>
        {
            if (key == "Escape" && state.SuggestionDropdownOpen)
            {
                state.SuggestionDropdownOpen = false;
            }
        };
        state.OnClick = ClearOnSend(state);

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: 300).SendEmailAsync(
            new OutlookEmailMessage(Recipient, "Asunto visible", "Cuerpo visible", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.False(state.SuggestionDropdownOpen);
        Assert.Contains("Escape", state.DocumentKeys);
        Assert.Contains("fill:" + SubjectEnglish, state.Actions);
        Assert.Contains("Asunto visible", state.FilledValues);
    }

    [Fact]
    public async Task Diagnostico_de_confirmacion_fallida_registra_booleanos_y_campo_sin_correo_ni_contenido()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        AppPaths paths = new(files.Path);
        FakeOutlookPageState state = new()
        {
            ConfirmEmailOnEnter = false,
            SuggestionDropdownOpen = true,
        };
        state.DisabledSelectors.Add(SendEnglish);
        AddComposer(state, DiscardEnglish);
        state.OnClick = ClearOnDiscard(state);

        OutlookSendResult result;
        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        {
            result = await NewBrowser(state, files, timeoutMs: 180, logger).SendEmailAsync(
                new OutlookEmailMessage(Recipient, "Asunto confidencial", "Cuerpo confidencial", attachment));
        }

        string errors = File.ReadAllText(paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Today)));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(EmailSendText.RecipientFailureReason, result.FailureReason);
        Assert.Matches(new Regex(@"chipVisible\s*=\s*False", RegexOptions.IgnoreCase), errors);
        Assert.Matches(new Regex(@"campoVacio\s*=\s*False", RegexOptions.IgnoreCase), errors);
        Assert.Matches(new Regex(@"sendHabilitado\s*=\s*False", RegexOptions.IgnoreCase), errors);
        Assert.Matches(new Regex(@"sugerenciasVisibles\s*=\s*True", RegexOptions.IgnoreCase), errors);
        Assert.Contains(ToEnglish, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Recipient, errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Asunto confidencial", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Cuerpo confidencial", errors, StringComparison.Ordinal);
    }

    private static Action<string> ClearOnDiscard(FakeOutlookPageState state) =>
        selector =>
        {
            if (selector == DiscardEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

    private static Action<string> ClearOnSend(FakeOutlookPageState state) =>
        selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

    private static string Script(string fieldName)
    {
        System.Reflection.FieldInfo field = typeof(PlaywrightOutlookBrowser).GetField(
            fieldName,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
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
        int timeoutMs,
        Serilog.ILogger? logger = null)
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
