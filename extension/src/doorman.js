// The HTTP client for Doorman, the launcher that starts and stops the
// FoulFilterNet container (D04; Doorman is its own repository, D03).
//
// Pure apart from the fetch and timers it is handed, and, like api-client.js,
// every call resolves to `{ ok: true, state }` or `{ ok: false, error }` and
// never rejects. Only the service worker uses it: Doorman refuses a POST whose
// Origin is a web page (a content script's fetch carries youtube.com's) and
// allows `chrome-extension://`, which is what the worker's fetch sends.

/**
 * @typedef {'on' | 'off'} Desired
 * @typedef {'running' | 'starting' | 'stopped' | 'missing' | 'error'} ContainerState
 *
 * @typedef {object} DoormanState  Every answer of `/state`, `/on` and `/off`.
 * @property {Desired} desired  What was last asked for; `off` after an idle stop.
 * @property {ContainerState} container
 * @property {boolean} ready  FoulFilterNet's `/health` answers.
 * @property {string | null} detail  One sentence for a person, or null.
 * @property {string | null} idleStopAt  ISO 8601 UTC, or null.
 *
 * @typedef {'unreachable' | 'timeout' | 'http' | 'bad_response'} DoormanErrorKind
 * @typedef {{ kind: DoormanErrorKind, status?: number, detail: string }} DoormanError
 * @typedef {{ ok: true, state: DoormanState } | { ok: false, error: DoormanError }} DoormanResult
 */

/**
 * Per request. Generous because `POST /off` returns only once Docker has
 * stopped the container (its 10 s grace period at worst), and `/state` waits
 * behind a stop in progress.
 */
export const DOORMAN_TIMEOUT_MS = 20_000;

const DESIRED = Object.freeze(['on', 'off']);
const CONTAINER_STATES = Object.freeze(['running', 'starting', 'stopped', 'missing', 'error']);

/**
 * Check Doorman's answer and copy out its fields. A detail or idleStopAt of
 * the wrong type reads as null rather than failing the whole answer: the
 * three fields that decide anything are checked strictly.
 *
 * @param {unknown} raw
 * @returns {DoormanState | null}
 */
export function parseDoormanState(raw) {
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) return null;
  const r = /** @type {Record<string, unknown>} */ (raw);
  if (!DESIRED.includes(/** @type {any} */ (r.desired))) return null;
  if (!CONTAINER_STATES.includes(/** @type {any} */ (r.container))) return null;
  if (typeof r.ready !== 'boolean') return null;
  const idle = typeof r.idleStopAt === 'string' && !Number.isNaN(Date.parse(r.idleStopAt)) ? r.idleStopAt : null;
  return {
    desired: /** @type {Desired} */ (r.desired),
    container: /** @type {ContainerState} */ (r.container),
    ready: r.ready,
    detail: typeof r.detail === 'string' ? r.detail : null,
    idleStopAt: idle,
  };
}

/**
 * @param {object} options
 * @param {string} options.baseUrl  Doorman's URL (settings.js normalises it).
 * @param {(input: string, init?: RequestInit) => Promise<any>} options.fetch
 * @param {number} [options.timeoutMs]
 * @param {(fn: () => void, ms: number) => unknown} [options.setTimeout]
 * @param {(id: any) => void} [options.clearTimeout]
 */
export function createDoormanClient({
  baseUrl,
  fetch,
  timeoutMs = DOORMAN_TIMEOUT_MS,
  setTimeout: startTimer = globalThis.setTimeout,
  clearTimeout: stopTimer = globalThis.clearTimeout,
}) {
  const base = String(baseUrl).replace(/\/+$/, '');

  /**
   * @param {'GET' | 'POST'} method
   * @param {string} path
   * @returns {Promise<DoormanResult>}
   */
  async function send(method, path) {
    const controller = new AbortController();
    let timedOut = false;
    const timer = startTimer(() => {
      timedOut = true;
      controller.abort();
    }, timeoutMs);
    try {
      let response;
      try {
        response = await fetch(`${base}${path}`, {
          method,
          headers: { Accept: 'application/json' },
          signal: controller.signal,
        });
      } catch (error) {
        return timedOut
          ? failure('timeout', `No answer from Doorman at ${base} within ${timeoutMs / 1000} s.`)
          : failure('unreachable', `Doorman is not reachable at ${base} (${messageOf(error)}).`);
      }
      let text;
      try {
        text = await response.text();
      } catch (error) {
        return timedOut
          ? failure('timeout', `No answer from Doorman at ${base} within ${timeoutMs / 1000} s.`)
          : failure('unreachable', `Doorman stopped answering at ${base} (${messageOf(error)}).`);
      }
      if (!response.ok) {
        return { ok: false, error: { kind: 'http', status: response.status, detail: `Doorman answered ${response.status}.` } };
      }
      let body;
      try {
        body = JSON.parse(text);
      } catch {
        return failure('bad_response', `What answers at ${base} is not Doorman (not JSON).`);
      }
      const state = parseDoormanState(body);
      return state === null
        ? failure('bad_response', `What answers at ${base} is not Doorman (an answer of another shape).`)
        : { ok: true, state };
    } finally {
      stopTimer(timer);
    }
  }

  return {
    /** `GET /state`. */
    state: () => send('GET', '/state'),
    /** `POST /on`: start the container (idempotent); normally answers `starting`. */
    on: () => send('POST', '/on'),
    /** `POST /off`: stop it (idempotent); answers once Docker has stopped it. */
    off: () => send('POST', '/off'),
  };
}

/**
 * @param {DoormanErrorKind} kind
 * @param {string} detail
 * @returns {{ ok: false, error: DoormanError }}
 */
function failure(kind, detail) {
  return { ok: false, error: { kind, detail } };
}

/** @param {unknown} error */
function messageOf(error) {
  return error instanceof Error ? error.message : String(error);
}
