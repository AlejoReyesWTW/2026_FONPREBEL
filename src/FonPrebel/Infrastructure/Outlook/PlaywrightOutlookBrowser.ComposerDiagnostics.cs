using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S109/T57: resumen enfocado del compositor para el diagnóstico de fallo del envío. Outlook agrega el
/// compositor al final del DOM, así que el barrido de etiquetas general (cortado a 160 nodos) no lo ve: este
/// script busca el Asunto, el botón Enviar real y los overlays visibles, hace hit-test en el centro de cada uno
/// y recorre TODO el DOM buscando controles del compositor por palabras clave seguras. Nunca devuelve valores
/// de campos ni texto de campos editables, y el resultado se filtra otra vez en C# con el contenido del correo.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    private const string ComposerDiagnosticScript = """
        /* s109-composer-diagnostic */
        (expected) => {
          const collapse = (value) => String(value == null ? '' : value).replace(/\s+/g, ' ').trim();
          const expectedText = collapse(expected);
          const out = [];
          const add = (line) => {
            const text = collapse(line);
            if (text.length > 0 && text.length <= 300 && text.indexOf('@') < 0) out.push(text);
          };
          const isVisible = (el) => {
            if (!el) return false;
            const rect = el.getBoundingClientRect();
            if (!rect || rect.width <= 0 || rect.height <= 0) return false;
            const view = el.ownerDocument && el.ownerDocument.defaultView;
            const style = view && view.getComputedStyle ? view.getComputedStyle(el) : null;
            if (style && (style.display === 'none' || style.visibility === 'hidden' || style.opacity === '0')) return false;
            return true;
          };
          const shortAttr = (el, name, max) => {
            const value = el.getAttribute ? el.getAttribute(name) : null;
            if (!value) return '';
            const text = collapse(value).slice(0, max || 60);
            return text.indexOf('@') >= 0 ? '' : text;
          };
          const shortClass = (el) => {
            const raw = typeof el.className === 'string' ? collapse(el.className) : '';
            if (!raw) return '';
            return raw.split(' ').slice(0, 3).join('.').slice(0, 80);
          };
          const describe = (el) => {
            if (!el) return 'ninguno';
            const tag = String(el.tagName || '').toLowerCase();
            const parts = [tag];
            const role = shortAttr(el, 'role', 30);
            if (role) parts.push('role=' + role);
            const aria = shortAttr(el, 'aria-label', 60);
            if (aria) parts.push('aria-label=' + aria);
            const title = shortAttr(el, 'title', 60);
            if (title) parts.push('title=' + title);
            if (el.id) parts.push('id=' + collapse(el.id).slice(0, 60));
            const automation = shortAttr(el, 'data-automationid', 60);
            if (automation) parts.push('control=' + automation);
            const cls = shortClass(el);
            if (cls) parts.push('class=' + cls);
            return parts.join(' | ');
          };
          const hitTest = (el) => {
            const rect = el.getBoundingClientRect();
            const x = rect.left + rect.width / 2;
            const y = rect.top + rect.height / 2;
            const top = document.elementFromPoint(x, y);
            if (!top) return { covered: false, line: 'ninguno' };
            const covered = top !== el && !el.contains(top);
            return { covered: covered, line: describe(top) };
          };
          const subjectSelectors = [
            'input[aria-label="Subject"]',
            'input[placeholder="Add a subject"]',
            'input[placeholder*="subject" i]',
            'input[aria-label="Asunto"]',
            'input[placeholder="Asunto"]',
            'input[placeholder*="asunto" i]',
            'input[aria-label="Agregar un asunto"]',
            'input[aria-label="Añadir asunto"]',
            'input[placeholder="Agregar un asunto"]',
            'input[placeholder="Añadir asunto"]'
          ];
          const seen = new Set();
          const subjects = [];
          for (const selector of subjectSelectors) {
            let nodes = [];
            try { nodes = Array.from(document.querySelectorAll(selector)); } catch (error) { nodes = []; }
            for (const node of nodes) {
              if (!seen.has(node)) { seen.add(node); subjects.push(node); }
            }
          }
          const visibleSubjects = subjects.filter(isVisible);
          let subjectVisible = false;
          let subjectMatches = false;
          let subjectCovered = false;
          if (visibleSubjects.length === 0) {
            add('Asunto: visibles=0 de ' + subjects.length + ' | editable=false | longitud=0 | coincide=false');
          } else {
            const field = visibleSubjects[0];
            const valueLength = String(field.value == null ? '' : field.value).length;
            const editable = !field.readOnly && !field.disabled && field.getAttribute('aria-disabled') !== 'true';
            const matches = collapse(field.value) === expectedText;
            subjectVisible = true;
            subjectMatches = matches;
            const hit = hitTest(field);
            subjectCovered = hit.covered;
            add('Asunto: visibles=' + visibleSubjects.length + ' de ' + subjects.length
              + ' | editable=' + (editable ? 'true' : 'false')
              + ' | longitud=' + valueLength
              + ' | coincide=' + (matches ? 'true' : 'false')
              + ' | sobre=' + hit.line);
          }
          const isMenuButton = (el) => {
            const cls = typeof el.className === 'string' ? el.className : '';
            if (cls.indexOf('menuButton') >= 0) return true;
            const id = collapse(el.id);
            return id.endsWith('__menuButton');
          };
          const excludedSendWords = [
            'new email', 'new message', 'new mail', 'nuevo correo', 'nuevo mensaje', 'redactar', 'compose'
          ];
          const controlTexts = (el) => {
            const values = [
              collapse(el.getAttribute('aria-label')),
              collapse(el.getAttribute('title')),
              collapse(el.textContent)
            ];
            return values.filter((value) => value.length > 0);
          };
          const excludedSendReason = (el) => {
            const values = controlTexts(el).map((value) => value.toLowerCase());
            for (const word of excludedSendWords) {
              for (const value of values) {
                if (value.indexOf(word) >= 0) return word;
              }
            }
            return '';
          };
          const isSendCandidate = (el) => {
            if (excludedSendReason(el).length > 0) return false;
            const aria = collapse(el.getAttribute('aria-label')).toLowerCase();
            if (aria === 'send' || aria === 'enviar') return true;
            const text = collapse(el.textContent).toLowerCase();
            return text === 'send' || text === 'enviar';
          };
          let sendPool = [];
          try {
            sendPool = Array.from(document.querySelectorAll(
              'button, [role="button"], input[type="submit"], [id$="__primaryActionButton"], [class*="SplitButton__primaryActionButton"]'));
          } catch (error) { sendPool = []; }
          const sendNodes = [];
          const seenSend = new Set();
          let newEmailExcluded = false;
          let newEmailExcludedText = '';
          for (const el of sendPool) {
            if (seenSend.has(el) || isMenuButton(el)) continue;
            if (excludedSendReason(el).length > 0) {
              if (!newEmailExcluded) {
                const label = controlTexts(el)[0] || excludedSendReason(el);
                if (label.indexOf('@') < 0) {
                  newEmailExcluded = true;
                  newEmailExcludedText = label.slice(0, 40);
                }
              }
              continue;
            }
            if (!isSendCandidate(el)) continue;
            seenSend.add(el);
            sendNodes.push(el);
          }
          const visibleSends = sendNodes.filter(isVisible);
          const enabledSends = [];
          for (const el of visibleSends) {
            const disabled = !!el.disabled || el.getAttribute('aria-disabled') === 'true';
            if (!disabled) enabledSends.push(el);
          }
          let sendVisible = visibleSends.length > 0;
          let sendEnabled = enabledSends.length > 0;
          let sendCovered = false;
          add('Enviar: total=' + sendNodes.length + ' | visibles=' + visibleSends.length + ' | habilitados=' + enabledSends.length);
          add('Enviar excluidos: newEmailExcluido=' + (newEmailExcluded ? 'true' : 'false')
            + ' | texto=' + newEmailExcludedText);
          if (visibleSends.length > 0) {
            const button = visibleSends[0];
            const rect = button.getBoundingClientRect();
            const hit = hitTest(button);
            sendCovered = hit.covered;
            add('Enviar primero: habilitado=' + (enabledSends.indexOf(button) >= 0 ? 'true' : 'false')
              + ' | rect=' + Math.round(rect.left) + ',' + Math.round(rect.top) + ',' + Math.round(rect.width) + ',' + Math.round(rect.height)
              + ' | sobre=' + hit.line);
          }
          let overlayNodes = [];
          try {
            overlayNodes = Array.from(document.querySelectorAll(
              '[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"], [role="tooltip"]'));
          } catch (error) { overlayNodes = []; }
          const visibleOverlays = overlayNodes.filter(isVisible).slice(0, 12);
          for (const overlay of visibleOverlays) {
            const tag = String(overlay.tagName || '').toLowerCase();
            const role = shortAttr(overlay, 'role', 30);
            const aria = shortAttr(overlay, 'aria-label', 60);
            const title = shortAttr(overlay, 'title', 60);
            const ariaLower = collapse(overlay.getAttribute('aria-label')).toLowerCase();
            const isMailbox = ariaLower.indexOf('message list') === 0 || ariaLower.indexOf('lista de mensajes') === 0;
            let text = '';
            const editable = tag === 'input' || tag === 'textarea'
              || collapse(overlay.getAttribute('contenteditable')) === 'true';
            if (!editable) {
              const raw = collapse(overlay.textContent);
              if (raw.length > 0 && raw.length <= 120 && raw.indexOf('@') < 0) text = raw;
            }
            add('Overlay: tag=' + tag + ' | role=' + role + ' | aria-label=' + aria
              + ' | title=' + title + ' | buzon=' + (isMailbox ? 'true' : 'false')
              + ' | texto=' + text);
          }
          const keywordsExact = [
            'send', 'enviar', 'subject', 'asunto', 'attach', 'adjuntar', 'attach file', 'attach files',
            'ok', 'aceptar', 'cancel', 'cancelar', 'discard', 'descartar', 'delete draft', 'eliminar borrador',
            'to', 'para', 'cc', 'copia', 'new email', 'new message', 'nuevo correo', 'nuevo correo electrónico',
            'nuevo mensaje', 'compose', 'redactar'
          ];
          const keywordsPartial = [
            'send', 'enviar', 'subject', 'asunto', 'attach', 'adjuntar', 'browse this computer',
            'examinar este equipo', 'buscar en este equipo', 'please wait', 'espere para enviar',
            'suggested contacts', 'contactos sugeridos', 'discard', 'descartar', 'splitbutton', 'primaryaction'
          ];
          const matchesKeyword = (value) => {
            const text = collapse(value).toLowerCase();
            if (!text) return false;
            if (keywordsExact.indexOf(text) >= 0) return true;
            return keywordsPartial.some((keyword) => text.indexOf(keyword) >= 0);
          };
          const controlMatches = (el) => {
            const attributes = ['aria-label', 'title', 'placeholder', 'id', 'data-automationid'];
            for (const name of attributes) {
              if (matchesKeyword(el.getAttribute(name) || '')) return true;
            }
            const cls = typeof el.className === 'string' ? el.className : '';
            return cls.indexOf('SplitButton') >= 0 || cls.indexOf('primaryAction') >= 0;
          };
          let sweep = [];
          try {
            sweep = Array.from(document.querySelectorAll(
              'button, [role="button"], [role="menuitem"], [role="option"], input, textarea, select, [contenteditable="true"], [role="textbox"], [role="combobox"]'));
          } catch (error) { sweep = []; }
          let matched = 0;
          for (const el of sweep) {
            if (matched >= 40) break;
            if (!isVisible(el) || !controlMatches(el)) continue;
            matched++;
            const tag = String(el.tagName || '').toLowerCase();
            const role = shortAttr(el, 'role', 30);
            const aria = shortAttr(el, 'aria-label', 60);
            const title = shortAttr(el, 'title', 60);
            const placeholder = shortAttr(el, 'placeholder', 60);
            const automation = shortAttr(el, 'data-automationid', 60);
            const id = el.id ? collapse(el.id).slice(0, 60) : '';
            const disabled = (!!el.disabled || el.getAttribute('aria-disabled') === 'true') ? 'true' : 'false';
            add('Control: tag=' + tag + ' | role=' + role + ' | aria-label=' + aria + ' | title=' + title
              + ' | placeholder=' + placeholder + ' | id=' + id + ' | control=' + automation
              + ' | disabled=' + disabled);
          }
          add('Control: total=' + matched + ' | barridos=' + sweep.length);
          add('Resumen: asuntoVisible=' + (subjectVisible ? 'true' : 'false')
            + ' | asuntoCoincide=' + (subjectMatches ? 'true' : 'false')
            + ' | asuntoCubierto=' + (subjectCovered ? 'true' : 'false')
            + ' | enviarVisible=' + (sendVisible ? 'true' : 'false')
            + ' | enviarHabilitado=' + (sendEnabled ? 'true' : 'false')
            + ' | enviarCubierto=' + (sendCovered ? 'true' : 'false')
            + ' | newEmailExcluido=' + (newEmailExcluded ? 'true' : 'false')
            + ' | overlays=' + visibleOverlays.length);
          return out;
        }
        """;

    private const string ComposerDiagnosticUnavailable = "(diagnóstico del compositor no disponible)";

    private const string ComposerDiagnosticEmpty = "(sin datos del compositor)";

    /// <summary>
    /// S109/T57: evalúa el script del compositor y devuelve una sola línea saneada para el error de envío. Si la
    /// página cerró, navegó o la evaluación falla, devuelve un texto fijo y el fallo original sigue su curso.
    /// </summary>
    private async Task<string> BuildComposerDiagnosticAsync(OutlookEmailMessage message)
    {
        try
        {
            IPage page = RequirePage();
            string[] scriptLines = await page
                .EvaluateAsync<string[]>(ComposerDiagnosticScript, message.Subject ?? string.Empty)
                .ConfigureAwait(false) ?? [];

            // S127/T72: suma cómo terminó el adjunto (menú visible sin selector nativo, o sin menú). Es estado del
            // DOM y conteos: no lleva asunto, cuerpo ni destinatario.
            string[] lines = [.. scriptLines, _attachmentDiagnostic];

            IEnumerable<string> safe = lines
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Where(line => !ContainsSendContent(line, message) && !line.Contains('@'))
                .Select(line => RedactSendContent(line, message))
                .Select(line => line.Length > 300 ? line[..300] : line)
                .Take(60);

            string summary = string.Join(" | ", safe);

            return summary.Length > 0 ? summary : ComposerDiagnosticEmpty;
        }
        catch (Exception)
        {
            // El diagnóstico es de mejor esfuerzo: nunca cambia el motivo ni tumba el envío.
            return ComposerDiagnosticUnavailable;
        }
    }
}
