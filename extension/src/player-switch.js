// The on/off switch under the YouTube player (D01): a small "FoulFilter  On"
// pill at the right of the video's title row. Adapter over an injected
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
// - It shares the title's row rather than taking one of its own: a row of its
//   own pushed everything under the player down. `#below` is already
//   `position: relative`, so the host is absolute at its top right, 28 px
//   tall (one line of the h1, measured), and the title is given end padding
//   as wide as the switch so a long title wraps before it, not under it. The
//   padding is taken back whenever the switch is hidden or leaves.
// - An extension reload leaves the old content script's switch in the page
//   with a dead context, so a host with our id that is not ours is removed
//   rather than shown beside the new one.
// - As the overlay: a closed shadow root, styles through the CSSOM with
//   `important` (a page CSP can refuse a <style> element). Colours are
//   YouTube's own `--yt-spec-*` custom properties, which inherit through the
//   shadow boundary and switch with its light and dark themes; the fallbacks
//   are the light theme's values.
// - The click is stopped from reaching YouTube.

import { switchView } from './toggle.js';

/**
 * @typedef {{ visible: boolean, enabled: boolean }} SwitchModel
 *
 * @typedef {object} StyledElement
 * @property {{ setProperty(name: string, value: string, priority?: string): void }} style
 */

/** The column under the player on a watch page. */
export const BELOW_SELECTOR = 'ytd-watch-flexy #below';

/** The title row on a watch page, inside `#below`. */
export const TITLE_SELECTOR = 'ytd-watch-metadata #title';

/** Title padding when the switch has no layout to measure (it is hidden, or a test). */
const FALLBACK_RESERVE_PX = 150;
const RESERVE_GAP_PX = 12;

/** The host element's id, for finding (and de-duplicating) it in the page. */
export const SWITCH_HOST_ID = 'foulfilter-switch';

/**
 * @param {StyledElement} element
 * @param {Record<string, string>} properties
 */
function styleOf(element, properties) {
  for (const [name, value] of Object.entries(properties)) {
    element.style.setProperty(name, value, 'important');
  }
}

const TRACK_ON = 'var(--yt-spec-call-to-action, #065fd4)';
const TRACK_OFF = 'var(--yt-spec-10-percent-layer, rgba(0, 0, 0, 0.1))';

/**
 * @param {object} options
 * @param {Document} options.document
 * @param {(enabled: boolean) => void} options.onToggle  The user asked for this state.
 */
export function createPlayerSwitch({ document, onToggle }) {
  const host = document.createElement('div');
  host.id = SWITCH_HOST_ID;
  styleOf(host, {
    display: 'none',
    position: 'absolute',
    top: '0',
    right: '0',
    height: '28px',
    'align-items': 'center',
    'z-index': '1',
    margin: '0',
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
    color: 'var(--yt-spec-text-secondary, #606060)',
    'font-family': 'Roboto, Arial, sans-serif',
    'font-size': '12px',
    'line-height': '18px',
    cursor: 'pointer',
    'user-select': 'none',
  });

  const label = document.createElement('span');
  const state = document.createElement('span');
  styleOf(state, { 'min-width': '22px', color: 'var(--yt-spec-text-primary, #0f0f0f)', 'font-weight': '500' });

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
    background: 'var(--yt-spec-static-brand-white, #fff)',
    'box-shadow': '0 1px 2px rgba(0, 0, 0, 0.4)',
    transition: 'left 0.15s',
  });
  track.append(knob);
  button.append(label, track, state);
  root.append(button);

  let enabled = true;
  let shownDisplay = 'none';
  let destroyed = false;
  /** @type {any} The title we padded, and by how much. */
  let padded = null;
  let reserve = '';

  /** @param {any} title  The title to keep clear of the switch; null for none. */
  function clearTitle(title) {
    if (padded && padded !== title) {
      padded.style.removeProperty?.('padding-inline-end');
      padded = null;
      reserve = '';
    }
    if (!title) return;
    const width = host.offsetWidth > 0 ? host.offsetWidth : FALLBACK_RESERVE_PX;
    const wanted = `${width + RESERVE_GAP_PX}px`;
    if (padded === title && reserve === wanted) return;
    title.style.setProperty('padding-inline-end', wanted, 'important');
    padded = title;
    reserve = wanted;
  }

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
        clearTitle(null);
        host.remove();
        return;
      }
      const stale = document.getElementById?.(SWITCH_HOST_ID);
      if (stale && stale !== host) stale.remove();
      if (host.parentNode !== container) container.prepend(host);
      // render runs on every timeupdate: touch the styles only on a change.
      const on = model?.enabled !== false;
      if (on !== enabled) show(on);
      const display = model?.visible ? 'flex' : 'none';
      if (display !== shownDisplay) {
        shownDisplay = display;
        host.style.setProperty('display', display, 'important');
      }
      clearTitle(display === 'flex' ? (container.querySelector?.(TITLE_SELECTOR) ?? null) : null);
    },

    /** Take the switch out of the page for good. Idempotent. */
    destroy() {
      if (destroyed) return;
      destroyed = true;
      button.removeEventListener('click', onClick);
      clearTitle(null);
      host.remove();
    },
  };
}
