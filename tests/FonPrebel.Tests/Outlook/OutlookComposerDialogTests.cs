using System.IO;
using System.Reflection;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S110/T58: el envío cierra el diálogo modal del compositor («Discard message» y su fondo
/// <c>fui-DialogSurface__backdrop</c>) antes de pulsar Enviar, no confunde el botón «New email» con Enviar y el
/// diagnóstico distingue la lista de mensajes del buzón de las sugerencias del destinatario.
/// </summary>
public sealed class OutlookComposerDialogTests
{
    private const string ComposeEnglish = "[aria-label=\"New email\"]";
    private const string SubjectEnglish = "input[placeholder=\"Add a subject\"]";
    private const string ToEnglish = "input[aria-label=\"To\"]";
    private const string BodyEnglish = "[aria-label=\"Message body\"]";
    private const string SendEnglish = "button[aria-label=\"Send\"]";
    private const string DiscardEnglish = "button[aria-label=\"Discard\"]";
    private const string NewEmailAsSplitButton = "button[id$=\"__primaryActionButton\"]";
    private const string DialogVisible = "[role=\"dialog\"]";
    private const string DialogOk = "button:text-is(\"OK\")";
    private const string DialogOkWithText = "button:has-text(\"OK\")";
    private const string Backdrop = "[class*=\"DialogSurface__backdrop\"]";
    private const string Recipient = "destinatario@ejemplo.test";
    private const string Subject = "Cuenta de cobro OCTUBRE AÑO 2026_PEREZ";
    private const string ClickFailureReason = "No se pudo pulsar el botón «Enviar» de Outlook.";

    [Fact]
    public async Task El_dialogo_Discard_message_que_tapa_Enviar_se_cierra_con_su_OK_y_se_reintenta_el_clic()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        state.ClickFailsFor.Add(SendEnglish);
        state.OnClickFailure = selector =>
        {
            if (selector == SendEnglish)
            {
                // El clic de Playwright no llega al botón: el fondo modal del diálogo cubre Enviar.
                state.VisibleSelectors.Add(DialogVisible);
                state.VisibleSelectors.Add(DialogOk);
                state.VisibleSelectors.Add(Backdrop);
            }
        };
        state.OnClick = selector =>
        {
            if (selector == DialogOk)
            {
                state.VisibleSelectors.Remove(DialogVisible);
                state.VisibleSelectors.Remove(DialogOk);
                state.VisibleSelectors.Remove(Backdrop);
                state.ClickFailsFor.Remove(SendEnglish);
            }
            else if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.NotEqual(ClickFailureReason, result.FailureReason);
        Assert.Contains("click:" + DialogOk, state.Actions);
        Assert.Contains(state.Actions, action => action.StartsWith("clickfail:", StringComparison.Ordinal));
        Assert.DoesNotContain("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Si_el_OK_dentro_del_dialogo_no_lo_cierra_se_usa_Escape_y_se_reintenta_Enviar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        state.ClickFailsFor.Add(SendEnglish);
        state.OnClickFailure = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Add(DialogVisible);
                state.VisibleSelectors.Add(DialogOk);
                state.VisibleSelectors.Add(Backdrop);
            }
        };
        state.OnClick = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Clear();
            }
        };
        state.OnDocumentKey = key =>
        {
            if (key == "Escape")
            {
                state.VisibleSelectors.Remove(DialogVisible);
                state.VisibleSelectors.Remove(DialogOk);
                state.VisibleSelectors.Remove(Backdrop);
                state.ClickFailsFor.Remove(SendEnglish);
            }
        };

        OutlookSendResult result = await NewBrowser(state, files).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Sent, result.Outcome);
        Assert.Contains("click:" + DialogOk, state.Actions);
        Assert.Contains("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Sin_dialogo_visible_no_se_pulsa_un_OK_suelto_de_la_pagina()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        state.VisibleSelectors.Add(DialogOk);
        state.VisibleSelectors.Add(DialogOkWithText);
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
        Assert.DoesNotContain("click:" + DialogOk, state.Actions);
        Assert.DoesNotContain("click:" + DialogOkWithText, state.Actions);
        Assert.DoesNotContain("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Si_el_dialogo_no_se_cierra_ni_con_OK_ni_con_Escape_se_reporta_el_clic_fallido()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        AddComposer(state, DiscardEnglish);
        state.ClickFailsFor.Add(SendEnglish);
        state.OnClickFailure = selector =>
        {
            if (selector == SendEnglish)
            {
                state.VisibleSelectors.Add(DialogVisible);
                state.VisibleSelectors.Add(DialogOk);
                state.VisibleSelectors.Add(Backdrop);
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: OutlookSendTestClock.StepMilliseconds).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal(ClickFailureReason, result.FailureReason);
        Assert.Contains("click:" + DialogOk, state.Actions);
        Assert.Contains("Escape", state.DocumentKeys);
        Assert.DoesNotContain("click:" + SendEnglish, state.Actions);
    }

    [Fact]
    public async Task Sin_compositor_abierto_el_flujo_no_pulsa_el_boton_New_email_como_si_fuera_Enviar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add(ComposeEnglish);
        state.VisibleSelectors.Add(NewEmailAsSplitButton);
        state.SetElementAttribute(NewEmailAsSplitButton, "aria-label", "New email");
        state.RevealOnClick(ComposeEnglish, SubjectEnglish, ToEnglish, BodyEnglish, SendEnglish);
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
        Assert.Contains("click:" + ComposeEnglish, state.Actions);
        Assert.DoesNotContain("click:" + NewEmailAsSplitButton, state.Actions);
        Assert.DoesNotContain("clickfail:" + NewEmailAsSplitButton, state.Actions);
        Assert.DoesNotContain("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task Si_el_compositor_no_abre_no_se_pulsa_el_boton_New_email_como_Enviar()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add(ComposeEnglish);
        state.VisibleSelectors.Add(NewEmailAsSplitButton);
        state.SetElementAttribute(NewEmailAsSplitButton, "aria-label", "New email");

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: OutlookSendTestClock.StepMilliseconds).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("Outlook no abrió el compositor del correo.", result.FailureReason);
        Assert.DoesNotContain("click:" + NewEmailAsSplitButton, state.Actions);
        Assert.DoesNotContain("clickfail:" + NewEmailAsSplitButton, state.Actions);
    }

    [Fact]
    public void El_script_de_sugerencias_no_cuenta_la_lista_de_mensajes_del_buzon()
    {
        string script = Script("RecipientSuggestionsVisibleScript");

        Assert.Contains("isMailboxList", script, StringComparison.Ordinal);
        Assert.Contains("message list", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("lista de mensajes", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("aria-label", script, StringComparison.Ordinal);
        Assert.Contains("if (inMailboxList(el)) continue;", script, StringComparison.Ordinal);
    }

    [Fact]
    public void El_script_del_compositor_excluye_New_email_de_Enviar_y_marca_la_lista_del_buzon()
    {
        string script = Script("ComposerDiagnosticScript");

        Assert.Contains("newEmailExcluido", script, StringComparison.Ordinal);
        Assert.Contains("message list", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("lista de mensajes", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("buzon=", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_boton_partido_New_email_no_cuenta_como_Enviar_habilitado_en_el_compositor()
    {
        using TempDirectory files = new();
        string attachment = CreateAttachment(files);
        FakeOutlookPageState state = new();
        state.VisibleSelectors.Add(ComposeEnglish);
        state.RevealOnClick(ComposeEnglish, SubjectEnglish, ToEnglish, BodyEnglish, NewEmailAsSplitButton);
        state.SetElementAttribute(NewEmailAsSplitButton, "aria-label", "New email");
        state.OnClick = selector =>
        {
            if (selector == NewEmailAsSplitButton)
            {
                state.VisibleSelectors.Clear();
            }
        };

        OutlookSendResult result = await NewBrowser(state, files, timeoutMs: OutlookSendTestClock.StepMilliseconds).SendEmailAsync(
            new OutlookEmailMessage(Recipient, Subject, "Cuerpo", attachment));

        Assert.Equal(OutlookSendOutcome.Failed, result.Outcome);
        Assert.Equal("Outlook no habilitó el botón «Enviar».", result.FailureReason);
        Assert.DoesNotContain("click:" + NewEmailAsSplitButton, state.Actions);
        Assert.DoesNotContain("clickfail:" + NewEmailAsSplitButton, state.Actions);
    }

    [Fact]
    public void Los_selectores_de_Enviar_excluyen_New_email_y_el_heurístico_exige_etiqueta_Enviar()
    {
        foreach (string selector in OutlookComposerSelectors.SendButtons)
        {
            Assert.DoesNotContain("New email", selector, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("New message", selector, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Nuevo correo", selector, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Redactar", selector, StringComparison.OrdinalIgnoreCase);
        }

        string[] heuristics = OutlookComposerSelectors.SendHeuristicSelectors;
        Assert.NotEmpty(heuristics);

        foreach (string heuristic in heuristics)
        {
            Assert.Contains(heuristic, OutlookComposerSelectors.SendButtons);
            Assert.False(OutlookComposerSelectors.IsSendCandidateAllowed(heuristic, "New email", null, "New email"));
            Assert.False(OutlookComposerSelectors.IsSendCandidateAllowed(heuristic, null, null, "New email"));
            Assert.False(OutlookComposerSelectors.IsSendCandidateAllowed(heuristic, null, "Nuevo correo", null));
            Assert.False(OutlookComposerSelectors.IsSendCandidateAllowed(heuristic, "More options", null, ""));
            Assert.True(OutlookComposerSelectors.IsSendCandidateAllowed(heuristic, null, null, "Send"));
            Assert.True(OutlookComposerSelectors.IsSendCandidateAllowed(heuristic, "Send", null, "Send"));
            Assert.True(OutlookComposerSelectors.IsSendCandidateAllowed(heuristic, "Enviar", null, "Enviar"));
        }

        Assert.False(OutlookComposerSelectors.IsSendCandidateAllowed(
            "button[aria-label=\"Send\"]",
            "Redactar mensaje",
            null,
            "Redactar mensaje"));
        Assert.False(OutlookComposerSelectors.IsSendCandidateAllowed(
            "button:has-text(\"Enviar\")",
            null,
            null,
            "Nuevo correo electrónico"));
        Assert.True(OutlookComposerSelectors.IsSendCandidateAllowed(
            "button[aria-label=\"Send\"]",
            "Send",
            null,
            "Send"));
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
