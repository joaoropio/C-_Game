const storageKey = "cq.sound";
const peakGain = 0.2;

let context = null;

function soundOn() {
    try {
        return localStorage.getItem(storageKey) !== "off";
    } catch {
        return true;
    }
}

// One context, created on the first sound, which only ever follows a player action.
function audio() {
    if (context === null) {
        const Constructor = window.AudioContext || window.webkitAudioContext;
        if (!Constructor) {
            return null;
        }

        context = new Constructor();
        context.addEventListener?.("statechange", onStateChange);
    }

    if (context.state === "suspended") {
        context.resume().catch(() => { });
    }

    return context;
}

function tone(ctx, type, frequency, start, length, peak) {
    const oscillator = ctx.createOscillator();
    const gain = ctx.createGain();
    oscillator.type = type;
    oscillator.frequency.setValueAtTime(frequency, start);
    gain.gain.setValueAtTime(0.0001, start);
    gain.gain.exponentialRampToValueAtTime(Math.min(peak, peakGain), start + 0.01);
    gain.gain.exponentialRampToValueAtTime(0.0001, start + length);
    oscillator.connect(gain).connect(ctx.destination);
    oscillator.start(start);
    oscillator.stop(start + length + 0.02);
}

const sounds = {
    // C5, E5, G5 rising: about 0.6 s.
    pass: (ctx, now) => [523.25, 659.25, 783.99].forEach((frequency, index) => tone(ctx, "triangle", frequency, now + index * 0.18, 0.24, 0.18)),
    // Two low descending notes: about 0.35 s, soft.
    fail: (ctx, now) => [196, 146.83].forEach((frequency, index) => tone(ctx, "square", frequency, now + index * 0.17, 0.18, 0.05)),
    // One bright blip: about 0.12 s.
    star: (ctx, now) => tone(ctx, "triangle", 1318.5, now, 0.12, 0.12),
};

// Safari only starts or resumes audio inside a user gesture, and on touch only pointerup, touchend and click count as one
// (pointerdown does not). Every gesture tries again until the context is really running; a muted player is left alone,
// and a later switch-on still gets a context on a following gesture.
const gestures = ["pointerup", "touchend", "click", "keydown"];

function release() {
    for (const type of gestures) {
        document.removeEventListener(type, unlock, true);
    }
}

export function unlock() {
    if (!soundOn()) {
        return;
    }

    if (context === null || context.state !== "running") {
        audio();
    }

    if (context !== null && context.state === "running") {
        release();
    }
}

// The one handler, added once with the context: running ends the gesture listening, and leaving running
// (iOS interrupts audio for a call or a tab switch) starts it again.
function onStateChange() {
    if (context.state === "running") {
        release();
    } else {
        arm();
    }
}

function arm() {
    for (const type of gestures) {
        document.addEventListener(type, unlock, { capture: true });
    }
}

arm();

export function play(name) {
    const sound = sounds[name];
    if (!sound || !soundOn()) {
        return;
    }

    const ctx = audio();
    if (ctx !== null) {
        sound(ctx, ctx.currentTime);
    }
}
