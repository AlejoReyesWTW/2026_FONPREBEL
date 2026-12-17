using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S96/T44: señales de confirmación del destinatario en Outlook web (chip real, campo vacío por su
/// <c>value</c>, Enviar habilitado y sugerencias visibles) y diagnóstico seguro cuando no se confirma.
/// Vive aparte de <c>PlaywrightOutlookBrowser.Recipient.cs</c> para respetar el límite de líneas de S2.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    private readonly record struct RecipientCheck(
        bool Confirmed,
        bool ChipVisible,
        bool FieldEmpty,
        bool SendEnabled,
        bool SuggestionsVisible,
        string FieldSelector);

    // S96/T44: sólo cuenta un chip REAL visible: botón/icono de quitar con el correo en aria-label/title/alt,
    // ficha con rol o automationid de token/recipient/chip, o el propio correo como nodo de texto visible no
    // editable. Nunca cuenta el texto tecleado dentro de input, textarea o contenteditable.
    private const string RecipientChipScript = """
        // recipient-chip
        (email) => {
          const wanted = String(email || '').trim().toLowerCase();
          if (!wanted) return false;
          const isVisible = (el) => {
            if (!el) return false;
            let node = el;
            while (node && node.nodeType === 1) {
              const style = window.getComputedStyle(node);
              if (style && (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse')) return false;
              if (node.hasAttribute && (node.hasAttribute('hidden') || node.getAttribute('aria-hidden') === 'true')) return false;
              node = node.parentElement;
            }
            if (typeof el.getClientRects === 'function' && el.getClientRects().length === 0) return false;
            return true;
          };
          const isEmailChar = (c) => /[a-z0-9._%+@-]/i.test(c || '');
          const hasExactEmail = (value) => {
            const text = String(value || '').toLowerCase();
            let index = text.indexOf(wanted);
            while (index >= 0) {
              const before = index === 0 ? '' : text[index - 1];
              const afterIndex = index + wanted.length;
              const after = afterIndex >= text.length ? '' : text[afterIndex];
              if (!isEmailChar(before) && !isEmailChar(after)) return true;
              index = text.indexOf(wanted, index + 1);
            }
            return false;
          };
          const tagOf = (el) => (el.tagName || '').toLowerCase();
          const isButton = (el) =>
            tagOf(el) === 'button'
            || ((el.getAttribute && el.getAttribute('role')) || '').toLowerCase() === 'button'
            || !!(el.closest && el.closest('button,[role="button"]'));
          const inEditableText = (el) => {
            if (!el) return false;
            if (el.getAttribute && el.getAttribute('contenteditable') === 'false') return false;
            if (tagOf(el) === 'input' || tagOf(el) === 'textarea') return true;
            if (el.isContentEditable) return true;
            return !!(el.closest && el.closest('[contenteditable="true"]'));
          };
          const labelled = document.querySelectorAll(
            'button, [role="button"], [aria-label], [title], [alt], [data-icon-name]'
          );
          for (const el of labelled) {
            if (!isVisible(el)) continue;
            if (!isButton(el)) continue;
            for (const attr of ['aria-label', 'title', 'alt']) {
              const value = el.getAttribute ? el.getAttribute(attr) : null;
              if (value && hasExactEmail(value)) return true;
            }
          }
          const chips = document.querySelectorAll(
            '[role="token"], [role="option"], [role="listitem"], ' +
            '[data-automationid*="token" i], [data-automationid*="recipient" i], [data-automationid*="chip" i]'
          );
          for (const el of chips) {
            if (!isVisible(el) || inEditableText(el)) continue;
            for (const attr of ['aria-label', 'title']) {
              const value = el.getAttribute ? el.getAttribute(attr) : null;
              if (value && hasExactEmail(value)) return true;
            }
            const text = (el.textContent || '').replace(/\s+/g, ' ').trim();
            if (text.length > 0 && text.length <= 200 && hasExactEmail(text)) return true;
          }
          return false;
        }
        """;

    private const string RecipientValueScript = """
        // recipient-value
        (el) => {
          const tag = (el.tagName || '').toLowerCase();
          if (tag !== 'input' && tag !== 'textarea') return null;
          return String(el.value ?? '').replace(/\s+/g, ' ').trim();
        }
        """;

    private const string RecipientSuggestionExactScript = """
        // recipient-suggestion-exact
        (email) => {
          const wanted = String(email || '').trim().toLowerCase();
          if (!wanted) return false;
          const isVisible = (el) => {
            if (!el) return false;
            let node = el;
            while (node && node.nodeType === 1) {
              const style = window.getComputedStyle(node);
              if (style && (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse')) return false;
              if (node.hasAttribute && (node.hasAttribute('hidden') || node.getAttribute('aria-hidden') === 'true')) return false;
              node = node.parentElement;
            }
            if (typeof el.getClientRects === 'function' && el.getClientRects().length === 0) return false;
            return true;
          };
          const isEmailChar = (c) => /[a-z0-9._%+@-]/i.test(c || '');
          const hasExactEmail = (value) => {
            const text = String(value || '').toLowerCase();
            let index = text.indexOf(wanted);
            while (index >= 0) {
              const before = index === 0 ? '' : text[index - 1];
              const afterIndex = index + wanted.length;
              const after = afterIndex >= text.length ? '' : text[afterIndex];
              if (!isEmailChar(before) && !isEmailChar(after)) return true;
              index = text.indexOf(wanted, index + 1);
            }
            return false;
          };
          const options = document.querySelectorAll(
            '[role="option"], [role="listbox"] [role="option"], [role="listbox"] li, li[role="option"], ' +
            '[data-automationid*="suggestionOption" i], [data-automationid*="suggestedContact" i]'
          );
          for (const el of options) {
            if (!isVisible(el)) continue;
            const label = [
              el.getAttribute ? el.getAttribute('aria-label') : '',
              el.getAttribute ? el.getAttribute('title') : '',
              el.textContent || ''
            ].filter(Boolean).join(' ');
            if (hasExactEmail(label)) return true;
          }
          return false;
        }
        """;

    private const string RecipientSuggestionsVisibleScript = """
        // recipient-suggestions-visible
        () => {
          const isVisible = (el) => {
            if (!el) return false;
            let node = el;
            while (node && node.nodeType === 1) {
              const style = window.getComputedStyle(node);
              if (style && (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse')) return false;
              if (node.hasAttribute && (node.hasAttribute('hidden') || node.getAttribute('aria-hidden') === 'true')) return false;
              node = node.parentElement;
            }
            if (typeof el.getClientRects === 'function' && el.getClientRects().length === 0) return false;
            return true;
          };
          const containers = document.querySelectorAll(
            '[role="listbox"], [data-automationid*="suggest" i], [data-automationid*="contact" i]'
          );
          // S110/T58: la lista de mensajes del buzón (`role=listbox aria-label="Message list"`) no es el
          // desplegable de sugerencias del destinatario.
          const isMailboxList = (el) => {
            const aria = String((el && el.getAttribute && el.getAttribute('aria-label')) || '')
              .replace(/\s+/g, ' ').trim().toLowerCase();
            return aria.indexOf('message list') === 0 || aria.indexOf('lista de mensajes') === 0;
          };
          const inMailboxList = (el) => {
            let node = el;
            while (node && node.nodeType === 1) {
              if (isMailboxList(node)) return true;
              node = node.parentElement;
            }
            return false;
          };
          for (const el of containers) {
            if (!isVisible(el)) continue;
            if (inMailboxList(el)) continue;
            if ((el.getAttribute('role') || '').toLowerCase() === 'listbox') return true;
            if (el.querySelector && el.querySelector('[role="option"]')) return true;
            if (/suggested contacts|contactos sugeridos/i.test(el.textContent || '')) return true;
          }
          const options = document.querySelectorAll('[role="option"]');
          for (const el of options) {
            if (inMailboxList(el)) continue;
            if (isVisible(el)) return true;
          }
          const bodyText = (document.body && document.body.innerText) || '';
          return /suggested contacts|contactos sugeridos/i.test(bodyText);
        }
        """;

    private async Task<RecipientCheck> InspectRecipientAsync(string email, string[] fieldSelectors)
    {
        bool chipVisible = await IsRecipientChipVisibleAsync(email).ConfigureAwait(false);
        bool fieldEmpty = false;
        string fieldSelector = string.Empty;

        // S108/T56: se mira cualquier campo visible entre todas las coincidencias, no sólo la primera del DOM.
        await TryEachVisibleMatchAsync(
            fieldSelectors,
            async (selector, field) =>
            {
                fieldSelector = selector;
                string? value = await field.EvaluateAsync<string>(RecipientValueScript).ConfigureAwait(false);
                fieldEmpty = value is not null && value.Trim().Length == 0;

                return true;
            }).ConfigureAwait(false);

        bool sendEnabled = await AnyEnabledSendButtonVisibleAsync().ConfigureAwait(false);
        bool suggestionsVisible = await AreRecipientSuggestionsVisibleAsync().ConfigureAwait(false);
        bool confirmed = chipVisible || fieldEmpty || sendEnabled;

        return new RecipientCheck(
            confirmed,
            chipVisible,
            fieldEmpty,
            sendEnabled,
            suggestionsVisible,
            fieldSelector);
    }

    private async Task<bool> IsRecipientChipVisibleAsync(string email)
    {
        try
        {
            return await RequirePage().EvaluateAsync<bool>(RecipientChipScript, email).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    private async Task<bool> HasExactRecipientSuggestionAsync(string email)
    {
        try
        {
            return await RequirePage()
                .EvaluateAsync<bool>(RecipientSuggestionExactScript, email)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    private async Task<bool> AreRecipientSuggestionsVisibleAsync()
    {
        try
        {
            return await RequirePage()
                .EvaluateAsync<bool>(RecipientSuggestionsVisibleScript)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// S96/T44: si quedó abierto el desplegable «Suggested contacts», lo cierra con Escape sólo cuando sigue
    /// visible, sin descartar el compositor, para que Cc, Asunto y cuerpo se puedan llenar.
    /// </summary>
    private async Task DismissRecipientSuggestionsIfOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!await AreRecipientSuggestionsVisibleAsync().ConfigureAwait(false))
                {
                    return;
                }

                await RequirePage().Keyboard.PressAsync("Escape").ConfigureAwait(false);
                await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // El desplegable pudo cerrarse mientras se pulsaba: el llenado del compositor sigue su curso.
        }
    }

    private void LogRecipientDiagnostic(RecipientCheck check)
    {
        Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;
        string field = string.IsNullOrEmpty(check.FieldSelector)
            ? "(sin campo visible)"
            : check.FieldSelector;

        logger.Error(
            "No se pudo confirmar el destinatario en Outlook web: chipVisible={ChipVisible}, campoVacio={CampoVacio}, sendHabilitado={SendHabilitado}, sugerenciasVisibles={SugerenciasVisibles}, campo={Campo:l}.",
            check.ChipVisible,
            check.FieldEmpty,
            check.SendEnabled,
            check.SuggestionsVisible,
            field);
    }
}
