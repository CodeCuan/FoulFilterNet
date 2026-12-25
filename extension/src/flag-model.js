// The Flag button's brain (F04): one immutable state and a reducer over
// events. Pure. flag-control.js draws `flagView(state)` and carries out the
// effects.
//
//   idle -> choosing -> saving -> saved
//                          \-> failed -> (Retry) saving
//
// - The first click brings the capture: where the playhead was and what was
//   being cut then. The choice only sends it, however long it took.
// - A task is one request that should reach the service: a flag (named by its
//   `request_id`, so sending it again cannot make a second one) or a note.
//   The row shows one flag's tasks. When the row moves on - another video, or
//   another flag - what was not saved yet goes on in `background`, tried again
//   after each of RETRY_DELAYS_MS. It never comes back on another video's
//   row. On its own video it does, once the tries run out and the row has
//   nothing else to show, so a flag is not lost without a word.
// - A note typed but not sent when the row moves on is sent: autoplay must not
//   throw away a sentence somebody was in the middle of.
// - Each task has a key of its own, and a reply is used only by the task it
//   is for.
//
// Events:
//   {type: 'page', page}                 the watching period (its generation), or null when not on a video
//   {type: 'flag', capture, requestId}   the button
//   {type: 'choose', kind}               'missed' or 'bad_cut'
//   {type: 'cancel'}                     drop the choice, or a flag that was not saved
//   {type: 'close'}                      put "Saved" away; a note not sent yet stays
//   {type: 'retry'}
//   {type: 'draft', text}                typing in the note box
//   {type: 'save-note'}
//   {type: 'reply', key, result}         a protocol Reply
//   {type: 'due', key, quiet?}           a background retry's time has come; quiet: the switch is off, wait again
//
// Effects: {type: 'send', task} and {type: 'wait', key, ms}.

import { FLAG_NOTE_MAX, flagMessage, flagNoteMessage } from './protocol.js';

/**
 * @typedef {import('./protocol.js').FlagMessage} FlagMessage
 * @typedef {Omit<FlagMessage, 'type' | 'requestId' | 'kind'>} Capture
 *
 * @typedef {object} Task
 * @property {string} key
 * @property {'flag' | 'note'} type
 * @property {import('./protocol.js').Message} message
 * @property {number} position  Of the flag, for what the row says.
 * @property {number} page  The watching period it was made in.
 * @property {number} tries  Background retries so far.
 *
 * @typedef {{ kind: string, status?: number, detail?: string }} FlagError
 *
 * @typedef {object} FlagState
 * @property {number | null} page
 * @property {'idle' | 'choosing' | 'saving' | 'failed' | 'saved'} phase
 * @property {Capture | null} capture
 * @property {string | null} requestId
 * @property {Task | null} task  The flag being saved, or not saved.
 * @property {FlagError | null} error
 * @property {{ id: string, position: number } | null} flag  The saved one.
 * @property {string} draft
 * @property {string} note  What the service has.
 * @property {Task | null} noteTask  In flight.
 * @property {FlagError | null} noteError
 * @property {ReadonlyArray<Task>} background
 * @property {ReadonlyArray<{ task: Task, error: FlagError }>} givenUp  Of this page, waiting to be shown.
 * @property {number} notes  Notes sent, to tell one reply from another.
 *
 * @typedef {{ type: 'send', task: Task } | { type: 'wait', key: string, ms: number }} Effect
 * @typedef {{ state: FlagState, effects: Effect[] }} Step
 */

/** Waits before each background retry: long enough for a service to be restarted. */
export const RETRY_DELAYS_MS = Object.freeze([5_000, 15_000, 30_000, 60_000, 120_000, 300_000]);

/** What the row holds about one flag. */
const EMPTY = Object.freeze({
  phase: /** @type {const} */ ('idle'),
  capture: null,
  requestId: null,
  task: null,
  error: null,
  flag: null,
  draft: '',
  note: '',
  noteTask: null,
  noteError: null,
});

/** @type {Readonly<FlagState>} */
export const INITIAL_FLAG = Object.freeze({
  page: null,
  ...EMPTY,
  background: Object.freeze([]),
  givenUp: Object.freeze([]),
  notes: 0,
});

/**
 * @param {FlagState} state
 * @param {any} event
 * @returns {Step}  `state` itself when nothing changed.
 */
export function reduceFlag(state, event) {
  /** @type {Effect[]} */
  const effects = [];
  const next = surface(reduce(state, event, effects));
  return { state: next === state ? state : Object.freeze(next), effects };
}

/**
 * @param {FlagState} state
 * @param {any} event
 * @param {Effect[]} effects
 * @returns {FlagState}
 */
function reduce(state, event, effects) {
  switch (event?.type) {
    case 'page':
      if (event.page === state.page) return state;
      return { ...putAside(state, effects), page: event.page, givenUp: [] };

    case 'flag':
      if (state.page === null || state.phase === 'choosing' || !event.capture) return state;
      return { ...putAside(state, effects), phase: 'choosing', capture: event.capture, requestId: event.requestId };

    case 'choose': {
      if (state.phase !== 'choosing' || state.capture === null || state.requestId === null) return state;
      /** @type {Task} */
      const task = Object.freeze({
        key: `flag:${state.requestId}`,
        type: 'flag',
        message: flagMessage({ ...state.capture, requestId: state.requestId, kind: event.kind }),
        position: state.capture.position,
        page: /** @type {number} */ (state.page),
        tries: 0,
      });
      effects.push({ type: 'send', task });
      return { ...state, phase: 'saving', capture: null, requestId: null, task };
    }

    case 'cancel':
      return state.phase === 'choosing' || state.phase === 'failed' ? { ...state, ...EMPTY } : state;

    case 'close':
      return state.phase === 'saved' && !unsent(state) && state.noteTask === null ? { ...state, ...EMPTY } : state;

    case 'retry':
      if (state.phase !== 'failed' || state.task === null) return state;
      effects.push({ type: 'send', task: state.task });
      return { ...state, phase: 'saving', error: null };

    case 'draft':
      if (state.phase !== 'saved' || typeof event.text !== 'string') return state;
      return { ...state, draft: event.text, noteError: null };

    case 'save-note': {
      if (state.phase !== 'saved' || state.noteTask !== null || !unsent(state)) return state;
      const task = noteTask(state);
      effects.push({ type: 'send', task });
      return { ...state, noteTask: task, noteError: null, notes: state.notes + 1 };
    }

    case 'reply':
      return onReply(state, event, effects);

    case 'due': {
      const task = state.background.find((t) => t.key === event.key);
      if (!task) return state;
      if (event.quiet) {
        effects.push({ type: 'wait', key: task.key, ms: RETRY_DELAYS_MS[0] });
        return state;
      }
      effects.push({ type: 'send', task });
      return state;
    }

    default:
      return state;
  }
}

/** Whether the note box holds something the service does not have. @param {FlagState} state */
function unsent(state) {
  return tidyNote(state.draft) !== state.note;
}

/** @param {string} text */
function tidyNote(text) {
  return text.trim().slice(0, FLAG_NOTE_MAX);
}

/** @param {FlagState} state @returns {Task} */
function noteTask(state) {
  const flag = /** @type {{ id: string, position: number }} */ (state.flag);
  return Object.freeze({
    key: `note:${flag.id}:${state.notes + 1}`,
    type: 'note',
    message: flagNoteMessage({ id: flag.id, note: tidyNote(state.draft) }),
    position: flag.position,
    page: /** @type {number} */ (state.page),
    tries: 0,
  });
}

/**
 * Empty the row, and go on with what it had not saved.
 *
 * @param {FlagState} state
 * @param {Effect[]} effects
 * @returns {FlagState}
 */
function putAside(state, effects) {
  const background = [...state.background];
  let { notes } = state;
  // In flight: its reply finds it in the background.
  if (state.phase === 'saving' && state.task) background.push(state.task);
  if (state.phase === 'failed' && state.task) {
    background.push(state.task);
    effects.push({ type: 'wait', key: state.task.key, ms: RETRY_DELAYS_MS[0] });
  }

  if (state.phase === 'saved') {
    const sent = state.noteTask;
    const sentNote = /** @type {any} */ (sent?.message)?.note;
    if (tidyNote(state.draft) !== (sent ? sentNote : state.note)) {
      // The newer text stands for the one in flight, and must arrive after it.
      const task = noteTask(state);
      notes += 1;
      background.push(task);
      effects.push(sent ? { type: 'wait', key: task.key, ms: RETRY_DELAYS_MS[0] } : { type: 'send', task });
    } else if (sent) {
      background.push(sent);
    }
  }
  return { ...state, ...EMPTY, background, notes };
}

/**
 * @param {FlagState} state
 * @param {any} event
 * @param {Effect[]} effects
 * @returns {FlagState}
 */
function onReply(state, { key, result }, effects) {
  const error = result?.ok === true ? null : (result?.error ?? { kind: 'extension' });

  if (state.phase === 'saving' && state.task?.key === key) {
    const { task } = state;
    return error === null
      ? { ...state, ...EMPTY, phase: 'saved', flag: { id: result.flag.id, position: task.position } }
      : { ...state, phase: 'failed', error };
  }

  if (state.noteTask?.key === key) {
    return error === null
      ? { ...state, noteTask: null, note: /** @type {any} */ (state.noteTask.message).note }
      : { ...state, noteTask: null, noteError: error };
  }

  const task = state.background.find((t) => t.key === key);
  if (!task) return state;
  const others = state.background.filter((t) => t !== task);
  if (error === null) return { ...state, background: others };
  if (worthRetrying(task, error) && task.tries < RETRY_DELAYS_MS.length) {
    effects.push({ type: 'wait', key, ms: RETRY_DELAYS_MS[task.tries] });
    return { ...state, background: [...others, Object.freeze({ ...task, tries: task.tries + 1 })] };
  }
  const givenUp = task.type === 'flag' && task.page === state.page ? [...state.givenUp, { task, error }] : state.givenUp;
  return { ...state, background: others, givenUp };
}

/**
 * Whether the same request could do better later. A 404 for a flag is a
 * service from before there were flags, which a restart cures; for a note,
 * the flag was deleted.
 *
 * @param {Task} task
 * @param {FlagError} error
 */
function worthRetrying(task, error) {
  if (error.kind === 'invalid_request') return false;
  if (error.kind !== 'http') return true;
  const status = error.status ?? 0;
  return status >= 500 || (task.type === 'flag' && isOldServer(error));
}

/** @param {FlagError} error */
function isOldServer(error) {
  return error.kind === 'http' && (error.status === 404 || error.status === 405);
}

/** Show a flag that was given up on, once the row has nothing to lose. @param {FlagState} state */
function surface(state) {
  if (state.givenUp.length === 0) return state;
  const free = state.phase === 'idle' || (state.phase === 'saved' && !unsent(state) && state.noteTask === null);
  if (!free) return state;
  const [{ task, error }, ...givenUp] = state.givenUp;
  return /** @type {FlagState} */ ({ ...state, ...EMPTY, phase: 'failed', task: { ...task, tries: 0 }, error, givenUp });
}

/**
 * A place in a video as YouTube writes it: `3:41`, `1:02:10`.
 *
 * @param {number} seconds
 */
export function clock(seconds) {
  const whole = Math.max(0, Math.floor(seconds));
  const two = (/** @type {number} */ n) => String(n).padStart(2, '0');
  const [h, m, s] = [Math.floor(whole / 3600), Math.floor(whole / 60) % 60, whole % 60];
  return h > 0 ? `${h}:${two(m)}:${two(s)}` : `${m}:${two(s)}`;
}

/** The most of a service's own sentence the row shows. */
const DETAIL_MAX = 200;

/**
 * Why something was not saved, in a sentence for the viewer.
 *
 * @param {FlagError} error
 * @param {'flag' | 'note'} type
 */
export function whyNotSaved(error, type) {
  const detail = typeof error.detail === 'string' && error.detail !== '' ? error.detail.slice(0, DETAIL_MAX) : null;
  switch (error.kind) {
    case 'unreachable':
      return 'FoulFilterNet cannot be reached. Is it running?';
    case 'timeout':
      return 'FoulFilterNet took too long to answer.';
    case 'bad_response':
      return 'the answer was not one FoulFilterNet gives. Check the server address in the options.';
    case 'extension':
      return 'the extension was reloaded or did not answer. If Retry does not help, reload this page and flag it again.';
    case 'http':
      if (isOldServer(error)) {
        return type === 'note'
          ? 'this flag is no longer there.'
          : 'the FoulFilterNet that is running is too old to keep flags. Restart it, then press Retry.';
      }
      return detail ?? `FoulFilterNet refused it (${error.status}).`;
    default:
      return detail ?? 'something went wrong.';
  }
}

/**
 * What the row shows.
 *
 * @param {FlagState} state
 */
export function flagView(state) {
  const { phase } = state;
  const at = state.capture ?? state.task ?? state.flag;
  let status = '';
  if (phase === 'saving') status = 'Saving…';
  if (phase === 'failed' && state.error) status = `Not saved (${clock(at?.position ?? 0)}): ${whyNotSaved(state.error, 'flag')}`;
  if (phase === 'saved') {
    status = 'Saved';
    if (state.noteError) status = `Note not saved: ${whyNotSaved(state.noteError, 'note')}`;
    else if (state.note !== '' && !unsent(state)) status = 'Note saved';
  }
  return {
    flag: phase !== 'choosing',
    choices: phase === 'choosing',
    at: phase === 'choosing' ? `at ${clock(at?.position ?? 0)}:` : '',
    status,
    problem: phase === 'failed' || state.noteError !== null,
    retry: phase === 'failed',
    note: phase === 'saved',
    draft: state.draft,
    canSaveNote: phase === 'saved' && unsent(state) && state.noteTask === null,
    flagId: phase === 'saved' ? (state.flag?.id ?? null) : null,
  };
}
