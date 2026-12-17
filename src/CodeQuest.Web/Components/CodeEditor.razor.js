const monacoRoot = new URL("lib/monaco-editor/min", document.baseURI).href;
const monacoBase = `${monacoRoot}/vs`;

let monacoPromise;
let nextId = 1;
const editors = new Map();
// model uri -> the .NET side of the editor that owns it. One completion provider serves the whole page and finds its editor here.
const completionTargets = new Map();
let providerRegistered = false;

// Indexed by CompletionKind (CompletionItem.cs pins the numbers): Keyword, Local, Parameter, Field, Property, Method, Event, Type, Namespace, EnumMember.
const itemKinds = ["Keyword", "Variable", "Variable", "Field", "Property", "Method", "Event", "Class", "Module", "EnumMember"];

function registerCompletionProvider(monaco) {
    if (providerRegistered) {
        return;
    }
    providerRegistered = true;
    monaco.languages.registerCompletionItemProvider("csharp", {
        triggerCharacters: ["."],
        async provideCompletionItems(model, position) {
            const target = completionTargets.get(model.uri.toString());
            if (!target) {
                return { suggestions: [] };
            }
            let items;
            try {
                items = await target.invokeMethodAsync("CompleteAsync", model.getValue(), position.lineNumber, position.column);
            } catch {
                return { suggestions: [] };
            }
            const word = model.getWordUntilPosition(position);
            const range = new monaco.Range(position.lineNumber, word.startColumn, position.lineNumber, word.endColumn);
            return {
                suggestions: (items ?? []).map(item => ({
                    label: item.label,
                    kind: monaco.languages.CompletionItemKind[itemKinds[item.kind] ?? "Text"],
                    detail: item.detail,
                    insertText: item.label,
                    range
                }))
            };
        }
    });
}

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

export async function create(element, code, hintId, dotNetRef) {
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
        quickSuggestions: { other: true, comments: false, strings: false },
        suggestOnTriggerCharacters: true,
        wordBasedSuggestions: "off",
        snippetSuggestions: "none",
        parameterHints: { enabled: false },
        inlineSuggest: { enabled: false },
        suggest: { showWords: false }
    });
    if (hintId) {
        editor.getDomNode()?.querySelector("textarea")?.setAttribute("aria-describedby", hintId);
    }
    enableKeyboardExit(monaco, editor);
    if (dotNetRef) {
        registerCompletionProvider(monaco);
        completionTargets.set(editor.getModel().uri.toString(), dotNetRef);
    }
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
    if (model) {
        completionTargets.delete(model.uri.toString());
    }
    editor.dispose();
    model?.dispose();
    editors.delete(id);
}
