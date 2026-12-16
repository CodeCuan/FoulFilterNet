// What Doorman's state means to the extension (D04). Pure apart from the
// storage area createLauncherStore is handed.
//
// The service worker is the only part that talks to Doorman (doorman.js). It
// keeps what Doorman last said as a *snapshot* in chrome.storage.local under
// LAUNCHER_KEY, so the content scripts (to hold the video while the service
// starts) and the popup (its status lines) follow it through
// storage.onChanged, as they follow the settings, without asking anyone.
//
// Decided:
// - Starting means Doorman is reachable, wants the service on, and the
//   container is starting, or running but not yet answering `/health`. A
//   container that is stopped though on is desired has crashed: that is not
//   starting, or the video would wait for ever; it is a note in the popup,
//   and the content script's own heartbeats meet the usual failure overlay.
// - Doorman's `desired: off` switches the extension off only when the
//   container is stopped: an idle stop, or Off on Doorman's own page. A
//   container running with desired off was started by hand and is left to
//   whoever started it; `missing` and `error` are someone not using the
//   container at all (or Docker in trouble), which is a note, not a reason to
//   switch the extension off.
// - Doorman's `desired: on` while the extension is off is adopted only when
//   the browser starts (the two were in step when it closed, unless Doorman
//   was switched from its own page meanwhile). Otherwise the extension's off
//   stands until a person moves a switch: it may be off because the user
//   just said so and `POST /off` failed. The popup says the service is still
//   running, and Doorman's idle stop takes it down within the hour.
// - Unreachable Doorman (not installed, not running) changes nothing: the
//   switch works as it did before D04, and the popup has a one-line note.

/**
 * @typedef {import('./doorman.js').DoormanResult} DoormanResult
 * @typedef {import('./doorman.js').Desired} Desired
 * @typedef {import('./doorman.js').ContainerState} ContainerState
 * @typedef {import('./settings.js').Settings} Settings
 *
 * @typedef {object} LauncherSnapshot  What Doorman last said, as the worker stores it.
 * @property {boolean} reachable  Doorman answered with its state.
 * @property {Desired | null} desired  Null when unreachable.
 * @property {ContainerState | null} container  Null when unreachable.
 * @property {boolean} ready
 * @property {string | null} detail  Doorman's sentence.
 * @property {string | null} idleStopAt
 * @property {string | null} error  Why Doorman could not be read, when unreachable.
 * @property {number} at  When it was read (ms since the epoch).
 *
 * @typedef {{ status: string | null, launcher: string | null, note: string | null }} LauncherLines
 */

/** The chrome.storage.local key of the snapshot. Local, not sync: it describes this machine. */
export const LAUNCHER_KEY = 'launcher';

/** The worker gives up polling a start after this long; the content script's nudges restart it. */
export const START_POLL_LIMIT_MS = 180_000;

/**
 * The snapshot of one answer.
 *
 * @param {DoormanResult} result
 * @param {number} at
 * @returns {Readonly<LauncherSnapshot>}
 */
export function snapshotOf(result, at) {
  if (result.ok) {
    const s = result.state;
    return Object.freeze({
      reachable: true,
      desired: s.desired,
      container: s.container,
      ready: s.ready,
      detail: s.detail,
      idleStopAt: s.idleStopAt,
      error: null,
      at,
    });
  }
  return Object.freeze({
    reachable: false,
    desired: null,
    container: null,
    ready: false,
    detail: null,
    idleStopAt: null,
    error: result.error.detail,
    at,
  });
}

/**
 * @param {LauncherSnapshot | null | undefined} snapshot
 * @returns {boolean}
 */
export function isStarting(snapshot) {
  if (!snapshot || !snapshot.reachable || snapshot.desired !== 'on' || snapshot.ready) return false;
  return snapshot.container === 'starting' || snapshot.container === 'running';
}

/**
 * Whether the content script should wait for the service to start, rather
 * than heartbeat and meet a refused connection.
 *
 * @param {Pick<Settings, 'enabled' | 'launcherEnabled'> | null | undefined} settings
 * @param {LauncherSnapshot | null | undefined} snapshot
 */
export function launcherHolds(settings, snapshot) {
  return !!settings && settings.enabled && settings.launcherEnabled && isStarting(snapshot);
}

/**
 * What the extension's switch should become after reading Doorman, or null
 * to leave it (see "Decided").
 *
 * @param {{ snapshot: LauncherSnapshot | null | undefined, enabled: boolean, startup: boolean }} facts
 * @returns {boolean | null}
 */
export function adoption({ snapshot, enabled, startup }) {
  if (!snapshot || !snapshot.reachable) return null;
  if (enabled && snapshot.desired === 'off' && snapshot.container === 'stopped') return false;
  if (!enabled && startup && snapshot.desired === 'on') return true;
  return null;
}

/**
 * The snapshot to show at once when the user switches on, before `POST /on`
 * answers (about 1 s): the content script then waits calmly instead of
 * heartbeating a service that is not up. Only when Doorman was reachable and
 * had a container last time, so a set-up without Doorman never waits; and
 * not when the service is already up.
 *
 * @param {LauncherSnapshot | null | undefined} last
 * @param {number} at
 * @returns {Readonly<LauncherSnapshot> | null}
 */
export function optimisticStart(last, at) {
  if (!last || !last.reachable || last.container === 'missing' || last.container === 'error') return null;
  if (last.ready) return null;
  return Object.freeze({ ...last, desired: 'on', container: 'starting', ready: false, detail: null, idleStopAt: null, at });
}

/**
 * Milliseconds to the next `/state` poll while starting: every second for the
 * cold start the model usually needs (10-20 s), then backing off.
 *
 * @param {number} attempt  0 for the first poll.
 */
export function pollDelay(attempt) {
  if (attempt < 20) return 1000;
  if (attempt < 40) return 2000;
  return 5000;
}

/** @param {Date} date */
function localTime(date) {
  return `${String(date.getHours()).padStart(2, '0')}:${String(date.getMinutes()).padStart(2, '0')}`;
}

/** @type {Readonly<LauncherLines>} */
const NOTHING = Object.freeze({ status: null, launcher: null, note: null });

/**
 * The popup's lines about Doorman: `status` replaces the usual status line
 * (only while starting), `launcher` says the service is ready and when the
 * idle stop is due, `note` is one line about a problem.
 *
 * @param {object} facts
 * @param {boolean} facts.enabled
 * @param {boolean} facts.launcherEnabled
 * @param {LauncherSnapshot | null | undefined} facts.snapshot
 * @param {(date: Date) => string} [facts.formatTime]  Local HH:MM by default.
 * @returns {LauncherLines}
 */
export function launcherLines({ enabled, launcherEnabled, snapshot, formatTime = localTime }) {
  if (!launcherEnabled || !snapshot) return NOTHING;
  if (!snapshot.reachable) {
    const why = (snapshot.error ?? 'Doorman is not reachable.').replace(/\.$/, '');
    const said = /^Doorman /.test(why) ? why : `Doorman is not reachable: ${why}`;
    return { ...NOTHING, note: `${said}. The switch talks to FoulFilterNet directly.` };
  }
  const detail = snapshot.detail?.replace(/\s+/g, ' ').trim() || null;
  if (snapshot.container === 'missing') {
    return { ...NOTHING, note: `Doorman: ${detail ?? 'FoulFilterNet’s container does not exist yet.'}` };
  }
  if (snapshot.container === 'error') {
    return { ...NOTHING, note: `Doorman: ${detail ?? 'Docker reported a problem.'}` };
  }
  if (!enabled) {
    if (snapshot.container !== 'running' && snapshot.container !== 'starting') return NOTHING;
    return { ...NOTHING, note: `FoulFilterNet is still running${detail ? ` (${detail.replace(/\.$/, '')})` : ''}; Doorman stops it after an hour idle.` };
  }
  if (isStarting(snapshot)) return { ...NOTHING, status: 'Starting FoulFilter…' };
  if (snapshot.ready) {
    const idle = snapshot.idleStopAt ? ` Will stop after 1 h idle at ${formatTime(new Date(snapshot.idleStopAt))}.` : '';
    return { ...NOTHING, launcher: `FoulFilterNet is ready.${idle}`, note: detail ? `Doorman: ${detail}` : null };
  }
  return { ...NOTHING, note: `Doorman: ${detail ?? 'FoulFilterNet is not running.'}` };
}

/**
 * @param {unknown} raw
 * @returns {LauncherSnapshot | null}
 */
function readSnapshot(raw) {
  if (typeof raw !== 'object' || raw === null || typeof (/** @type {any} */ (raw).reachable) !== 'boolean') return null;
  return /** @type {LauncherSnapshot} */ (raw);
}

/**
 * The snapshot in chrome.storage.local.
 *
 * @param {{ area: { get(key: string): Promise<Record<string, unknown>>, set?(items: Record<string, unknown>): Promise<void> },
 *   onChanged?: { addListener(l: Function): void, removeListener(l: Function): void }, areaName?: string }} dependencies
 */
export function createLauncherStore({ area, onChanged, areaName = 'local' }) {
  return {
    /** @returns {Promise<LauncherSnapshot | null>} Never rejects. */
    async load() {
      try {
        return readSnapshot((await area.get(LAUNCHER_KEY))?.[LAUNCHER_KEY]);
      } catch {
        return null;
      }
    },

    /** @param {LauncherSnapshot} snapshot */
    async save(snapshot) {
      await area.set?.({ [LAUNCHER_KEY]: { ...snapshot } });
    },

    /**
     * @param {(snapshot: LauncherSnapshot | null) => void} listener
     * @returns {() => void}
     */
    subscribe(listener) {
      if (!onChanged) return () => {};
      /** @param {Record<string, { newValue?: unknown }>} changes @param {string} name */
      const handler = (changes, name) => {
        if (name !== areaName || !changes || !(LAUNCHER_KEY in changes)) return;
        listener(readSnapshot(changes[LAUNCHER_KEY]?.newValue));
      };
      onChanged.addListener(handler);
      return () => onChanged.removeListener(handler);
    },
  };
}

