// The on/off switch (D01): the one place that knows what the switch means.
//
// Two switches move it, the toolbar popup and the one under the YouTube
// player, and both write `settings.enabled` through createToggle, so
// chrome.storage is the single truth and onChanged keeps them in step. The
// content script reacts to the setting itself (session.js: off is no
// heartbeats, no overlay, no hold, sound open). The service worker reacts in
// applyToggle, which hands the move to D04's launcher (launcher-control.js:
// `POST /on`, `POST /off` to Doorman): the worker sees every change whichever
// switch made it, and only the worker may fetch, because a content script's
// requests carry youtube.com's origin.
//
// Pure apart from what it is handed.

/**
 * @typedef {import('./settings.js').SettingsStore} SettingsStore
 * @typedef {import('./relay.js').ActionLike} ActionLike
 * @typedef {{ text: string, color: string, title: string }} Badge
 */

/** The badge colour for off; session.js's `BADGE_COLORS.off` is the same grey. */
export const OFF_COLOR = '#5f6368';

/** What the toolbar button says on a tab before any content script sets its own. */
const NAME = 'FoulFilter';

/** The toolbar title while off; session.js gives a YouTube tab the same. */
export const OFF_TITLE = 'FoulFilter is off. Turn it on with its switch under the video or on this button.';

/**
 * The badge for every tab that has not set its own. YouTube tabs set theirs
 * (session.js's badge, which is OFF too when off); this covers the rest, so
 * the toolbar says OFF wherever the user looks.
 *
 * @param {boolean} enabled
 * @returns {Badge}
 */
export function globalBadge(enabled) {
  return enabled ? { text: '', color: OFF_COLOR, title: NAME } : { text: 'OFF', color: OFF_COLOR, title: OFF_TITLE };
}

/**
 * What a switch shows.
 *
 * @param {boolean} enabled
 * @returns {{ checked: boolean, label: string, state: 'On' | 'Off', title: string }}
 */
export function switchView(enabled) {
  return enabled
    ? { checked: true, label: NAME, state: 'On', title: 'FoulFilter is filtering. Click to turn it off.' }
    : { checked: false, label: NAME, state: 'Off', title: 'FoulFilter is off. Click to turn it on.' };
}

/**
 * The dot beside the under-player switch (D07), by session.js's
 * `toggle.status`. The colours are session.js's badge colours, so the dot and
 * the toolbar badge agree; they are spelled out here because session.js
 * imports this module.
 */
const STATUS_VIEWS = Object.freeze({
  off: { color: OFF_COLOR, pulse: false, title: 'Off: this video plays unfiltered.' },
  idle: { color: '#5f6368', pulse: false, title: 'Nothing to filter right now.' },
  preparing: { color: '#1a73e8', pulse: true, title: 'Preparing: the video plays when enough has been heard.' },
  problem: { color: '#d93025', pulse: false, title: 'Something is wrong: the panel over the video says what.' },
  filtering: { color: '#188038', pulse: false, title: 'Filtering: this part has been heard and swearing is censored.' },
  'catching-up': {
    color: '#e37400',
    pulse: true,
    title: 'Catching up: this part plays unfiltered until it has been heard. Swearing already heard is still censored.',
  },
});

/**
 * @param {string | undefined} status
 * @returns {{ color: string, pulse: boolean, title: string }}
 */
export function statusView(status) {
  return Object.hasOwn(STATUS_VIEWS, status ?? '') ? STATUS_VIEWS[/** @type {keyof STATUS_VIEWS} */ (status)] : STATUS_VIEWS.idle;
}

/** Past this the pill would outgrow the dot it sits beside. */
const COUNT_CAP = 999;

/**
 * The swear count beside the dot (D08), from session.js's `toggle.count`.
 * One per Hit: the server pads and merges before it serves them, so a Hit is
 * one bleep or mute, which is what a viewer hears and would count. The pill
 * shows only the number found; how many have played is in the tooltip,
 * because "3/12" under a video reads as a page count or a rating.
 *
 * @param {{ found: number, played: number, complete: boolean }} count
 * @returns {{ text: string, title: string, label: string }}
 */
export function countView({ found, played, complete }) {
  const text = found > COUNT_CAP ? `${COUNT_CAP}+` : String(found);
  const swears = `${found} swear${found === 1 ? '' : 's'}`;
  let title;
  if (found === 0) {
    title = complete ? 'FoulFilter heard no swearing in this video.' : 'FoulFilter: no swearing found so far; it is still listening ahead.';
  } else {
    const what = complete ? `${swears} in this video` : `${swears} found so far (more may come as it listens ahead)`;
    title = `FoulFilter censors ${what}, ${played} already censored.`;
  }
  return { text, title, label: title };
}

/**
 * The popup's one line under the switch. When on, the active tab's toolbar
 * title is the best account of what is happening there (each YouTube tab
 * keeps it current); when off it is not consulted, since the tab may not have
 * caught up with the switch yet.
 *
 * @param {{ enabled: boolean, tabTitle: string | null | undefined }} facts
 * @returns {string}
 */
export function popupStatus({ enabled, tabTitle }) {
  if (!enabled) return 'Off: videos play unfiltered and FoulFilter does not contact FoulFilterNet.';
  const title = typeof tabTitle === 'string' ? tabTitle.replace(/\s+/g, ' ').trim() : '';
  if (title === '' || title === NAME || title === OFF_TITLE) return 'On: open a YouTube video to filter it.';
  return title;
}

/**
 * Read and move the switch through the settings store.
 *
 * @param {{ store: SettingsStore }} dependencies
 */
export function createToggle({ store }) {
  return {
    /** @returns {Promise<boolean>} */
    async load() {
      return (await store.load()).enabled;
    },

    /**
     * @param {unknown} enabled
     * @returns {Promise<boolean>}  What is stored afterwards.
     */
    async set(enabled) {
      if (typeof enabled !== 'boolean') return (await store.load()).enabled;
      const result = await store.save({ enabled });
      return result.settings.enabled;
    },

    /**
     * Only moves of the switch, not changes to other settings.
     *
     * @param {(enabled: boolean) => void} listener
     * @returns {() => void}  Unsubscribe.
     */
    subscribe(listener) {
      return store.subscribe((next, previous) => {
        if (next.enabled !== previous.enabled) listener(next.enabled);
      });
    },
  };
}

/**
 * What the service worker does when the switch moves: the global badge, and
 * (D04) the launcher, which switches the service on or off through Doorman.
 * Never rejects; a toolbar that refuses changes nothing else, and an
 * unreachable Doorman leaves the switch working as before.
 *
 * The worker also calls this with the stored state at startup, without a
 * launcher: reading the switch is not moving it, so nothing is sent to
 * Doorman then (the worker reads Doorman's state instead).
 *
 * @param {{ enabled: boolean, action: ActionLike | undefined, launcher?: { switched(enabled: boolean): Promise<unknown> } }} options
 */
export async function applyToggle({ enabled, action, launcher }) {
  const badge = globalBadge(enabled);
  await Promise.all([
    ...(action
      ? [
          Promise.resolve()
            .then(() => action.setBadgeText(/** @type {any} */ ({ text: badge.text })))
            .catch(() => {}),
          Promise.resolve()
            .then(() => action.setBadgeBackgroundColor(/** @type {any} */ ({ color: badge.color })))
            .catch(() => {}),
          Promise.resolve()
            .then(() => action.setTitle(/** @type {any} */ ({ title: badge.title })))
            .catch(() => {}),
        ]
      : []),
    Promise.resolve()
      .then(() => launcher?.switched(enabled))
      .catch(() => {}),
  ]);
}
