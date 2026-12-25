// The Flag button and what follows it, in the row under the player (F04).
// Adapter over an injected document: flag-model.js decides, this draws
// `flagView` and sends what it is told to.
//
// - `element` goes into the switch's closed shadow root, after the count
//   (player-switch.js), which keeps the keys pressed in the row from YouTube
//   and gives back the focus when YouTube takes the row out.
// - Every part is made once and shown or hidden, never rebuilt, so a render
//   cannot take the text or the focus out of the note box.
// - The focus follows only a keyboard: a click with the mouse leaves it with
//   the page, so that space goes on pausing the video rather than pressing
//   whichever choice appeared.
// - The capture is read in the click itself, before anything else runs.

import { INITIAL_FLAG, flagView, reduceFlag } from './flag-model.js';
import { FLAG_NOTE_MAX } from './protocol.js';
import { COLOURS, FONT, ringOnFocus, styleOf } from './row-style.js';

const DURING_AD = 'Not while an ad plays.';
const FLAG_TITLE = 'Flag a swear that got through, or a cut that was wrong, to review later.';

/**
 * @param {object} options
 * @param {Document} options.document
 * @param {(message: import('./protocol.js').Message) => Promise<import('./protocol.js').Reply>} options.send
 * @param {() => import('./flag-model.js').Capture | null} options.capture  What the player is doing now; null when there is nothing to flag.
 * @param {() => string} options.serverUrl  The saved address, for the review link.
 * @param {() => string} [options.newRequestId]
 * @param {(fn: () => void, ms: number) => unknown} [options.setTimeout]
 * @param {(id: any) => void} [options.clearTimeout]
 */
export function createFlagControl({
  document,
  send,
  capture,
  serverUrl,
  newRequestId = () => crypto.randomUUID(),
  setTimeout = globalThis.setTimeout,
  clearTimeout = globalThis.clearTimeout,
}) {
  let state = INITIAL_FLAG;
  /** The switch is off. */
  let off = false;
  let shown = { visible: false, enabled: false };
  let destroyed = false;
  /** @type {Set<unknown>} */
  const timers = new Set();

  /** @param {string} tag @param {string} part @param {Record<string, string>} styles @returns {any} */
  function make(tag, part, styles) {
    const element = document.createElement(tag);
    element.setAttribute('data-part', part);
    styleOf(element, { all: 'initial', 'font-family': FONT, 'font-size': '12px', 'line-height': '18px', ...styles });
    return element;
  }

  /** @param {string} part @param {string} text @param {() => void} press */
  function makeButton(part, text, press) {
    const button = make('button', part, {
      display: 'none',
      padding: '4px 10px',
      'border-radius': '16px',
      background: COLOURS.fill,
      color: COLOURS.text,
      'white-space': 'nowrap',
      cursor: 'pointer',
      'user-select': 'none',
    });
    button.type = 'button';
    button.textContent = text;
    button.addEventListener('click', (/** @type {MouseEvent} */ event) => {
      event.preventDefault();
      if (destroyed) return;
      press();
      // A press from the keyboard has no click count.
      if (event.detail === 0) keepFocus(button);
    });
    ringOnFocus(button);
    return button;
  }

  const element = make('div', 'flag', {
    display: 'none',
    'flex-wrap': 'wrap',
    'align-items': 'center',
    gap: '4px 8px',
    'min-width': '0',
    'margin-inline-start': '4px',
  });
  element.setAttribute('role', 'group');
  element.setAttribute('aria-label', 'Flag for review');

  const flag = makeButton('flag-button', '⚑ Flag', () =>
    dispatch({ type: 'flag', capture: shown.enabled ? capture() : null, requestId: newRequestId() }),
  );
  const at = make('span', 'at', { display: 'none', color: COLOURS.muted });
  const missed = makeButton('missed', 'Missed a swear', () => dispatch({ type: 'choose', kind: 'missed' }));
  const badCut = makeButton('bad-cut', 'Bad cut', () => dispatch({ type: 'choose', kind: 'bad_cut' }));
  badCut.title = 'A cut that was not a swear, or that was too long or too short.';
  // Always in the page: a live region that appears with its text is not read out.
  const status = make('span', 'flag-status', { color: COLOURS.text, 'min-width': '0', 'overflow-wrap': 'anywhere' });
  status.setAttribute('role', 'status');
  const retry = makeButton('retry', 'Retry', () => dispatch({ type: 'retry' }));
  const note = make('input', 'note', {
    display: 'none',
    'box-sizing': 'border-box',
    flex: '1 1 120px',
    'min-width': '0',
    'max-width': '320px',
    padding: '3px 10px',
    border: `1px solid ${COLOURS.outline}`,
    'border-radius': '12px',
    background: 'transparent',
    color: COLOURS.text,
    cursor: 'text',
  });
  note.type = 'text';
  note.maxLength = FLAG_NOTE_MAX;
  note.placeholder = 'Add a note (optional)';
  note.setAttribute('aria-label', 'Note about this flag');
  note.addEventListener('input', () => dispatch({ type: 'draft', text: note.value }));
  ringOnFocus(note);
  const saveNote = makeButton('save-note', 'Save note', () => dispatch({ type: 'save-note' }));
  const review = make('a', 'review', { display: 'none', color: COLOURS.accent, cursor: 'pointer' });
  review.textContent = 'Review';
  review.target = '_blank';
  review.rel = 'noopener noreferrer';
  review.title = 'Open this flag on the review page, in a new tab.';
  ringOnFocus(review);
  const cancel = makeButton('cancel', '✕', () => dispatch({ type: 'cancel' }));

  element.append(flag, at, missed, badCut, status, retry, note, saveNote, review, cancel);

  /** YouTube's own click handling must not see these: it would take over the link. */
  element.addEventListener('click', (/** @type {Event} */ event) => event.stopPropagation());
  element.addEventListener('keydown', onKey);

  /** @param {KeyboardEvent} event */
  function onKey(event) {
    if (destroyed || event.isComposing) return;
    if (event.key === 'Enter' && event.target === note) {
      event.preventDefault();
      dispatch({ type: 'save-note' });
    }
    if (event.key === 'Escape' && (state.phase === 'choosing' || state.phase === 'saved')) {
      event.preventDefault();
      dispatch({ type: state.phase === 'choosing' ? 'cancel' : 'close' });
      flag.focus?.();
    }
  }

  /** The button just pressed may be gone: the focus goes to what comes next. @param {any} pressed */
  function keepFocus(pressed) {
    if (pressed.style.getPropertyValue?.('display') !== 'none') return;
    (state.phase === 'choosing' ? missed : flag).focus?.();
  }

  /** @param {any} event */
  function dispatch(event) {
    if (destroyed) return;
    const step = reduceFlag(state, event);
    const changed = step.state !== state;
    state = step.state;
    if (changed) draw();
    for (const effect of step.effects) carryOut(effect);
  }

  /** @param {import('./flag-model.js').Effect} effect */
  function carryOut(effect) {
    if (effect.type === 'send') {
      const { key, message } = effect.task;
      send(message).then(
        (result) => dispatch({ type: 'reply', key, result }),
        () => dispatch({ type: 'reply', key, result: null }),
      );
      return;
    }
    const timer = setTimeout(() => {
      timers.delete(timer);
      // Off means the service is left alone; the flag waits for the switch.
      dispatch({ type: 'due', key: effect.key, quiet: off });
    }, effect.ms);
    timers.add(timer);
  }

  /** @param {any} part @param {boolean} on @param {string} [display] */
  function show(part, on, display = 'inline-block') {
    part.style.setProperty('display', on ? display : 'none', 'important');
  }

  function draw() {
    const view = flagView(state);
    // With more than the button it takes what is left of the line, so that a longer word does not push it to the next.
    styleOf(element, { flex: view.choices || view.status !== '' ? '1 1 260px' : '0 1 auto' });
    show(flag, view.flag);
    show(at, view.choices);
    show(missed, view.choices);
    show(badCut, view.choices);
    show(retry, view.retry);
    show(note, view.note);
    show(saveNote, view.note);
    show(review, view.flagId !== null);
    show(cancel, view.choices || view.retry);
    if (at.textContent !== view.at) at.textContent = view.at;
    if (status.textContent !== view.status) status.textContent = view.status;
    // Empty, it is still a member of the row: take back the gap it adds.
    styleOf(status, { color: view.problem ? COLOURS.error : COLOURS.text, 'margin-inline-start': view.status === '' ? '-8px' : '0' });
    // Only when it differs: writing the value moves the caret.
    if (note.value !== view.draft) note.value = view.draft;
    // Not `disabled`, which would drop the focus the moment it is pressed.
    saveNote.setAttribute('aria-disabled', String(!view.canSaveNote));
    styleOf(saveNote, { opacity: view.canSaveNote ? '1' : '0.5' });
    const drop = view.retry ? 'Do not save this flag' : 'Cancel';
    cancel.setAttribute('aria-label', drop);
    cancel.title = drop;
    if (view.flagId !== null) review.href = `${serverUrl()}/review#${view.flagId}`;
  }

  function drawEnabled() {
    flag.disabled = !shown.enabled;
    flag.title = shown.enabled ? FLAG_TITLE : DURING_AD;
    styleOf(flag, { opacity: shown.enabled ? '1' : '0.5', cursor: shown.enabled ? 'pointer' : 'default' });
  }
  draw();
  drawEnabled();

  return {
    /** What goes into the row. */
    element,

    /**
     * The page as it is now; called on every sync.
     *
     * @param {{ page: number | null, on: boolean, ad: boolean }} now  `page`: the watching period, null when no video is
     *   watched; `on`: the switch.
     */
    update({ page, on, ad }) {
      if (destroyed) return;
      off = !on;
      const next = { visible: on && page !== null, enabled: on && page !== null && !ad };
      if (next.visible !== shown.visible) show(element, next.visible, 'inline-flex');
      const redraw = next.enabled !== shown.enabled;
      shown = next;
      if (redraw) drawEnabled();
      if (page !== state.page) dispatch({ type: 'page', page });
    },

    destroy() {
      destroyed = true;
      for (const timer of timers) clearTimeout(timer);
      timers.clear();
      element.remove();
    },
  };
}
