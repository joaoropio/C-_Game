const monacoRoot = new URL("lib/monaco-editor/min", document.baseURI).href;
const monacoBase = `${monacoRoot}/vs`;

let monacoPromise;
let nextId = 1;
const editors = new Map();

function loadMonaco() {
    monacoPromise ??= new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = `${monacoBase}/loader.js`;
        script.onerror = () => {
            script.remove();
            reject(new Error("Could not load the Monaco loader."));
        };
        script.onload = () => {
            window.MonacoEnvironment = {
                getWorkerUrl: () => `data:text/javascript;charset=utf-8,${encodeURIComponent(
                    `self.MonacoEnvironment = { baseUrl: "${monacoRoot}/" }; importScripts("${monacoBase}/base/worker/workerMain.js");`)}`
            };
            window.require.config({ paths: { vs: monacoBase } });
            window.require(["vs/editor/editor.main"], () => resolve(window.monaco), reject);
        };
        document.head.appendChild(script);
    }).catch(error => {
        monacoPromise = undefined;
        throw error;
    });
    return monacoPromise;
}

export async function create(element, code, hintId) {
    const monaco = await loadMonaco();
    if (!element.isConnected) {
        return null;
    }
    const editor = monaco.editor.create(element, {
        value: code,
        language: "csharp",
        theme: "vs-dark",
        automaticLayout: true,
        minimap: { enabled: false },
        quickSuggestions: false,
        suggestOnTriggerCharacters: false,
        wordBasedSuggestions: "off",
        snippetSuggestions: "none",
        parameterHints: { enabled: false },
        inlineSuggest: { enabled: false },
        suggest: { showWords: false }
    });
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Space, () => { });
    if (hintId) {
        editor.getDomNode()?.querySelector("textarea")?.setAttribute("aria-describedby", hintId);
    }
    enableKeyboardExit(monaco, editor);
    const id = nextId++;
    editors.set(id, editor);
    return id;
}

const modifierKeys = new Set(["Shift", "Control", "Alt", "Meta", "AltGraph", "CapsLock"]);
const focusableSelector = 'a[href], button, input, select, textarea, summary, [tabindex]:not([tabindex="-1"])';

// Esc then Tab leaves the editor; any other key (or losing focus) disarms. Esc is a command guarded by Monaco's own
// widget context keys, so with suggestions, find or parameter hints open it only closes them and does not arm.
function enableKeyboardExit(monaco, editor) {
    const armed = editor.createContextKey("codeQuestLeaveArmed", false);
    const disarm = () => armed.set(false);
    const leave = direction => {
        disarm();
        neighbourOutside(editor.getDomNode(), direction)?.focus();
    };
    const widgetsClosed = "!suggestWidgetVisible && !findWidgetVisible && !parameterHintsVisible && !renameInputVisible && !inlineSuggestionVisible && !inSnippetMode && !editorHoverVisible && !codeActionMenuVisible";
    editor.addCommand(monaco.KeyCode.Escape, () => {
        // Keep Monaco's own Escape behaviour (drop extra cursors, collapse the selection), then arm.
        if (editor.getSelections().length > 1) {
            editor.trigger("code-quest", "removeSecondaryCursors", null);
        } else if (!editor.getSelection().isEmpty()) {
            editor.setPosition(editor.getPosition());
        }
        armed.set(true);
    }, widgetsClosed);
    editor.addCommand(monaco.KeyCode.Tab, () => leave(1), "codeQuestLeaveArmed");
    editor.addCommand(monaco.KeyMod.Shift | monaco.KeyCode.Tab, () => leave(-1), "codeQuestLeaveArmed");
    editor.onKeyDown(event => {
        const key = event.browserEvent.key;
        if (key !== "Escape" && key !== "Tab" && !modifierKeys.has(key)) {
            disarm();
        }
    });
    editor.onDidBlurEditorText(disarm);
    editor.onMouseDown(disarm);
}

function neighbourOutside(editorNode, direction) {
    const candidates = [...document.querySelectorAll(focusableSelector)].filter(element =>
        !editorNode.contains(element) && !element.disabled && element.getClientRects().length > 0);
    if (direction > 0) {
        return candidates.find(element => editorNode.compareDocumentPosition(element) & Node.DOCUMENT_POSITION_FOLLOWING);
    }
    return candidates.findLast(element => editorNode.compareDocumentPosition(element) & Node.DOCUMENT_POSITION_PRECEDING);
}

export function getValue(id) {
    return editors.get(id).getValue();
}

export function setValue(id, code) {
    editors.get(id).setValue(code);
}

export function insert(id, text) {
    const editor = editors.get(id);
    editor.pushUndoStop();
    const { lineNumber } = editor.getPosition();
    const lineStart = new window.monaco.Range(lineNumber, 1, lineNumber, 1);
    editor.executeEdits("code-quest", [{ range: lineStart, text: text + "\n", forceMoveMarkers: true }]);
    editor.pushUndoStop();
    editor.focus();
}

export function setErrors(id, errors) {
    const model = editors.get(id).getModel();
    const markers = errors.map(error => {
        const line = Math.min(Math.max(error.line, 1), model.getLineCount());
        const lastColumn = model.getLineMaxColumn(line);
        return {
            severity: window.monaco.MarkerSeverity.Error,
            message: error.message,
            startLineNumber: line,
            startColumn: Math.max(Math.min(error.column, lastColumn), 1),
            endLineNumber: line,
            endColumn: lastColumn
        };
    });
    window.monaco.editor.setModelMarkers(model, "code-quest", markers);
}

export function dispose(id) {
    const editor = editors.get(id);
    if (!editor) {
        return;
    }
    const model = editor.getModel();
    editor.dispose();
    model?.dispose();
    editors.delete(id);
}
