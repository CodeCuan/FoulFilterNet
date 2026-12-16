// What the service worker does with Doorman (D04): switch the service on and
// off when a person moves a switch, follow a start until the service is
// ready, and bring Doorman's own changes (an idle stop, its own page) into
// the switch. Pure apart from what it is handed; background.js hands it
// chrome.*, and launcher.js holds the decisions.
//
// Decided:
// - A person's move and Doorman's truth both arrive as a change of
//   `settings.enabled` (chrome.storage is the switch's one truth, D01). An
//   adopted change is marked (`echo`) just before it is written, and the
//   worker's storage listener, which calls `switched`, consumes the mark and
//   calls nothing: otherwise adopting an idle stop's Off would `POST /off`
//   (harmless but pointless), and adopting On at startup would `POST /on`.
//   The mark lives in memory: the write and its onChanged land in the same
//   worker within milliseconds, and if the worker were stopped in between
//   the cost is one idempotent call. It expires after ECHO_MS, so a lost
//   change event cannot swallow a later move of the user's.
// - A person's move outranks a read already in flight (`epoch`): a `/state`
//   answer from before the move is dropped, so an alarm's read of "off" can
//   never undo a switch to On that happened while it was on the wire.
// - Following a start is one poll loop at a time; it stops when Doorman no
//   longer says starting (ready, a crash, switched off) or after
//   START_POLL_LIMIT_MS. MV3 stops an idle worker after 30 s, but every poll
//   writes chrome.storage, an extension API call, which keeps it alive; if it
//   is stopped anyway, a content script waiting on the start nudges it again
//   (`ff/launcher`) and the poll restarts.
// - The periodic check is a chrome.alarms alarm (1 min, the shortest Chrome
//   honours for a packed extension), present only while on with launcher
//   control: a stopped worker has no timers, and an alarm wakes it. It is
//   created only when missing, because creating it again postpones it, and
//   refreshes come far more often than once a minute while starting.

import { DOORMAN_TIMEOUT_MS, createDoormanClient } from './doorman.js';
import { START_POLL_LIMIT_MS, adoption, isStarting, optimisticStart, pollDelay, snapshotOf } from './launcher.js';

/**
 * @typedef {import('./settings.js').Settings} Settings
 * @typedef {import('./launcher.js').LauncherSnapshot} LauncherSnapshot
 * @typedef {import('./doorman.js').DoormanResult} DoormanResult
 * @typedef {{ state(): Promise<DoormanResult>, on(): Promise<DoormanResult>, off(): Promise<DoormanResult> }} DoormanClient
 */

/** The name of the periodic check's alarm. */
export const LAUNCHER_ALARM = 'ff-launcher-check';

/** How long an adopted change's mark waits for its storage event, ms. */
const ECHO_MS = 5000;

/**
 * @param {object} dependencies
 * @param {() => Promise<Settings>} dependencies.loadSettings
 * @param {(enabled: boolean) => Promise<unknown>} dependencies.setEnabled  toggle.js's `set`.
 * @param {{ load(): Promise<LauncherSnapshot | null>, save(s: LauncherSnapshot): Promise<void> }} dependencies.snapshots
 * @param {(input: string, init?: RequestInit) => Promise<any>} [dependencies.fetch]  For the default Doorman client.
 * @param {(baseUrl: string) => DoormanClient} [dependencies.doorman]  Builds the client; doorman.js's by default.
 * @param {(ms: number) => Promise<void>} [dependencies.wait]
 * @param {() => number} [dependencies.now]
 * @param {{ get(name: string): Promise<unknown>, create(name: string, info: object): unknown, clear(name: string): Promise<unknown> }} [dependencies.alarms]
 */
export function createLauncherControl({
  loadSettings,
  setEnabled,
  snapshots,
  fetch,
  doorman = (baseUrl) =>
    createDoormanClient({ baseUrl, fetch: /** @type {any} */ (fetch), timeoutMs: DOORMAN_TIMEOUT_MS }),
  wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
  now = Date.now,
  alarms,
}) {
  /** Bumped by every move of a person's; answers to reads started before it are dropped. */
  let epoch = 0;
  /** @type {{ enabled: boolean, at: number } | null} */
  let echo = null;
  /** @type {Promise<void> | null} */
  let following = null;

  /** @param {Settings} settings */
  async function keepAlarm(settings) {
    if (!alarms) return;
    try {
      if (settings.enabled && settings.launcherEnabled) {
        if (!(await alarms.get(LAUNCHER_ALARM))) await alarms.create(LAUNCHER_ALARM, { periodInMinutes: 1 });
      } else {
        await alarms.clear(LAUNCHER_ALARM);
      }
    } catch {
      // No alarm means no periodic check; popup opens and watch pages still read Doorman.
    }
  }

  /** @param {LauncherSnapshot} snapshot */
  async function store(snapshot) {
    try {
      await snapshots.save(snapshot);
    } catch {
      // Nothing to do: the next read stores again.
    }
  }

  /**
   * Follow a start until Doorman stops saying starting. One loop at a time.
   *
   * @returns {Promise<void>}
   */
  function follow() {
    following ??= poll().finally(() => {
      following = null;
    });
    return following;
  }

  async function poll() {
    const started = now();
    for (let attempt = 0; now() - started < START_POLL_LIMIT_MS; attempt++) {
      await wait(pollDelay(attempt));
      const settings = await loadSettings();
      if (!settings.enabled || !settings.launcherEnabled) return;
      const asked = epoch;
      const result = await doorman(settings.launcherUrl).state();
      // A person moved a switch meanwhile: their move's own call answers for it.
      if (asked !== epoch) continue;
      const snapshot = snapshotOf(result, now());
      await store(snapshot);
      if (!isStarting(snapshot)) return;
    }
  }

  /**
   * The switch moved (whichever switch, or an adoption's write).
   *
   * @param {boolean} enabled
   */
  async function switched(enabled) {
    const adopted = echo !== null && echo.enabled === enabled && now() - echo.at <= ECHO_MS;
    echo = null;
    const settings = await loadSettings();
    await keepAlarm({ ...settings, enabled });
    if (!settings.launcherEnabled) return;
    // refresh() made this change and follows a start itself.
    if (adopted) return;

    const mine = ++epoch;
    const client = doorman(settings.launcherUrl);
    if (enabled) {
      const assumed = optimisticStart(await snapshots.load().catch(() => null), now());
      if (assumed) await store(assumed);
      const result = await client.on();
      if (mine !== epoch) return;
      const snapshot = snapshotOf(result, now());
      await store(snapshot);
      if (isStarting(snapshot)) await follow();
    } else {
      const result = await client.off();
      if (mine === epoch) await store(snapshotOf(result, now()));
    }
  }

  /**
   * Read Doorman, store what it says, bring an idle stop into the switch (or
   * Doorman's on, at startup), and follow a start.
   *
   * @param {{ startup?: boolean }} [options]
   * @returns {Promise<LauncherSnapshot | null>}  Null when launcher control is off or the answer was overtaken.
   */
  async function refresh({ startup = false } = {}) {
    const settings = await loadSettings();
    await keepAlarm(settings);
    if (!settings.launcherEnabled) return null;
    const asked = epoch;
    const result = await doorman(settings.launcherUrl).state();
    if (asked !== epoch) return null;
    const snapshot = snapshotOf(result, now());
    await store(snapshot);

    const to = adoption({ snapshot, enabled: settings.enabled, startup });
    let enabled = settings.enabled;
    if (to !== null) {
      echo = { enabled: to, at: now() };
      await setEnabled(to);
      enabled = to;
      await keepAlarm({ ...settings, enabled });
    }
    // Not awaited: the popup and the page wait on this answer, and a start takes 10-20 s.
    if (enabled && isStarting(snapshot)) void follow();
    return snapshot;
  }

  return {
    switched,
    refresh,
    /** Resolves once no start is being followed (for tests). */
    settled: () => following ?? Promise.resolve(),
  };
}
