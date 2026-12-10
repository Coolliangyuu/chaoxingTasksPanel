// Runs only in the assignment details WebView, before the page's handlers.
((english, requestKey) => {
  const learning = url => url.protocol === 'https:' &&
    (url.hostname === 'chaoxing.com' || url.hostname.endsWith('.chaoxing.com'));
  const workPage = url => learning(url) &&
    /\/work\/(?!all-task(?:\/|$)|stu-work(?:\/|$))[^/]+|\/android\/mtaskmsgspecial$/i.test(url.pathname);
  try {
    if (!workPage(new URL(window.top.location.href))) return;
  } catch {
    // Cross-origin editors can read ancestor origins, but not the parent URL.
    // Host-side fallback also validates the top-level URL and the frame URI.
    try {
      const ancestor = location.ancestorOrigins[location.ancestorOrigins.length - 1];
      if (!learning(new URL(location.href)) || !learning(new URL(ancestor))) return;
    } catch { return; }
  }

  if (window === window.top) {
    let hint;
    window.chaoxingPanelPasteHint = show => {
      if (!show) {
        hint?.remove();
        hint = null;
        return;
      }
      if (hint?.isConnected) return;
      hint = document.createElement('div');
      hint.setAttribute('data-chaoxing-panel-paste-hint', '');
      const shadow = hint.attachShadow({ mode: 'closed' });
      const message = document.createElement('div');
      message.setAttribute('role', 'status');
      message.style.cssText = [
        'box-sizing:border-box;width:max-content;max-width:calc(100vw - 32px)',
        'padding:12px 20px;border:1px solid #31909a;border-radius:10px',
        'background:#123745;color:white;box-shadow:0 6px 20px #1029374d',
        'text-align:center;font:600 16px/1.5 "Segoe UI","Microsoft YaHei UI",sans-serif'
      ].join(';');
      const text = english
        ? ['If pasting doesn’t work, ', 'paste again', ' to open the force-paste prompt.']
        : ['如果无法粘贴，请', '再试一次', '，即可打开强制粘贴确认。'];
      const action = document.createElement('strong');
      action.style.color = '#ffe092';
      action.textContent = text[1];
      message.append(text[0], action, text[2]);
      hint.style.cssText = 'all:initial;position:fixed;z-index:2147483647;left:50%;top:clamp(44px,9vh,76px);transform:translateX(-50%);pointer-events:none';
      shadow.append(message);
      document.documentElement.append(hint);
      if (!window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
        message.animate([{ opacity: 0, transform: 'translateY(-5px)' }, { opacity: 1, transform: 'none' }],
          { duration: 140, easing: 'ease-out' });
      }
    };
  }

  const tether = Symbol.for('chaoxingPanel.homeworkPaste.refresh');
  const isLocal = href => href === 'about:blank' || href === 'about:srcdoc';

  function install(win) {
    if (win[tether]) { win[tether](); return; }
    const { document, HTMLElement, HTMLInputElement, HTMLTextAreaElement, InputEvent, performance } = win;
    const getSelection = () => win.getSelection();
    const bridge = win.chrome?.webview;
    const post = bridge?.postMessage?.bind(bridge);
    function requestPaste(direct) {
      if (!post) return false;
      try {
        post(requestKey + (direct ? ':direct' : ':blocked'));
        return true;
      } catch { return false; }
    }
    let promptHost;
    let contextEdit;
    let documentRoot;
    let listeners;
    let nativeEdit;
    let nativeChild;
    const textBox = field => field instanceof HTMLInputElement || field instanceof HTMLTextAreaElement;
    const content = field => textBox(field) ? field.value : field.innerHTML;
    function capture(target) {
      const selection = getSelection();
      let field = target;
      if (!(field instanceof HTMLElement) || !textBox(field) && !field.isContentEditable) {
        const anchor = selection?.anchorNode;
        const element = anchor instanceof HTMLElement ? anchor : anchor?.parentElement;
        field = document.activeElement;
        if (!textBox(field) && element?.isContentEditable) field = element;
      }
      if (!(field instanceof HTMLElement)) return null;
      let range;
      if (textBox(field)) {
        if (field.disabled || field.readOnly || field.selectionStart === null ||
            field instanceof HTMLInputElement && field.type === 'password') return null;
        range = [field.selectionStart, field.selectionEnd, field.selectionDirection];
      } else {
        if (field.isContentEditable) {
          while (field.parentElement?.isContentEditable) field = field.parentElement;
        } else if (document.designMode.toLowerCase() === 'on') field = document.body;
        else return null;
        if (selection?.rangeCount) {
          range = selection.getRangeAt(0).cloneRange();
          if (!field.contains(range.startContainer) || !field.contains(range.endContainer)) return null;
        } else {
          // A focused iframe can report an empty selection before the editor creates its caret.
          // Check the focused iframe and editing element independently of window activation.
          if (!inFocusedFrame() || !field.matches(':focus-within')) return null;
          range = document.createRange();
          range.selectNodeContents(field);
          range.collapse(false);
        }
      }
      return { field, range, original: content(field), changed: false, beforeInput: null };
    }

    function insert({ field, range, original }, text) {
      if (!field.isConnected || field.ownerDocument !== document || content(field) !== original || field.disabled || field.readOnly) return false;
      field.focus();
      const nativeField = textBox(field);
      const selection = getSelection();
      if (nativeField) {
        if (field.selectionStart === null || field instanceof HTMLInputElement && field.type === 'password') return false;
        const [start, end, direction] = range;
        text = text.replace(/\r\n?/g, '\n');
        if (field instanceof HTMLInputElement) text = text.replace(/\n/g, '');
        if (field.maxLength >= 0) text = text.slice(0, Math.max(0, field.maxLength - original.length + end - start));
        if (!text) return false;
        if (original.slice(start, end) === text) return true;
        field.setSelectionRange(start, end, direction);
      } else {
        if (!selection || (!field.isContentEditable && document.designMode.toLowerCase() !== 'on') ||
            !field.contains(range.startContainer) || !field.contains(range.endContainer)) return false;
        selection.removeAllRanges();
        selection.addRange(range.cloneRange());
      }

      // First use the browser editor so the action participates in its undo stack.
      try { document.execCommand('insertText', false, text); }
      catch { /* Some embedded editors disable the command. */ }
      if (content(field) !== original) return true;
      if (!field.isConnected) return false;

      if (!nativeField) {
        if (range.toString() === text) return true;
        const editable = node => (node instanceof HTMLElement ? node : node.parentElement)?.isContentEditable;
        if ((!field.isContentEditable && document.designMode.toLowerCase() !== 'on') ||
            !field.contains(range.startContainer) || !field.contains(range.endContainer) ||
            field.isContentEditable && (!editable(range.startContainer) || !editable(range.endContainer))) return false;
        const literal = document.createDocumentFragment();
        text.split(/\r\n?|\n/).forEach((line, index) => {
          if (index) literal.append(document.createElement('br'));
          literal.append(document.createTextNode(line));
        });
        const last = literal.lastChild;
        range.deleteContents();
        range.insertNode(literal);
        range.setStartAfter(last);
        range.collapse(true);
        selection.removeAllRanges();
        selection.addRange(range);
      } else {
        if (field.readOnly || field.disabled) return false;
        field.setRangeText(text, range[0], range[1], 'end');
      }
      field.dispatchEvent(new InputEvent('input', {
        bubbles: true, composed: true, inputType: 'insertText', data: text
      }));
      return content(field) !== original;
    }

    function ask(attempt, clipboard, fromMenu = false) {
      const { field, original } = attempt;
      if (promptHost || !field.isConnected || content(field) !== original || !document.body ||
          (!fromMenu && document.designMode.toLowerCase() !== 'on' && !field.matches(':focus-within'))) return false;
      const host = document.createElement('div');
      const shadow = host.attachShadow({ mode: 'closed' });
      const dialog = document.createElement('dialog');
      dialog.style.cssText = 'box-sizing:border-box;width:min(440px,calc(100vw - 16px));max-height:calc(100vh - 8px);overflow:auto;padding:12px;border:1px solid #a9c4ce;border-radius:8px;background:white;color:#182839;font:14px system-ui';
      const prompt = document.createElement('p');
      prompt.id = 'prompt';
      prompt.style.margin = '0 0 8px';
      prompt.textContent = english ? 'This field blocks pasting. Force paste?' : '检测到此文本框无法粘贴，是否强制粘贴？';
      dialog.setAttribute('aria-labelledby', 'prompt');
      dialog.append(prompt);
      let input;
      if (!clipboard) {
        // Some handlers cancel Ctrl+V at keydown, before any clipboard data is sent.
        input = document.createElement('textarea');
        input.rows = 2;
        input.style.cssText = 'box-sizing:border-box;width:100%;margin-bottom:6px';
        input.placeholder = english ? 'Paste your text here first' : '请先将文本粘贴到这里';
        input.setAttribute('aria-label', input.placeholder);
        dialog.append(input);
      }
      const result = document.createElement('p');
      result.hidden = true;
      result.setAttribute('role', 'alert');
      dialog.append(result);
      const actions = document.createElement('div');
      actions.style.cssText = 'display:flex;gap:8px;justify-content:flex-end';
      const cancel = document.createElement('button');
      cancel.textContent = english ? 'Cancel' : '取消';
      const confirm = document.createElement('button');
      confirm.textContent = english ? 'Paste plain text' : '粘贴纯文本';
      confirm.disabled = !!input;
      input?.addEventListener('input', () => { confirm.disabled = !input.value; });
      actions.append(cancel, confirm);
      dialog.append(actions);
      shadow.append(dialog);
      // UEditor uses the entire body as the answer. Keep the prompt outside it.
      document.documentElement.append(host);
      promptHost = host;

      function close() {
        dialog.close();
        host.remove();
        promptHost = null;
        if (field.isConnected) field.focus();
      }
      cancel.onclick = close;
      dialog.oncancel = event => { event.preventDefault(); close(); };
      confirm.onclick = event => {
        if (!event.isTrusted) return;
        const text = input?.value ?? clipboard;
        if (!text) return;
        dialog.close(); // The editor must be interactive before restoring its selection.
        let inserted = false;
        try { inserted = insert(attempt, text); } catch { /* Report the failed edit below. */ }
        if (inserted) {
          host.remove();
          promptHost = null;
          return;
        }
        dialog.showModal();
        result.textContent = english
          ? 'Could not insert the text. Close this dialog, then select the editing position and try again.'
          : '未能写入文本。请关闭提示框，重新点击要编辑的位置后再试。';
        result.hidden = false;
        cancel.focus();
      };
      dialog.showModal();
      (input ?? cancel).focus();
      return true;
    }

    function inFocusedFrame() {
      try {
        for (let frame = win; frame !== frame.parent; frame = frame.parent)
          if (frame.parent.document.activeElement !== frame.frameElement) return false;
        return true;
      } catch {
        return document.hasFocus();
      }
    }

    // The native menu may take focus from WebView2. Identify the exact editor via
    // the parent document's active iframe chain, not the URL shared by its peers.
    win.chaoxingPanelPasteAssistant = fromMenu => {
      refresh();
      if (!inFocusedFrame()) return false;
      const active = document.activeElement;
      if (active?.tagName === 'IFRAME') {
        try {
          const child = active.contentWindow;
          if (!learning(new URL(child.location.href)) && !isLocal(child.location.href)) return false;
          install(child);
          return child.chaoxingPanelPasteAssistant?.(fromMenu) === true;
        } catch { return false; }
      }
      if (!fromMenu && !document.hasFocus()) return false;
      const current = capture(active);
      const recent = contextEdit;
      contextEdit = null;
      const edit = fromMenu && recent && current && recent.edit.field === current.field &&
          performance.now() - recent.time < 30000 ? recent.edit : current;
      return !!edit && (requestPaste(fromMenu) || ask(edit, '', fromMenu));
    };

    // A ticket represents one user paste attempt in one editor. The host only
    // supplies clipboard text for "insert" after its confirmation dialog.
    win.chaoxingPanelNativePaste = (action, ticket, text) => {
      refresh();
      if (action === 'prepare') {
        if (!inFocusedFrame() || promptHost) return false;
        const active = document.activeElement;
        if (active?.tagName === 'IFRAME') {
          try {
            const child = active.contentWindow;
            if (!learning(new URL(child.location.href)) && !isLocal(child.location.href)) return false;
            install(child);
            if (!child.chaoxingPanelNativePaste('prepare', ticket, null)) return false;
            nativeChild = { ticket, child, frame: active, doc: child.document };
            return true;
          } catch { return false; }
        }
        const edit = capture(active);
        if (!edit || !edit.field.matches(':focus-within') && document.designMode.toLowerCase() !== 'on') return false;
        attempt = null;
        nativeEdit = { ticket, edit };
        return true;
      }
      if (nativeChild?.ticket === ticket) {
        const {child, frame, doc} = nativeChild;
        if (action === 'clear' || action === 'insert') nativeChild = null;
        try {
          if (!frame.isConnected || doc !== child.document) return null;
          return child.chaoxingPanelNativePaste(action, ticket, text);
        } catch { return null; }
      }
      if (nativeEdit?.ticket !== ticket) return null;
      const {edit} = nativeEdit;
      if (action === 'clear') {
        nativeEdit = null;
        return true;
      }
      if (!inFocusedFrame() || !edit.field.isConnected ||
          !edit.field.matches(':focus-within') && document.designMode.toLowerCase() !== 'on') return null;
      if (action === 'arm') {
        if (content(edit.field) !== edit.original) return false;
        nativeEdit.waitingForRepeat = true;
        return true;
      }
      if (action === 'repeat') {
        if (!nativeEdit.waitingForRepeat || content(edit.field) !== edit.original) return false;
        const current = capture(document.activeElement);
        if (!current || current.field !== edit.field) return false;
        attempt = null;
        nativeEdit = { ticket, edit: current };
        return true;
      }
      if (action === 'state') return content(edit.field) === edit.original ? 'unchanged' : 'changed';
      if (action === 'insert') {
        nativeEdit = null;
        return typeof text === 'string' && !!text && insert(edit, text);
      }
      return null;
    };

    let attempt;
    const withinPrompt = event => promptHost && event.composedPath().includes(promptHost);
    function checkLater(edit, event, clipboard) {
      setTimeout(() => {
        if (attempt !== edit) return;
        attempt = null;
        if (edit.changed || content(edit.field) !== edit.original) return;
        if (clipboard || event.defaultPrevented || edit.beforeInput?.defaultPrevented)
          if (!requestPaste(false)) ask(edit, clipboard);
      }, 300);
    }
    function isPasteKey(event) {
      return !event.altKey && !event.metaKey &&
        (event.ctrlKey && event.code === 'KeyV' || event.shiftKey && event.key === 'Insert');
    }
    let menu;
    function offerPaste(edit, x, y) {
      menu?.remove();
      const item = document.createElement('button');
      item.type = 'button';
      item.textContent = english ? 'Paste assistant…' : '粘贴辅助…';
      item.style.cssText = 'position:fixed;z-index:2147483647;background:white;color:#182839;padding:6px 10px;border:1px solid #a9c4ce;border-radius:5px';
      item.style.left = Math.max(0, Math.min(x, win.innerWidth - 150)) + 'px';
      item.style.top = Math.max(0, Math.min(y, win.innerHeight - 32)) + 'px';
      document.documentElement.append(item);
      menu = item;
      item.onpointerdown = event => event.preventDefault();
      item.onclick = event => {
        item.remove();
        if (event.isTrusted && inFocusedFrame() && !requestPaste(true)) ask(edit, '', true);
      };
      setTimeout(() => item.remove(), 3500);
    }
    function refresh() {
      const root = document.documentElement;
      if (!root || documentRoot === root) return;
      // document.open() removes listeners from the iframe's Window even though
      // properties on that Window survive. Reattach once for the new DOM root.
      listeners?.abort();
      listeners = new AbortController();
      documentRoot = root;
      contextEdit = null;
      attempt = null;
      promptHost = null;
      menu = null;
      nativeEdit = null;
      nativeChild = null;
      bindHandlers({ capture: true, signal: listeners.signal });
    }

    function bindHandlers(options) {
      win.addEventListener('keydown', event => {
        if (withinPrompt(event)) {
          // Keep the browser's normal paste behavior in the confirmation text box.
          if (!isPasteKey(event)) return;
          event.stopImmediatePropagation();
          return;
        }
        if (nativeEdit && !nativeEdit.waitingForRepeat || !event.isTrusted || event.repeat || event.isComposing || !isPasteKey(event)) return;
        const edit = capture(event.composedPath()[0]);
        if (!edit) return;
        attempt = edit;
        setTimeout(() => {
          if (attempt !== edit) return;
          attempt = null;
          if (edit.changed || content(edit.field) !== edit.original) return;
          if (!requestPaste(false)) ask(edit, '');
        }, 300);
      }, options);
      win.addEventListener('paste', event => {
        if (withinPrompt(event)) {
          event.stopImmediatePropagation();
          return;
        }
        if (nativeEdit && !nativeEdit.waitingForRepeat || !event.isTrusted) return;
        const edit = capture(event.composedPath()[0]);
        if (!edit) return;
        attempt = edit;
        const text = event.clipboardData?.getData('text/plain');
        checkLater(edit, event, text ?? '');
      }, options);
      win.addEventListener('contextmenu', event => {
        if (!event.isTrusted || withinPrompt(event)) return;
        contextEdit = null;
        const target = event.composedPath()[0];
        if (!(target instanceof HTMLElement) ||
            (!textBox(target) && !target.isContentEditable && document.designMode.toLowerCase() !== 'on')) return;
        const edit = capture(target);
        if (!edit) return;
        contextEdit = { edit, time: performance.now() };
        setTimeout(() => {
          // If the editor hides the browser menu, keep an explicit paste entry.
          if (event.defaultPrevented && !promptHost && edit.field.isConnected)
            offerPaste(edit, event.clientX, event.clientY);
        }, 0);
      }, options);
      win.addEventListener('beforeinput', event => {
        if (withinPrompt(event)) {
          event.stopImmediatePropagation();
          return;
        }
        if (attempt && event.isTrusted && event.inputType === 'insertFromPaste' &&
            attempt.field.contains(event.target)) attempt.beforeInput = event;
      }, options);
      win.addEventListener('input', event => {
        if (attempt && attempt.field.contains(event.target) && content(attempt.field) !== attempt.original)
          attempt.changed = true;
      }, options);
    }
    win[tether] = refresh;
    refresh();
  }

  function refreshEditors() {
    for (const frame of document.querySelectorAll('iframe[id^="ueditor_"]')) {
      try {
        // UEditor can populate the initial about:blank document without a
        // navigation to run WebView2's document-created script in the editor.
        const child = frame.contentWindow;
        if (!child?.document?.body) continue;
        if (isLocal(child.location.href) || learning(new URL(child.location.href))) install(child);
      } catch { /* Different-origin frames run the injected script themselves. */ }
    }
  }

  install(window);
  const scan = () => {
    window[tether]?.();
    refreshEditors();
  };
  // A parent scan also rebinds editor listeners dropped by document.open().
  setInterval(scan, 200);
  scan();
})(PANEL_PASTE_ENGLISH, PANEL_PASTE_REQUEST_KEY);
