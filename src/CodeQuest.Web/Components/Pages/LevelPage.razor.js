const trapped = new Set(["ArrowLeft", "ArrowRight", "Home", "End"]);

// The selection logic lives in C#; this only stops the browser's default scrolling for the same keys.
// Chords (Alt+Arrow history, Ctrl/Cmd+Home/End) keep their browser meaning.
export function trapTabKeys(tablist) {
    tablist.addEventListener("keydown", event => {
        if (trapped.has(event.key) && !event.altKey && !event.ctrlKey && !event.metaKey) {
            event.preventDefault();
        }
    });
}
