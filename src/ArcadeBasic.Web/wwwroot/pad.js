// On-screen controls for a program played without a keyboard, and a gamepad mapped to the
// same keys: a D-pad, A (Space), Q (quit) and Start (Enter). Shared with the player page,
// like screen.js, so a game plays the same in the IDE, from a play link, and in an exported
// page.
//
// Each button sends the key a program already answers — the arrows, Space, Enter and Q —
// through the same Playground KeyDown/KeyUp the keyboard uses, so a game needs no change to
// play on a phone. The pad shows when the primary pointer is coarse (a touch screen) or with
// ?pad in the address; a gamepad works wherever one is connected. A program that only prints
// has no canvas to sit over, so the pad is docked under its output instead — text adventures
// and quizzes play too.

/** The pad's buttons: the key each sends (KeyboardEvent.code and .key, as the keyboard
 *  gives them, so INKEY$ sees the same text) and how it's labelled. */
export const PAD_KEYS = {
  up:    { code: 'ArrowUp',    key: 'ArrowUp',    label: '▲',     name: 'Up' },
  down:  { code: 'ArrowDown',  key: 'ArrowDown',  label: '▼',     name: 'Down' },
  left:  { code: 'ArrowLeft',  key: 'ArrowLeft',  label: '◀',     name: 'Left' },
  right: { code: 'ArrowRight', key: 'ArrowRight', label: '▶',     name: 'Right' },
  a:     { code: 'Space',      key: ' ',          label: 'A',     name: 'A (Space)' },
  q:     { code: 'KeyQ',       key: 'q',          label: 'Q',     name: 'Q (quit)' },
  start: { code: 'Enter',      key: 'Enter',      label: 'Start', name: 'Start (Enter)' },
};

// A stick turns into a direction at 0.55 and lets go at 0.35, so it can't chatter on its edge.
const STICK = 0.55, RELEASE = 0.35;

// A held direction or A repeats, as a keyboard's does: programs that read INKEY$ a step at a
// time (Snake, Tetris) then move while a gamepad's D-pad is held. Q and Start don't repeat.
const REPEATS = new Set(['up', 'down', 'left', 'right', 'a']);
const REPEAT_DELAY = 400, REPEAT_EVERY = 60;
const KEY_BY_CODE = new Map(Object.values(PAD_KEYS).map(key => [key.code, key]));

/** The pad keys a standard-mapping gamepad holds, given the ones it held last time
 *  (`previous`): up, down, left, right, a, q and start. Left stick or D-pad; A is Space,
 *  B is Q, Start is Enter. */
export function gamepadKeys(pad, previous = new Set()) {
  const held = new Set();
  const button = index => {
    const b = pad.buttons?.[index];
    return typeof b === 'number' ? b > 0.5 : b?.pressed === true || (b?.value ?? 0) > 0.5;
  };
  const axis = index => pad.axes?.[index] ?? 0;
  const direction = (value, negative, positive) => {
    if (value <= -STICK) return negative;
    if (value >= STICK) return positive;
    if (Math.abs(value) < RELEASE) return null;
    return previous.has(negative) ? negative : previous.has(positive) ? positive : null;
  };
  const across = direction(axis(0), 'left', 'right'), along = direction(axis(1), 'up', 'down');
  if (button(14) || across === 'left') held.add('left');
  if (button(15) || across === 'right') held.add('right');
  if (button(12) || along === 'up') held.add('up');
  if (button(13) || along === 'down') held.add('down');
  if (button(2)) held.add('a');       // (X as well as A: either one is the main button)
  if (button(0)) held.add('a');
  if (button(1)) held.add('q');
  if (button(9)) held.add('start');
  return held;
}

/**
 * Put the pad over `canvas` and pass what it and a gamepad press to the program.
 * `active()` says whether a program is running (the pad hides when it isn't, and while it's
 * reading a line). Returns `{ refresh, newRun }`: a page calls newRun when a program starts
 * (clearing an earlier ×) and refresh when it resumes from an INPUT.
 */
export function attachPad(canvas, { program, audio, active = () => true }) {
  const forced = new URLSearchParams(location.search).has('pad');
  const coarse = typeof window.matchMedia === 'function' ? window.matchMedia('(pointer: coarse)') : null;
  const host = canvas.parentElement ?? document.body;   // (the panel that goes full screen)

  const pad = document.createElement('div');
  pad.className = 'virtualPad';
  pad.hidden = true;
  pad.setAttribute('role', 'group');
  pad.setAttribute('aria-label', 'Touch controls');

  const buttons = new Map();     // slot → its button
  const held = new Map();        // key code → the sources holding it (a finger's id, or "gamepad 0")
  const repeats = new Map();     // key code → when its next repeat is due (a held direction or A)
  const gamepads = new Map();    // gamepad index → the slots it held last time
  let dismissed = false;         // (this run: the × was tapped. The next run shows it again)

  /** Hold the key `slot` sends, for one source (a finger, or a gamepad): KeyDown the first
   *  time anything holds it, so a finger and a button pressed together are one key. */
  function down(slot, source) {
    const { code, key } = PAD_KEYS[slot];
    let holders = held.get(code);
    if (!holders) held.set(code, holders = new Set());
    if (holders.has(source)) return;
    audio?.unlock();
    if (holders.size === 0) {
      program()?.KeyDown(code, key, false);
      if (REPEATS.has(slot)) repeats.set(code, performance.now() + REPEAT_DELAY);
    }
    holders.add(source);
  }

  /** Let the key `slot` sends go, for one source: KeyUp once nothing holds it. */
  function up(slot, source) {
    const { code } = PAD_KEYS[slot];
    const holders = held.get(code);
    if (!holders?.delete(source) || holders.size > 0) return;
    held.delete(code);
    repeats.delete(code);
    program()?.KeyUp(code);
  }

  /** Let go of every key whose holder `predicate` picks (all of them, for none). */
  function releaseIf(predicate) {
    for (const [code, holders] of [...held]) {
      for (const source of [...holders]) if (predicate(source)) holders.delete(source);
      if (holders.size) continue;
      held.delete(code);
      repeats.delete(code);
      program()?.KeyUp(code);
    }
  }

  /** A held key's auto-repeat: KeyDown(repeat), as a keyboard sends it (INKEY$ hears it;
   *  KEYDOWN is already true from the first press). */
  function repeatHeld() {
    const now = performance.now();
    for (const [code, due] of [...repeats]) {
      if (now < due) continue;
      const key = KEY_BY_CODE.get(code);
      program()?.KeyDown(code, key.key, true);
      repeats.set(code, now + REPEAT_EVERY);
    }
  }

  function makeButton(slot, className) {
    const key = PAD_KEYS[slot];
    const button = document.createElement('button');
    button.type = 'button';
    button.className = className;
    button.dataset.slot = slot;
    button.textContent = key.label;
    button.setAttribute('aria-label', key.name);
    button.tabIndex = -1;                          // (a keyboard has better keys than these)
    button.addEventListener('pointerdown', e => {
      if (e.button !== 0) return;                  // (a finger, or the left button)
      e.preventDefault();
      try { canvas.focus({ preventScroll: true }); } catch { /* (no focus to give) */ }
      try { button.setPointerCapture(e.pointerId); } catch { /* (not a live pointer: a test's) */ }
      button.classList.add('down');
      down(slot, e.pointerId);
    });
    const release = e => { button.classList.remove('down'); up(slot, e.pointerId); };
    for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) button.addEventListener(type, release);
    button.addEventListener('contextmenu', e => e.preventDefault());
    buttons.set(slot, button);
    return button;
  }

  const move = document.createElement('div');
  move.className = 'move';
  move.append(...['up', 'left', 'down', 'right'].map(slot => makeButton(slot, 'key')));
  const actions = document.createElement('div');
  actions.className = 'actions';
  const side = document.createElement('div');   // (Start over Q: two thumb-sized keys still fit
  side.className = 'side';                      //  beside A on the narrowest phone)
  side.append(makeButton('start', 'key start'), makeButton('q', 'key quit'));
  actions.append(makeButton('a', 'key a'), side);
  const dismiss = document.createElement('button');
  dismiss.type = 'button';
  dismiss.className = 'dismiss';
  dismiss.textContent = '×';
  dismiss.setAttribute('aria-label', 'Hide the controls');
  dismiss.title = 'Hide the controls (they come back next run)';
  dismiss.tabIndex = -1;
  dismiss.addEventListener('pointerdown', e => {
    e.preventDefault();
    dismissed = true;
    hide();
  });
  pad.append(move, actions, dismiss);
  // Inside the screen's own panel, so it stays put when the panel goes full screen (the
  // Fullscreen API shows the fullscreen element and what's inside it, nothing else).
  host.append(pad);

  function pollGamepads() {
    let list = [];
    try { list = navigator.getGamepads?.() ?? []; } catch { /* (no gamepad API here) */ }
    // A pad that's gone (unplugged, or no longer listed) lets go of what it held.
    for (const [index, before] of [...gamepads]) {
      if (list[index]?.connected) continue;
      for (const slot of before) up(slot, `gamepad ${index}`);
      gamepads.delete(index);
    }
    for (let i = 0; i < list.length; i++) {
      const gamepad = list[i];
      if (!gamepad?.connected) continue;
      const before = gamepads.get(i) ?? new Set(), source = `gamepad ${i}`;
      const now = gamepadKeys(gamepad, before);
      for (const slot of now) if (!before.has(slot)) down(slot, source);
      for (const slot of before) if (!now.has(slot)) up(slot, source);
      gamepads.set(i, now);
    }
  }

  /** Size and place the pad over the screen — or dock it under the output when a program
   *  only prints — and hide it when it isn't wanted. */
  function place() {
    const box = canvas.getBoundingClientRect();
    const wanted = !dismissed && (forced || coarse?.matches === true);
    if (!wanted) return hide();
    const overScreen = box.width > 2 && box.height > 2;
    pad.hidden = false;
    pad.classList.toggle('docked', !overScreen);
    host.classList.toggle('pad-docked', !overScreen);
    // Keys stay at least 44 px (the touch guideline) and grow with a big screen; the pad is
    // sized to fit a phone in portrait without shrinking below that.
    const scale = overScreen ? Math.min(1.25, Math.max(1, box.height / 420)) : 1;
    pad.style.setProperty('--pad-scale', scale.toFixed(2));
    if (!overScreen) {
      for (const property of ['left', 'top', 'width', 'height']) pad.style.removeProperty(property);
      // Leave room under the output to scroll its last lines clear of the bar.
      const room = `${pad.offsetHeight + 10}px`;
      if (host.style.getPropertyValue('--pad-space') !== room) host.style.setProperty('--pad-space', room);
      return;
    }
    host.style.removeProperty('--pad-space');
    pad.style.left = `${box.left}px`;
    pad.style.top = `${box.top}px`;
    pad.style.width = `${box.width}px`;
    pad.style.height = `${box.height}px`;
  }

  function hide() {
    pad.hidden = true;
    host.classList.remove('pad-docked');
    host.style.removeProperty('--pad-space');
    for (const button of buttons.values()) button.classList.remove('down');
    releaseIf(source => typeof source === 'number');      // (fingers; a gamepad plays on)
  }

  function releaseAll() {
    releaseIf(() => true);
    gamepads.clear();
  }

  let waiting = false;            // (one animation frame at a time)

  /** A program is starting: show the controls now (and forget an earlier ×). */
  function newRun() {
    dismissed = false;
    frame();
  }

  function frame() {
    if (!active()) {
      dismissed = false;            // (the next program gets the pad, whatever the last one did)
      hide();
      releaseAll();
      return;                       // (nothing to watch until a page says newRun or refresh)
    }
    pollGamepads();
    place();
    repeatHeld();
    queue();
  }

  function queue() {
    if (waiting) return;
    waiting = true;
    requestAnimationFrame(() => { waiting = false; frame(); });
  }

  // Tapping another app or locking the phone sends no pointerup: let go of everything.
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden) return;
    for (const button of buttons.values()) button.classList.remove('down');
    releaseAll();
  });

  queue();
  return { refresh: frame, newRun };
}
