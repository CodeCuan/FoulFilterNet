// The messages a content script (or the options page) sends the service
// worker, and the replies it gets back. Pure.
//
// Why a relay at all: a content script's fetch runs with the page's origin, so
// youtube.com cannot call the local service (no CORS policy, by design - W10).
// The service worker's fetch is covered by the extension's host_permissions.
//
// Every message is a plain object with a `type` starting `ff/`. Every reply is
// an api-client result: `{ ok: true, ... }` or `{ ok: false, error: { kind, ... } }`.

/**
 * @typedef {import('./api-client.js').ApiError} ApiError
 * @typedef {import('./api-client.js').Failure} Failure
 *
 * @typedef {{ type: 'ff/heartbeat', provider: string, videoId: string, position: number, since: number | null, session: string | null }} HeartbeatMessage
 * @typedef {{ type: 'ff/get', provider: string, videoId: string, since: number | null, session: string | null }} GetMessage
 * @typedef {{ type: 'ff/cancel', provider: string, videoId: string }} CancelMessage
 * @typedef {{ type: 'ff/config', serverUrl: string | null }} ConfigMessage
 * @typedef {{ type: 'ff/badge', text: string, color: string, title: string }} BadgeMessage
 * @typedef {{ type: 'ff/launcher' }} LauncherMessage
 *
 * @typedef {object} FlagPlayer  What the player was doing at the click, for finding other bugs.
 * @property {string | null} method
 * @property {number | null} offsetMs
 * @property {number | null} playbackRate
 * @property {string | null} mode
 * @property {string | null} gateAction
 * @property {string | null} gateReason
 * @property {string | null} status
 * @property {string | null} extensionVersion
 *
 * @typedef {object} FlagMessage
 * @property {'ff/flag'} type
 * @property {string} requestId  The same again for a retry: the service keeps one flag for it.
 * @property {string} provider
 * @property {string} videoId
 * @property {number} position
 * @property {'missed' | 'bad_cut'} kind
 * @property {string | null} title
 * @property {string | null} channel
 * @property {Array<{ start: number, end: number, phrase: string }> | null} cuts  Null when unknown. Empty says the
 *   player was cutting nothing, and is believed.
 * @property {string | null} session  Of the cuts, as `revision`; null without them.
 * @property {number | null} revision
 * @property {FlagPlayer | null} player
 *
 * @typedef {{ type: 'ff/flag-note', id: string, note: string }} FlagNoteMessage
 * @typedef {HeartbeatMessage | GetMessage | CancelMessage | ConfigMessage | BadgeMessage | LauncherMessage | FlagMessage | FlagNoteMessage} Message
 *
 * @typedef {{ ok: true, [key: string]: unknown } | Failure} Reply
 */

export const MessageType = Object.freeze({
  HEARTBEAT: /** @type {'ff/heartbeat'} */ ('ff/heartbeat'),
  GET: /** @type {'ff/get'} */ ('ff/get'),
  CANCEL: /** @type {'ff/cancel'} */ ('ff/cancel'),
  CONFIG: /** @type {'ff/config'} */ ('ff/config'),
  BADGE: /** @type {'ff/badge'} */ ('ff/badge'),
  LAUNCHER: /** @type {'ff/launcher'} */ ('ff/launcher'),
  FLAG: /** @type {'ff/flag'} */ ('ff/flag'),
  FLAG_NOTE: /** @type {'ff/flag-note'} */ ('ff/flag-note'),
});

/** What a flag can say (F01). */
export const FLAG_KINDS = Object.freeze(['missed', 'bad_cut']);

/** What the service keeps of a flag's title, channel, phrases and session. */
export const FLAG_LABEL_MAX = 300;

/** What it keeps of each of the player's words. */
export const FLAG_PLAYER_TEXT_MAX = 200;

/** The most cuts in one flag. The two minutes around it hold far fewer. */
export const FLAG_CUTS_MAX = 200;

/** The longest note the service takes. */
export const FLAG_NOTE_MAX = 2000;

const FLAG_REQUEST_ID = /^[A-Za-z0-9_-]{1,64}$/;
const FLAG_ID = /^\d{8}-\d{6}-[0-9a-f]{8}$/;

/** Whether this is an id the service gives a flag: it goes into a path and a link. @param {unknown} id @returns {id is string} */
export function isFlagId(id) {
  return typeof id === 'string' && FLAG_ID.test(id);
}

/** The most characters a badge's text may have (Chrome shows about four). */
export const BADGE_TEXT_MAX = 4;

/** The most characters a badge's tooltip may have. */
export const BADGE_TITLE_MAX = 300;

/** A badge colour: `#rrggbb`. */
const BADGE_COLOR = /^#[0-9a-fA-F]{6}$/;

const TYPES = new Set(Object.values(MessageType));

/**
 * The failure kind for trouble between the page and the service worker (the
 * extension was reloaded, the worker could not answer) rather than between
 * the worker and the service. W15 treats it as "reload the page".
 */
export const EXTENSION_ERROR = 'extension';

/**
 * @param {{ provider: string, videoId: string, position: number, since?: number | null, session?: string | null }} args
 * @returns {HeartbeatMessage}
 */
export function heartbeatMessage({ provider, videoId, position, since = null, session = null }) {
  return { type: MessageType.HEARTBEAT, provider, videoId, position, since, session };
}

/**
 * @param {{ provider: string, videoId: string, since?: number | null, session?: string | null }} args
 * @returns {GetMessage}
 */
export function getMessage({ provider, videoId, since = null, session = null }) {
  return { type: MessageType.GET, provider, videoId, since, session };
}

/**
 * @param {{ provider: string, videoId: string }} args
 * @returns {CancelMessage}
 */
export function cancelMessage({ provider, videoId }) {
  return { type: MessageType.CANCEL, provider, videoId };
}

/**
 * @param {{ serverUrl?: string | null }} [args]  Test this URL instead of the saved one (the options page's
 *   "Test connection" before saving).
 * @returns {ConfigMessage}
 */
export function configMessage({ serverUrl = null } = {}) {
  return { type: MessageType.CONFIG, serverUrl };
}

/**
 * The toolbar badge a content script wants for its tab (W15). The service
 * worker applies it to the sender's tab.
 *
 * @param {{ text: string, color: string, title: string }} args
 * @returns {BadgeMessage}
 */
export function badgeMessage({ text, color, title }) {
  return { type: MessageType.BADGE, text, color, title };
}

/**
 * Ask the service worker to read Doorman now (D04): the popup when it opens,
 * a content script when a watch page opens and while the service starts. The
 * worker stores what Doorman says (launcher.js), adopts an idle stop, and
 * answers `{ ok: true, launcher: snapshot | null }`. It carries nothing: the
 * address is the saved one, so a page cannot point the worker elsewhere.
 *
 * @returns {LauncherMessage}
 */
export function launcherMessage() {
  return { type: MessageType.LAUNCHER };
}

/**
 * Save a flag (F04): the viewer says a swear was missed or a cut was wrong.
 *
 * @param {Omit<FlagMessage, 'type'>} args
 * @returns {FlagMessage}
 */
export function flagMessage({ requestId, provider, videoId, position, kind, title, channel, cuts, session, revision, player }) {
  return { type: MessageType.FLAG, requestId, provider, videoId, position, kind, title, channel, cuts, session, revision, player };
}

/**
 * Change a flag's note; `''` clears it.
 *
 * @param {{ id: string, note: string }} args
 * @returns {FlagNoteMessage}
 */
export function flagNoteMessage({ id, note }) {
  return { type: MessageType.FLAG_NOTE, id, note };
}

/**
 * Whether a runtime message is addressed to this protocol at all. The worker
 * leaves anything else alone.
 *
 * @param {unknown} raw
 */
export function isProtocolMessage(raw) {
  return isObject(raw) && typeof raw.type === 'string' && raw.type.startsWith('ff/');
}

/**
 * Whether a message came from this extension (its content scripts or pages).
 * Web pages cannot reach `runtime.onMessage` without `externally_connectable`,
 * which the manifest does not declare, so this is belt and braces.
 *
 * @param {unknown} sender  A `chrome.runtime.MessageSender`.
 * @param {string} extensionId  `chrome.runtime.id`.
 */
export function isFromExtension(sender, extensionId) {
  return isObject(sender) && typeof extensionId === 'string' && extensionId !== '' && sender.id === extensionId;
}

/**
 * Check a message's shape and copy out only its known fields. Values are
 * checked for type here; the api-client checks their content (ID format,
 * finite position) before anything is sent.
 *
 * @param {unknown} raw
 * @returns {{ ok: true, message: Message } | Failure}
 */
export function parseMessage(raw) {
  if (!isObject(raw)) {
    return invalid('A message must be an object.');
  }
  if (typeof raw.type !== 'string' || !TYPES.has(/** @type {any} */ (raw.type))) {
    return invalid(`Unknown message type ${JSON.stringify(raw.type)}.`);
  }

  if (raw.type === MessageType.CONFIG) {
    if (!isOptional(raw.serverUrl, 'string')) {
      return invalid('serverUrl must be a string or null.');
    }
    return { ok: true, message: configMessage({ serverUrl: raw.serverUrl ?? null }) };
  }

  if (raw.type === MessageType.LAUNCHER) {
    return { ok: true, message: launcherMessage() };
  }

  if (raw.type === MessageType.BADGE) {
    if (typeof raw.text !== 'string' || [...raw.text].length > BADGE_TEXT_MAX) {
      return invalid(`text must be a string of at most ${BADGE_TEXT_MAX} characters.`);
    }
    if (typeof raw.color !== 'string' || !BADGE_COLOR.test(raw.color)) {
      return invalid('color must be #rrggbb.');
    }
    if (typeof raw.title !== 'string' || raw.title.length > BADGE_TITLE_MAX) {
      return invalid(`title must be a string of at most ${BADGE_TITLE_MAX} characters.`);
    }
    return { ok: true, message: badgeMessage({ text: raw.text, color: raw.color, title: raw.title }) };
  }

  if (raw.type === MessageType.FLAG_NOTE) {
    if (!isFlagId(raw.id)) return invalid('id must be a flag id the service sent.');
    if (!isText(raw.note, FLAG_NOTE_MAX)) return invalid(`A note can be at most ${FLAG_NOTE_MAX} characters.`);
    return { ok: true, message: flagNoteMessage({ id: raw.id, note: raw.note }) };
  }

  if (typeof raw.provider !== 'string' || typeof raw.videoId !== 'string') {
    return invalid('provider and videoId must be strings.');
  }
  if (raw.type === MessageType.CANCEL) {
    return { ok: true, message: cancelMessage({ provider: raw.provider, videoId: raw.videoId }) };
  }

  if (raw.type === MessageType.FLAG) {
    return parseFlagMessage(raw);
  }

  if (!isOptional(raw.since, 'number') || !isOptional(raw.session, 'string')) {
    return invalid('since must be a number or null, and session a string or null.');
  }
  const read = { provider: raw.provider, videoId: raw.videoId, since: raw.since ?? null, session: raw.session ?? null };
  if (raw.type === MessageType.GET) {
    return { ok: true, message: getMessage(read) };
  }

  if (typeof raw.position !== 'number') {
    return invalid('position must be a number.');
  }
  return { ok: true, message: heartbeatMessage({ ...read, position: raw.position }) };
}

/**
 * A flag, with only the fields the service knows: it refuses any other.
 *
 * @param {Record<string, any>} raw  `provider` and `videoId` are strings.
 * @returns {{ ok: true, message: FlagMessage } | Failure}
 */
function parseFlagMessage(raw) {
  if (typeof raw.requestId !== 'string' || !FLAG_REQUEST_ID.test(raw.requestId)) {
    return invalid('requestId must be 1 to 64 letters, digits, - or _.');
  }
  if (!FLAG_KINDS.includes(raw.kind)) return invalid(`kind must be one of: ${FLAG_KINDS.join(', ')}.`);
  if (!isSeconds(raw.position)) return invalid('position must be a finite number of seconds, 0 or more.');
  for (const name of ['title', 'channel', 'session']) {
    if (!isMissing(raw[name]) && !isText(raw[name], FLAG_LABEL_MAX)) {
      return invalid(`${name} must be null or a string of at most ${FLAG_LABEL_MAX} characters.`);
    }
  }
  if (!isMissing(raw.revision) && !(Number.isSafeInteger(raw.revision) && raw.revision >= 0)) {
    return invalid('revision must be null or a whole number, 0 or more.');
  }

  let cuts = null;
  if (!isMissing(raw.cuts)) {
    if (!Array.isArray(raw.cuts) || raw.cuts.length > FLAG_CUTS_MAX) {
      return invalid(`cuts must be null or a list of at most ${FLAG_CUTS_MAX}.`);
    }
    cuts = [];
    for (const cut of raw.cuts) {
      if (!isObject(cut) || !isSeconds(cut.start) || !isSeconds(cut.end) || cut.end < cut.start || !isText(cut.phrase, FLAG_LABEL_MAX)) {
        return invalid('Each cut must be {start, end, phrase}.');
      }
      cuts.push({ start: cut.start, end: cut.end, phrase: cut.phrase });
    }
  }

  let player = null;
  if (!isMissing(raw.player)) {
    if (!isObject(raw.player)) return invalid('player must be an object or null.');
    /** @type {Record<string, any>} */
    const known = {};
    for (const name of ['method', 'mode', 'gateAction', 'gateReason', 'status', 'extensionVersion']) {
      if (!isMissing(raw.player[name]) && !isText(raw.player[name], FLAG_PLAYER_TEXT_MAX)) {
        return invalid(`player.${name} must be null or a string of at most ${FLAG_PLAYER_TEXT_MAX} characters.`);
      }
      known[name] = raw.player[name] ?? null;
    }
    for (const name of ['offsetMs', 'playbackRate']) {
      if (!isMissing(raw.player[name]) && !Number.isFinite(raw.player[name])) {
        return invalid(`player.${name} must be null or a finite number.`);
      }
      known[name] = raw.player[name] ?? null;
    }
    player = /** @type {FlagPlayer} */ (known);
  }

  return {
    ok: true,
    message: flagMessage({
      requestId: raw.requestId,
      provider: raw.provider,
      videoId: raw.videoId,
      position: raw.position,
      kind: raw.kind,
      title: raw.title ?? null,
      channel: raw.channel ?? null,
      cuts,
      // The service keeps these only with cuts, whose version they are.
      session: cuts === null ? null : (raw.session ?? null),
      revision: cuts === null ? null : (raw.revision ?? null),
      player,
    }),
  };
}

/**
 * @param {string} kind
 * @param {string} detail
 * @returns {Failure}
 */
export function failureReply(kind, detail) {
  return { ok: false, error: /** @type {ApiError} */ ({ kind, detail }) };
}

/**
 * Whether a reply has the protocol's outer shape.
 *
 * @param {unknown} raw
 * @returns {raw is Reply}
 */
export function isReply(raw) {
  if (!isObject(raw)) return false;
  if (raw.ok === true) return true;
  return raw.ok === false && isObject(raw.error) && typeof raw.error.kind === 'string';
}

/**
 * Wrap `chrome.runtime.sendMessage` so a request always resolves to a reply:
 * a rejection (extension reloaded, no worker listening) or a malformed
 * answer becomes an `extension` failure rather than an exception.
 *
 * @param {(message: Message) => Promise<unknown>} sendMessage
 * @returns {(message: Message) => Promise<Reply>}
 */
export function createMessenger(sendMessage) {
  return async (message) => {
    let reply;
    try {
      reply = await sendMessage(message);
    } catch (error) {
      const detail = isObject(error) && typeof error.message === 'string' ? error.message : String(error);
      return failureReply(EXTENSION_ERROR, `The extension did not answer: ${detail}`);
    }
    return isReply(reply)
      ? reply
      : failureReply(EXTENSION_ERROR, 'The extension gave no usable answer. Reload the page.');
  };
}

/** @param {string} detail */
function invalid(detail) {
  return failureReply('invalid_request', detail);
}

/**
 * @param {unknown} value
 * @param {'string' | 'number'} type
 */
function isOptional(value, type) {
  return value === undefined || value === null || typeof value === type;
}

/** @param {unknown} value */
function isMissing(value) {
  return value === undefined || value === null;
}

/** @param {unknown} value @param {number} max */
function isText(value, max) {
  return typeof value === 'string' && value.length <= max;
}

/** @param {unknown} value */
function isSeconds(value) {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0;
}

/**
 * @param {unknown} value
 * @returns {value is Record<string, any>}
 */
function isObject(value) {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}
