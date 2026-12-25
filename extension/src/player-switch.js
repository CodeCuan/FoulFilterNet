// The on/off switch under the YouTube player (D01): a small "FoulFilter  On"
// pill on a row of its own, at the left, just above the video's title. Adapter over an injected
// document; what it shows comes from session.js (`derived.toggle`) and
// toggle.js (`switchView`), and a click only reports the wanted state.
//
// - It lives first in `ytd-watch-flexy #below`, the column under the player
//   (in theatre mode too), above the title. YouTube reuses that element
//   across navigations, so it normally stays put; `render` runs on every
//   sync and puts it back if YouTube's re-rendering took it out, or moves it
//   if the container was replaced. Rejected: a slot inside YouTube's own
//   button row (`#top-level-buttons-computed`), which YouTube rebuilds per
//   video and which moves between layouts.
// - It is in the normal flow, a row of its own (D06). D01 had it absolute at
//   the top right of `#below`, sharing the title's row with end padding on the
//   title; in a wide window YouTube's metadata laid out over it (the view
//   count sat on the switch), and nothing absolute follows YouTube's reflows.
//   In the flow, YouTube's layout carries it at every width; the cost is one
//   short row pushing the rest down, which the user accepted.
// - An extension reload leaves the old content script's switch in the page
//   with a dead context, so a host with our id that is not ours is removed
//   rather than shown beside the new one.
// - As the overlay: a closed shadow root, styles through the CSSOM with
//   `important` (a page CSP can refuse a <style> element). Colours are
//   YouTube's own (row-style.js).
// - The click is stopped from reaching YouTube.
// - So are the keys, for the whole row (F04). The closed root hides the note
//   box from YouTube, so `m` typed there would mute the video. Tried on
//   youtube.com on 2026-12-25: YouTube acts on them as they bubble (an event let
//   past the host muted, one stopped at it did not, nor was it prevented), so
//   stopping them at the host is enough and leaves Tab, Enter and typing alone.
// - `trailing` (the Flag button, F04) comes last, inside the same row, which
//   wraps where it is narrow. Taking a focused element out of the page drops
//   its focus, so the row remembers it, and is told at once when YouTube
//   removes it (`onRemoved`), before the next key could go to the player.
// - A dot after it shows `toggle.status` (D07): green filtering, amber
//   catching up after "Play now", blue preparing, red a problem, grey
//   otherwise. It pulses through the Web Animations API, which, unlike a
//   @keyframes rule, needs no stylesheet a page CSP could refuse.
// - A small pill after the dot counts the Hits censored in this video (D08,
//   `toggle.count`, worded by toggle.js's `countView`), hidden while there is
//   no count. Its aria-live is off: a polite live region would announce every
//   new Hit the filter finds ahead of the playhead, which is noise, and
//   could give away what is coming.

import { COLOURS, FONT, ringOnFocus, styleOf } from './row-style.js';
import { countView, statusView, switchView } from './toggle.js';

/**
 * @typedef {{ visible: boolean, enabled: boolean, status?: string, count?: { found: number, played: number, complete: boolean } | null }} SwitchModel
 */

/** The column under the player on a watch page. */
export const BELOW_SELECTOR = 'ytd-watch-flexy #below';

/** The host element's id, for finding (and de-duplicating) it in the page. */
export const SWITCH_HOST_ID = 'foulfilter-switch';

const TRACK_ON = COLOURS.accent;
const TRACK_OFF = COLOURS.outline;

/**
 * @param {object} options
 * @param {Document} options.document
 * @param {(enabled: boolean) => void} options.onToggle  The user asked for this state.
 * @param {HTMLElement} [options.trailing]  Shown after the count.
 * @param {() => void} [options.onRemoved]  The page took the row out: render it again.
 * @param {typeof MutationObserver} [options.MutationObserver]  Needed for `onRemoved`.
 */
export function createPlayerSwitch({ document, onToggle, trailing, onRemoved, MutationObserver }) {
  const host = document.createElement('div');
  host.id = SWITCH_HOST_ID;
  styleOf(host, {
    display: 'none',
    position: 'static',
    'justify-content': 'flex-start',
    'flex-wrap': 'wrap',
    'align-items': 'center',
    margin: '0',
    'margin-bottom': '4px',
  });

  const root = host.attachShadow({ mode: 'closed' });

  const button = document.createElement('button');
  button.type = 'button';
  button.setAttribute('role', 'switch');
  styleOf(button, {
    all: 'initial',
    display: 'inline-flex',
    'align-items': 'center',
    gap: '8px',
    padding: '4px 10px',
    'border-radius': '16px',
    background: 'transparent',
    color: COLOURS.muted,
    'font-family': FONT,
    'font-size': '12px',
    'line-height': '18px',
    cursor: 'pointer',
    'user-select': 'none',
  });

  const label = document.createElement('span');
  const state = document.createElement('span');
  styleOf(state, { 'min-width': '22px', color: COLOURS.text, 'font-weight': '500' });

  const track = document.createElement('span');
  styleOf(track, {
    position: 'relative',
    display: 'inline-block',
    width: '28px',
    height: '14px',
    'border-radius': '7px',
    background: TRACK_OFF,
    transition: 'background 0.15s',
  });
  const knob = document.createElement('span');
  styleOf(knob, {
    position: 'absolute',
    top: '1px',
    left: '1px',
    width: '12px',
    height: '12px',
    'border-radius': '50%',
    background: '#fff',
    'box-shadow': '0 1px 2px rgba(0, 0, 0, 0.4)',
    transition: 'left 0.15s',
  });
  track.append(knob);
  button.append(label, track, state);

  const dot = document.createElement('span');
  dot.setAttribute('data-part', 'status');
  styleOf(dot, {
    display: 'inline-block',
    width: '8px',
    height: '8px',
    'border-radius': '50%',
    'margin-inline-start': '2px',
    background: statusView('idle').color,
  });

  const count = document.createElement('span');
  count.setAttribute('data-part', 'count');
  count.setAttribute('role', 'status');
  count.setAttribute('aria-live', 'off');
  styleOf(count, {
    display: 'none',
    'min-width': '10px',
    padding: '0 6px',
    'margin-inline-start': '6px',
    'border-radius': '9px',
    background: COLOURS.outline,
    color: COLOURS.muted,
    'font-family': FONT,
    'font-size': '11px',
    'line-height': '16px',
    'font-variant-numeric': 'tabular-nums',
    'text-align': 'center',
    cursor: 'default',
    'user-select': 'none',
  });
  root.append(button, dot, count, ...(trailing ? [trailing] : []));
  ringOnFocus(button);

  for (const type of ['keydown', 'keypress', 'keyup']) host.addEventListener(type, (event) => event.stopPropagation());

  /** What has the focus, or had it when the page took or moved the row. @type {any} */
  let focused = null;
  host.addEventListener('focusin', () => {
    focused = root.activeElement;
  });
  // Only the user forgets it: by going to another element, or by pressing the
  // mouse elsewhere. The focus also ends when the page moves the row, or
  // anything around it, and then nothing takes it.
  host.addEventListener('focusout', (event) => {
    if (/** @type {FocusEvent} */ (event).relatedTarget) focused = null;
  });
  /** @param {Event} event */
  const pressedElsewhere = (event) => {
    if (event.target !== host) focused = null;
  };
  document.addEventListener?.('pointerdown', pressedElsewhere, true);

  /** After a move, unless something else has taken the focus since, or it was on a part now hidden. */
  function giveFocusBack() {
    if (focused === null || root.activeElement || !host.isConnected) return;
    if (focused.getClientRects?.().length === 0) focused = null;
    else if (!document.activeElement || document.activeElement === document.body) focused.focus({ preventScroll: true });
  }

  const removal =
    onRemoved && MutationObserver
      ? new MutationObserver(() => {
          if (destroyed) return;
          if (!host.isConnected) onRemoved();
          else giveFocusBack();
        })
      : null;

  /** @param {Element} container */
  function putInto(container) {
    container.prepend(host);
    removal?.disconnect();
    removal?.observe(container, { childList: true });
  }

  /** What the pill shows, as text and title; empty while hidden. */
  let shownCount = '';

  /** @param {SwitchModel['count']} model */
  function showCount(model) {
    const view = model ? countView(model) : null;
    const key = view ? `${view.text}|${view.title}` : '';
    if (key === shownCount) return;
    count.style.setProperty('display', view ? 'inline-block' : 'none', 'important');
    count.textContent = view?.text ?? '';
    count.title = view?.title ?? '';
    if (view) count.setAttribute('aria-label', view.label);
    shownCount = key;
  }

  /** @type {string | null} */
  let shownStatus = null;
  /** @type {{ cancel(): void } | null} */
  let pulse = null;

  /** @param {string | undefined} status */
  function showStatus(status) {
    const key = status ?? 'idle';
    if (key === shownStatus) return;
    shownStatus = key;
    const view = statusView(key);
    dot.style.setProperty('background', view.color, 'important');
    dot.title = view.title;
    button.title = `${switchView(enabled).title} ${view.title}`;
    pulse?.cancel();
    pulse = null;
    if (view.pulse && typeof dot.animate === 'function') {
      pulse = dot.animate([{ opacity: 1 }, { opacity: 0.35 }, { opacity: 1 }], { duration: 1400, iterations: Infinity });
    }
  }

  let enabled = true;
  let shownDisplay = 'none';
  let destroyed = false;
  /** @param {Event} event */
  function onClick(event) {
    event.stopPropagation();
    event.preventDefault();
    if (!destroyed) onToggle(!enabled);
  }
  button.addEventListener('click', onClick);

  /** @param {boolean} on */
  function show(on) {
    enabled = on;
    const view = switchView(on);
    label.textContent = view.label;
    state.textContent = view.state;
    button.title = view.title;
    button.setAttribute('aria-checked', String(view.checked));
    button.setAttribute('aria-label', `${view.label} ${view.state}`);
    track.style.setProperty('background', on ? TRACK_ON : TRACK_OFF, 'important');
    knob.style.setProperty('left', on ? '15px' : '1px', 'important');
    shownStatus = null;
  }
  show(true);

  return {
    /** The host element (for tests and debugging). */
    host,

    /**
     * Show the switch in `container`, or take it out.
     *
     * @param {SwitchModel} model
     * @param {Element | null} container  `#below`; null takes the switch out of the page.
     */
    render(model, container) {
      if (destroyed) return;
      if (container == null) {
        host.remove();
        return;
      }
      const stale = document.getElementById?.(SWITCH_HOST_ID);
      if (stale && stale !== host) stale.remove();
      if (host.parentNode !== container) putInto(container);
      giveFocusBack();
      // render runs on every timeupdate: touch the styles only on a change.
      const on = model?.enabled !== false;
      if (on !== enabled) show(on);
      showStatus(model?.status);
      showCount(model?.count);
      const display = model?.visible ? 'flex' : 'none';
      if (display !== shownDisplay) {
        shownDisplay = display;
        host.style.setProperty('display', display, 'important');
      }
    },

    /** Take the switch out of the page for good. Idempotent. */
    destroy() {
      if (destroyed) return;
      destroyed = true;
      button.removeEventListener('click', onClick);
      pulse?.cancel();
      removal?.disconnect();
      document.removeEventListener?.('pointerdown', pressedElsewhere, true);
      host.remove();
    },
  };
}
