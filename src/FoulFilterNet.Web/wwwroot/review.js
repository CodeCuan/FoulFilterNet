// The review page (docs/09-flag-review-plan.md, F03): the flags, the clip's waveform and
// the marks on it. What to do is decided in review-model.js and heard through
// review-player.js; here it is drawn, and asked of the server. Swears added from a video,
// and other ways of cutting them, are docs/10-real-clips-plan.md (R01).
//
// Titles, channels, notes, words and reports come from web pages and from files, so they
// are only ever given to the page as text nodes, and links only through safeLink.

import * as model from './review-model.js';
import { createPlayer } from './review-player.js';

const { seconds, clock } = model;
const WAVE_HEIGHT = 172;
/** A press that moves less than this is a click. */
const DRAG_PIXELS = 3;
const VERDICTS = [
  ['good', 'Fine'],
  ['timing', 'Right swear, cut too long or short'],
  ['not_a_swear', 'Not a swear'],
];

// --- The server ------------------------------------------------------------

/** A refusal's own sentence, or one saying the server was not there. */
export class ApiError extends Error {
  constructor(message, status = 0) {
    super(message);
    this.status = status;
  }
}

export function createApi(fetch) {
  async function call(method, path, body) {
    const options = { method };
    if (method !== 'GET') {
      // Demanded of every write, those without a body too.
      options.headers = { 'Content-Type': 'application/json' };
      if (body !== undefined) options.body = JSON.stringify(body);
    }
    let response;
    try {
      response = await fetch(path, options);
    } catch {
      throw new ApiError('FoulFilter did not answer. Is it still running?');
    }
    if (response.ok) return response;
    const problem = await response.json().catch(() => null);
    throw new ApiError(
      typeof problem?.detail === 'string' ? problem.detail : `FoulFilter answered ${response.status}.`,
      response.status,
    );
  }
  const json = async (...request) => (await call(...request)).json();
  const at = (id) => `/flags/${encodeURIComponent(id)}`;
  return {
    list: async () => (await json('GET', '/flags')).flags,
    get: (id) => json('GET', at(id)),
    note: (id, note) => json('PATCH', at(id), { note }),
    categorize: (id, category) => json('PATCH', at(id), { category }),
    review: (id, body) => json('PUT', `${at(id)}/review`, body),
    capture: (id) => json('POST', `${at(id)}/capture`),
    remove: (id) => call('DELETE', at(id)),
    clip: async (id) => (await call('GET', `${at(id)}/clip`)).arrayBuffer(),
    /** The video's Watch Session as it stands, or null; asking does not keep it going. */
    watching: async (videoId) => {
      try {
        return await json('GET', `/watch/youtube/${encodeURIComponent(videoId)}`);
      } catch (error) {
        if (error.status === 404) return null;
        throw error;
      }
    },
    /** Starts the session, or keeps it going, from the video's start. */
    watch: (videoId) => json('POST', '/watch', { provider: 'youtube', video_id: videoId, position: 0 }),
    /** `done` once the samples are made; until then only how many swears there are so far. */
    samples: async ({ requestId, videoId, count }) => {
      const response = await call('POST', '/flags/samples', {
        request_id: requestId, provider: 'youtube', video_id: videoId, count,
      });
      return { ...(await response.json()), done: response.status === 201 };
    },
  };
}

/** Not `randomUUID`, which a page opened by the machine's name over http does not have. */
const randomId = () =>
  Array.from(globalThis.crypto.getRandomValues(new Uint8Array(16)), (byte) => byte.toString(16).padStart(2, '0')).join('');

// --- The page --------------------------------------------------------------

/**
 * @param {{ document: Document, window: Window, root: HTMLElement, api: object,
 *           player: object, ask?: (text: string, yes: string) => Promise<boolean>,
 *           newId?: () => string, now?: () => number }} deps
 *   `ask` puts a question and says whether it was agreed to; a dialog unless given.
 *   `newId` names a request, so that one asked twice is answered once.
 */
export function createReviewPage({ document, window, root, api, player, ask, newId = randomId, now = Date.now }) {
  let flags = [];
  let listError = null;
  let flag = null;
  let openId = null;
  let openError = null;
  /** What is in progress on each flag opened, so that switching between them loses nothing. */
  const work = new Map();
  let audio = { id: null, state: 'none', error: null, samples: null, rate: 1 };
  let mode = 'original';
  /** Kept from clip to clip: whoever marks by ear wants it slow each time. */
  let speed = 1;
  let busy = false;
  let savedId = null;
  let polls = 0;
  let shownInList = null;
  let undoToast = null;
  let pollTimer = null;
  /** The last thing used was the keyboard, so a focused button wants its own space key. */
  let byKeyboard = false;
  let restorePlayhead = null;
  /** The request for a video's swears being worked on, or null. */
  let adding = null;
  /** When this page last kept each video's Watch Session going: by that it knows its own. */
  const beats = new Map();
  /** The variant shown beside the baseline, when it is there. */
  let compared = null;
  /** The reviewed records behind the totals, and `key`, which reviews they are. */
  let totals = { key: null, turn: 0, state: 'none', error: null, records: [] };

  const current = () => (flag ? work.get(flag.id) : null);

  // --- Building -----------------------------------------------------------

  function el(tag, props = {}, ...children) {
    const node = document.createElement(tag);
    for (const [name, value] of Object.entries(props)) {
      if (name.startsWith('on')) node.addEventListener(name.slice(2), value);
      else if (name === 'class') node.className = value;
      else if (name in node && !name.startsWith('aria')) node[name] = value;
      else node.setAttribute(name, value);
    }
    node.append(...children.filter((child) => child !== null));
    return node;
  }

  const button = (label, onclick, className = 'plain', props = {}) =>
    el('button', { type: 'button', class: className, onclick, ...props }, label);

  const setText = (node, text) => {
    if (node.textContent !== text) node.textContent = text;
  };

  /** Makes `parent`'s children match `items`, keeping each one's element, and so its focus. */
  function keyed(parent, items, keyOf, create, update) {
    const kept = (parent.kept ??= new Map());
    const seen = new Set();
    let before = null;
    items.forEach((item, i) => {
      const key = keyOf(item);
      seen.add(key);
      let parts = kept.get(key);
      if (!parts) kept.set(key, (parts = create(item)));
      update(parts, item, i);
      const place = before ? before.nextSibling : (parent.anchor?.nextSibling ?? parent.firstChild);
      if (place !== parts.node) parent.insertBefore(parts.node, place);
      before = parts.node;
    });
    for (const [key, parts] of kept) {
      if (seen.has(key)) continue;
      parts.node.remove();
      kept.delete(key);
    }
  }

  const layer = () => {
    // Each kind of overlay is a run of the waveform's own children after its anchor, so
    // that they stack in the order they are made.
    const anchor = el('span', { hidden: true });
    ui.wave.append(anchor);
    return {
      anchor,
      insertBefore: (node, place) => ui.wave.insertBefore(node, place),
      get firstChild() {
        return anchor.nextSibling;
      },
    };
  };

  const ui = {};
  function build() {
    ui.toasts = el('div', { id: 'toasts', role: 'status', 'aria-live': 'polite' });
    ui.list = el('nav', { class: 'flags', 'aria-label': 'Clips' });
    buildAdding();

    ui.heading = el('h2');
    ui.about = el('div', { class: 'muted small' });
    ui.saved = el('div', { class: 'panel good', hidden: true });
    ui.state = el('div', { class: 'panel', hidden: true });

    ui.play = button('Play', togglePlay, 'play', { title: 'Space' });
    ui.modes = el('div', { class: 'segments', role: 'group', 'aria-label': 'Listen to' });
    ui.speeds = model.SPEEDS.map(({ rate, label, name }) => ({
      rate, node: button(label, () => setSpeed(rate), 'plain', { 'aria-label': name, title: `${name} ( , and . step it )` }),
    }));
    ui.speed = el('div', { class: 'segments', role: 'group', 'aria-label': 'Speed' }, ...ui.speeds.map(({ node }) => node));
    ui.time = el('span', { class: 'muted small' });
    ui.canvas = el('canvas', { 'aria-hidden': 'true' });
    ui.wave = el('div', { class: 'wave', onpointerdown: pressWave }, ui.canvas);
    ui.wave.addEventListener('wheel', turnWheel, { passive: false });
    ui.ticks = layer();
    ui.cuts = layer();
    ui.others = layer();
    ui.marks = layer();
    ui.unheard = layer();
    ui.words = layer();
    ui.shades = layer();
    ui.selection = el('div', { class: 'selection', hidden: true });
    ui.flagged = el('div', { class: 'flagged' }, el('span', { class: 'tag' }, 'flagged here'));
    ui.regionEdges = {
      from: edge('start of-region', () => ({ region: 'from' })),
      to: edge('end of-region', () => ({ region: 'to' })),
    };
    ui.playhead = el('div', { class: 'playhead' });
    ui.wave.append(ui.selection, ui.flagged, ui.regionEdges.from, ui.regionEdges.to);
    ui.edges = layer();
    ui.wave.append(ui.playhead);

    ui.overviewCanvas = el('canvas', { 'aria-hidden': 'true' });
    ui.overviewRegion = el('div', { class: 'region' });
    ui.overviewWindow = el('div', { class: 'window' });
    ui.overview = el(
      'div',
      { class: 'overview', title: 'The whole clip. Click or drag to move along it.', onpointerdown: pressOverview },
      ui.overviewCanvas,
      ui.overviewRegion,
      ui.overviewWindow,
    );

    ui.markTask = el('div', { class: 'task', role: 'status' });
    ui.markStart = button('Swear starts here', () => edgeAtPlayhead('start'), 'mark-start', { title: '[' });
    ui.markEnd = button('Swear ends here', () => edgeAtPlayhead('end'), 'mark-end', { title: ']' });
    ui.useSelection = button('This is the swear', useSelection, 'mark-both');
    ui.hearSwear = button('Hear just the swear', hearSwear);
    ui.saveNext = button('Save and next', saveAndNext, 'save-next');
    ui.markBar = el(
      'section',
      { class: 'panel mark-bar', 'aria-label': 'Mark the swear' },
      ui.markTask,
      el('div', { class: 'row' }, ui.markStart, ui.markEnd, ui.useSelection, ui.hearSwear, el('span', { class: 'grow' }), ui.saveNext),
      el('div', { class: 'muted small' }, 'Press them while it plays, or drag across the swear on the waveform. Keys: Space plays, [ starts, ] ends, comma and full stop change the speed.'),
    );
    ui.stretch = el('span');
    ui.cutsHeading = el('h3');
    ui.cutCards = el('div', { class: 'cards' });
    ui.noCuts = el('div', { class: 'muted small' }, 'The filter cut nothing in this stretch.');
    ui.markCards = el('div', { class: 'cards' });
    ui.add = button('Add a missed swear', addSwear);
    ui.addHint = el('span', { class: 'muted small' });

    ui.note = el('textarea', {
      id: 'note', maxLength: 2000, placeholder: 'Anything worth remembering about this one',
      oninput: () => {
        current().note = ui.note.value;
        renderNote();
        renderList();
      },
    });
    ui.saveNote = button('Save note', saveNote);
    ui.noteState = el('span', { class: 'muted small' });

    ui.categories = model.CATEGORIES.map(({ key, label }) => ({
      key, node: button(label, () => categorize(key)),
    }));
    ui.categoryText = el('div', { class: 'muted small' });

    ui.stopsHeading = el('strong', {}, 'Before you can save');
    ui.stops = el('ul', { class: 'stops' });
    ui.claim = el('div', { id: 'claim', class: 'small' });
    ui.missing = el('div', { class: 'small warn' });
    ui.save = button('Save review', saveReview, 'save', { 'aria-describedby': 'claim' });
    ui.silent = button('Stayed silent, but no cut here', saveSilent);
    ui.discard = button('Discard changes', discard);
    ui.remove = button('Delete flag', deleteFlag, 'danger');

    ui.detailsBody = el('div');
    ui.comparison = comparison();
    ui.compared = el(
      'section',
      { class: 'panel', 'aria-label': 'How each way of cutting does here', hidden: true },
      el('h3', {}, 'How each way of cutting does here'),
      ui.comparison.picker,
      ui.comparison.table,
      el('div', { class: 'muted small' }, 'Against the marks you saved, in the stretch you judged. Choose one beside “Play” to hear and see it.'),
    );

    ui.details = el(
      'details',
      { class: 'details', ontoggle: () => renderDetails() },
      el('summary', {}, 'Everything recorded with this flag'),
      ui.detailsBody,
    );

    ui.board = el(
      'section',
      { class: 'board', 'aria-label': 'Waveform' },
      el(
        'div',
        { class: 'row' },
        ui.play,
        ui.speed,
        ui.modes,
        ui.time,
        el('span', { class: 'grow' }),
        el(
          'div',
          { class: 'row' },
          el('span', { class: 'muted small' }, 'Zoom'),
          button('−', () => zoomBy(1 / 1.6), 'plain', { 'aria-label': 'Zoom out' }),
          button('+', () => zoomBy(1.6), 'plain', { 'aria-label': 'Zoom in' }),
          button('Stretch', () => showRegion(), 'plain', { title: 'Show the stretch being judged' }),
          button('Whole clip', () => showWhole()),
        ),
      ),
      ui.wave,
      ui.overview,
      ui.markBar,
      el(
        'div',
        { class: 'row legend muted small' },
        legend('#ff5d5d', 'cut today'),
        legend('#37c978', 'real swear'),
        legend('#ffb84d', 'not heard by the filter'),
        el('span', {}, 'Click to move the playhead, drag to select, wheel to zoom, Shift+wheel to move along.'),
      ),
      ui.stretch,
    );
    ui.judging = el(
      'section',
      { class: 'cards', 'aria-label': 'Judging' },
      ui.cutsHeading,
      ui.noCuts,
      ui.cutCards,
      el('h3', {}, 'Real swears'),
      (ui.howTo = el(
        'div',
        { class: 'muted small' },
        'Drag the green edges, type a time, nudge a focused edge with the arrow keys (10 ms, 1 ms with Shift), or press [ and ] at the playhead. Delete removes the one selected, Ctrl+Z undoes.',
      )),
      ui.markCards,
      el('div', { class: 'row' }, ui.add, ui.addHint),
    );
    ui.saving = el('div', { class: 'cards' }, ui.stopsHeading, ui.stops, ui.claim, ui.missing);
    ui.flag = el(
      'div',
      { class: 'cards' },
      el('div', {}, ui.heading, ui.about),
      ui.saved,
      ui.state,
      ui.board,
      ui.judging,
      ui.compared,
      el(
        'section',
        { class: 'panel' },
        el('strong', {}, 'Kind of clip'),
        el('div', { class: 'row', role: 'group', 'aria-label': 'Kind of clip' }, ...ui.categories.map(({ node }) => node)),
        ui.categoryText,
        el('label', { htmlFor: 'note' }, el('strong', {}, 'Note')),
        ui.note,
        el('div', { class: 'row' }, ui.saveNote, ui.noteState),
      ),
      el(
        'section',
        { class: 'panel', 'aria-label': 'Save' },
        ui.saving,
        el('div', { class: 'row' }, ui.save, ui.silent, ui.discard, el('span', { class: 'grow' }), ui.remove),
        (ui.aboutSilent = el(
          'div',
          { class: 'muted small' },
          '“Stayed silent, but no cut here” is for sound that went away with no cut to blame. It is kept for debugging and not scored.',
        )),
      ),
      ui.details,
    );
    ui.empty = el('div', { class: 'muted' });
    buildTotals();
    root.replaceChildren(
      el('header', {}, el('h1', {}, 'Clips to review'), el('a', { href: '/' }, 'Filter a file')),
      el(
        'div',
        { class: 'shell' },
        el('div', { class: 'side' }, ui.adding, ui.list),
        el('main', {}, ui.empty, ui.totals, ui.flag),
      ),
      ui.toasts,
    );
  }

  function buildAdding() {
    const enter = (event) => {
      if (event.key !== 'Enter') return;
      event.preventDefault();
      addSwears();
    };
    ui.video = el('input', {
      type: 'text', class: 'link-field', autocomplete: 'off', spellcheck: false,
      placeholder: 'https://www.youtube.com/watch?v=…', 'aria-describedby': 'adding', onkeydown: enter,
    });
    ui.count = el('input', {
      type: 'text', class: 'count', inputMode: 'numeric', autocomplete: 'off', value: '10',
      'aria-label': 'How many swears', 'aria-describedby': 'adding', onkeydown: enter,
    });
    ui.addVideo = button('Add', addSwears, 'add');
    ui.stopVideo = button('Stop', () => endAdding('Stopped. Nothing was added.'), 'plain', { hidden: true });
    ui.addingState = el('div', { id: 'adding', class: 'muted small', role: 'status' });
    ui.adding = el(
      'details',
      { class: 'adding' },
      el('summary', {}, 'Add swears from a video'),
      el('label', { class: 'field wide' }, 'YouTube link', ui.video),
      el('div', { class: 'row' }, 'First', ui.count, 'swears', el('span', { class: 'grow' }), ui.addVideo, ui.stopVideo),
      ui.addingState,
      el('div', { class: 'muted small' }, 'Swears you already have a clip of are passed over.'),
    );
  }

  /** A picker of what to compare the baseline with, and room for the table of the two. */
  const comparison = () => ({
    picker: el('div', { class: 'segments', role: 'group', 'aria-label': 'Compare the baseline with' }),
    table: el('div', { class: 'scores' }),
  });

  function buildTotals() {
    ui.totalsComparison = comparison();
    ui.totalsState = el('div', { class: 'muted small' });
    ui.totals = el(
      'section',
      { class: 'panel', 'aria-label': 'How each way of cutting does over all', hidden: true },
      el('h2', {}, 'How each way of cutting does over all'),
      ui.totalsComparison.picker,
      ui.totalsState,
      ui.totalsComparison.table,
    );
  }

  const legend = (colour, text) => {
    const swatch = el('i');
    swatch.style.background = colour;
    return el('span', {}, swatch, text);
  };

  ask ??= (text, yes) => {
    return new Promise((resolve) => {
      const dialog = el(
        'dialog',
        { onclose: () => (dialog.remove(), resolve(dialog.returnValue === 'yes')) },
        el('p', {}, text),
        el(
          'div',
          { class: 'row' },
          button(yes, () => dialog.close('yes'), 'danger'),
          button('Cancel', () => dialog.close('no'), 'plain', { autofocus: true }),
        ),
      );
      root.append(dialog);
      dialog.showModal();
    });
  };

  function say(text, { error = false, action = null } = {}) {
    const toast = el('div', { class: `toast ${error ? 'error' : 'ok'}` }, text);
    if (action) {
      toast.append(
        button(action.label, () => {
          toast.remove();
          action.run();
        }, 'link'),
      );
    }
    undoToast = action ? toast : null;
    ui.toasts.replaceChildren(toast);
    window.setTimeout(() => toast.remove(), error ? 9000 : 6000);
  }

  // --- Opening ------------------------------------------------------------

  async function refreshList() {
    try {
      flags = model.sortFlags(await api.list());
      listError = null;
    } catch (error) {
      listError = error.message;
    }
    renderList();
    renderEmpty();
    // It may have been captured, or failed, since.
    const summary = flags.find((f) => f.id === flag?.id);
    if (summary && flag.clip.status === 'pending' && summary.clip_status !== 'pending') await reload();
    poll();
    if (!openId) await loadTotals();
  }

  /** Asks again while any flag waits for its audio. */
  function poll() {
    window.clearTimeout(pollTimer);
    pollTimer = null;
    const waiting = flags.some((f) => f.clip_status === 'pending') || flag?.clip.status === 'pending';
    if (!waiting) polls = 0;
    else pollTimer = window.setTimeout(refreshList, model.pollDelay(polls++));
  }

  async function open(id) {
    if (id === openId && !openError) return;
    openId = id;
    openError = null;
    // A question about the flag being left must not be answered over the next one.
    document.querySelector('dialog[open]')?.close('no');
    pause();
    flag = null;
    if (savedId !== id) savedId = null;
    render();
    if (id) await reload();
    // Again each time: a report may have been made since.
    else await loadTotals({ again: true });
  }

  async function reload() {
    const id = openId;
    try {
      const got = await api.get(id);
      if (openId === id) take(got);
    } catch (error) {
      if (openId !== id) return;
      if (flag) return say(error.message, { error: true });
      openError = error.status === 404 ? 'There is no such flag. It may have been deleted.' : error.message;
      render();
    }
  }

  /** Reads the open clip again, for what may have been added to it elsewhere: a report. */
  async function reread() {
    if (!flag || busy) return;
    const before = flag;
    const got = await api.get(before.id).catch(() => null);
    // Saved, or left, meanwhile: what was read is the older.
    if (got && flag === before && !busy) take(got);
  }

  /** Takes a flag as the server now has it, leaving what is in progress on it alone. */
  function take(got) {
    const first = !work.has(got.id);
    const entry = first ? { note: got.note, history: [] } : work.get(got.id);
    if (first) work.set(got.id, entry);
    if (!first && flag?.id === got.id && entry.note === flag.note) entry.note = got.note;
    if (!entry.draft && got.judge) {
      entry.judge = got.judge;
      entry.baseline = entry.draft = model.createDraft(got);
      entry.playhead = entry.draft.region.from;
      entry.selection = null;
      entry.view = null;
      entry.chosen = model.liveMarks(got.judge, entry.draft)[0]?.id ?? null;
    }
    entry.savedNote = got.note;
    flag = got;
    render();
    renderDetails();
    if (ui.note.value !== entry.note) ui.note.value = entry.note;
    if (flag.clip.status === 'captured') loadAudio();
  }

  // --- Adding swears from a video -----------------------------------------

  function sayAdding(text, error = false) {
    ui.addingState.className = error ? 'error small' : 'muted small';
    setText(ui.addingState, text);
    ui.addVideo.hidden = !!adding;
    ui.stopVideo.hidden = !adding;
    ui.video.disabled = ui.count.disabled = !!adding;
  }

  function endAdding(text, error = false) {
    const focused = document.activeElement === ui.stopVideo;
    window.clearTimeout(adding?.timer);
    adding = null;
    sayAdding(text, error);
    // The button that had the focus has gone.
    if (focused) ui.addVideo.focus();
  }

  function addSwears() {
    if (adding) return;
    const videoId = model.videoIdFrom(ui.video.value);
    const count = model.parseCount(ui.count.value);
    ui.video.setAttribute('aria-invalid', String(!videoId));
    ui.count.setAttribute('aria-invalid', String(!count));
    if (!videoId) {
      sayAdding('That is not a link to a YouTube video.', true);
      return ui.video.focus();
    }
    if (!count) {
      sayAdding(`Ask for 1 to ${model.MAX_SAMPLES} swears.`, true);
      return ui.count.focus();
    }
    const mine = (adding = { requestId: newId(), videoId, count, beating: false, beatAt: null, asked: false, timer: null });
    sayAdding('Starting…');
    ui.stopVideo.focus();
    return askForSwears(mine);
  }

  /**
   * Whether it is for this page to keep the session going. A heartbeat moves its one
   * playhead, so a session at work that this page did not start is left to whoever is
   * watching - until it is at work no more, for they may leave before it is done.
   */
  async function isOursToKeep({ videoId, asked }) {
    if (now() - (beats.get(videoId) ?? -Infinity) < model.SESSION_IDLE) return true;
    const session = await api.watching(videoId);
    // One that failed is started again only for whoever has just pressed Add.
    return !model.isWorking(session) && !(asked && model.hasFailed(session));
  }

  async function keepGoing(mine) {
    mine.beating ||= await isOursToKeep(mine);
    if (adding !== mine || !mine.beating) return;
    if (mine.beatAt !== null && now() - mine.beatAt < model.SAMPLE_BEAT) return;
    mine.beatAt = now();
    beats.set(mine.videoId, mine.beatAt);
    await api.watch(mine.videoId);
  }

  async function askForSwears(mine) {
    try {
      await keepGoing(mine);
      if (adding !== mine) return;
      mine.asked = true;
      const answer = await api.samples(mine);
      if (adding !== mine) {
        // Stopped just too late: they are made, so say so and show them.
        if (!answer.done) return;
        if (!adding) sayAdding(model.addedText(answer));
        return await refreshList();
      }
      if (answer.done) {
        endAdding(model.addedText(answer));
        polls = 0;
        return await refreshList();
      }
      sayAdding(model.waitingText(answer, !mine.beating));
    } catch (error) {
      if (adding !== mine) return;
      // A refusal is final: asked again, a fetch YouTube turned down would be tried over and
      // over. No answer may only be a restart, and the same request twice is harmless.
      if (error.status >= 400 && error.status < 500) return endAdding(error.message, true);
      sayAdding(`${error.message} Trying again…`, true);
      // After a restart there is no session, and nobody else to start one.
      mine.beatAt = null;
    }
    mine.timer = window.setTimeout(() => askForSwears(mine), model.SAMPLE_POLL);
  }

  /** Reads every marked record, unless they are the ones already read and not `again`. */
  async function loadTotals({ again = false } = {}) {
    const marked = flags.filter((f) => f.outcome === 'marked');
    const key = JSON.stringify(marked.map((f) => [f.id, f.reviewed_at]));
    if (key === totals.key && !again) return;
    const turn = totals.turn + 1;
    totals = { ...totals, key, turn, state: 'loading', error: null };
    renderTotals();
    let read;
    try {
      const records = await Promise.all(marked.map((f) => api.get(f.id).catch((error) => {
        // Deleted since the list was read.
        if (error.status === 404) return null;
        throw error;
      })));
      read = { state: 'ready', records: records.filter(Boolean) };
    } catch (error) {
      read = { state: 'failed', error: error.message, records: [], key: null };
    }
    if (totals.turn !== turn) return;
    totals = { ...totals, ...read };
    renderTotals();
  }

  async function loadAudio() {
    const id = flag.id;
    if (audio.id === id && audio.state !== 'failed') return;
    audio = { id, state: 'loading', error: null, samples: null, rate: 1 };
    player.load(null);
    render();
    try {
      const bytes = await api.clip(id);
      if (audio.id !== id) return;
      const decoded = await player.decode(bytes).catch(() => {
        throw new ApiError('This browser could not read the audio.');
      });
      if (audio.id !== id) return;
      player.load(decoded);
      audio = { id, state: 'ready', error: null, samples: mix(decoded), rate: decoded.sampleRate };
    } catch (error) {
      if (audio.id !== id) return;
      audio = { id, state: 'failed', error: error.message, gone: error.status === 404, samples: null, rate: 1 };
    }
    render();
  }

  function mix(decoded) {
    if (decoded.numberOfChannels === 1) return decoded.getChannelData(0);
    const mixed = new Float32Array(decoded.length);
    for (let c = 0; c < decoded.numberOfChannels; c++) {
      const channel = decoded.getChannelData(c);
      for (let i = 0; i < mixed.length; i++) mixed[i] += channel[i] / decoded.numberOfChannels;
    }
    return mixed;
  }

  // --- Changing the draft -------------------------------------------------

  /** Takes a new draft. Changes with the same `key` running are undone as one. */
  function change(draft, key = null) {
    const entry = current();
    if (draft === entry.draft) return;
    if (key === null || key !== entry.lastKey) entry.history.push(entry.draft);
    if (entry.history.length > 200) entry.history.shift();
    entry.lastKey = key;
    entry.draft = draft;
    savedId = null;
    afterChange();
  }

  function afterChange() {
    const entry = current();
    // An Undo still on offer would now undo something else.
    undoToast?.remove();
    undoToast = null;
    const live = model.liveMarks(entry.judge, entry.draft);
    if (!live.some((mark) => mark.id === entry.chosen)) {
      entry.chosen = live.length === 1 ? live[0].id : null;
    }
    if (mode === 'marked') player.setMuted(muted());
    render();
  }

  function undo() {
    const entry = current();
    const before = entry?.history.pop();
    if (!before) return;
    entry.draft = before;
    entry.lastKey = null;
    afterChange();
  }

  function choose(id) {
    current().chosen = id;
    render();
  }

  function judgeCut(index, verdict) {
    const entry = current();
    change(model.setVerdict(entry.judge, entry.draft, index, verdict));
    const made = entry.draft.marks.find((mark) => mark.cut === index);
    if (made) choose(made.id);
  }

  function addSwear() {
    const entry = current();
    const added = model.addMark(entry.judge, entry.draft, playheadNow(), entry.selection);
    if (!added) return say('That part of the clip cannot be marked. Choose somewhere nearer the middle.', { error: true });
    entry.selection = null;
    entry.chosen = added.id;
    change(added.draft);
    ui.markCards.kept.get(added.id)?.phrase.focus();
  }

  function removeSwear(id) {
    const entry = current();
    const mark = model.findMark(entry.draft, id);
    if (!mark) return;
    change(model.removeMark(entry.draft, id));
    say(`Removed ${model.title(mark)}.`, { action: { label: 'Undo', run: undo } });
  }

  function edgeAtPlayhead(side) {
    const entry = current();
    const placed = model.placeEdge(entry.judge, entry.draft, entry.chosen, side, playheadNow());
    if (!placed) return say('Select a swear first, or drag across another one.', { error: true });
    place(placed);
  }

  function useSelection() {
    const entry = current();
    const placed = model.placeSpan(entry.judge, entry.draft, entry.chosen, entry.selection);
    if (!placed) return addSwear();
    entry.selection = null;
    place(placed);
  }

  /** Takes a swear just placed, and goes on to the next once it has both its edges. */
  function place({ draft, id }) {
    const entry = current();
    const before = model.findMark(entry.draft, id);
    const wasPlaced = !!before && before.startSet && before.endSet;
    entry.chosen = id;
    change(draft);
    if (!wasPlaced) choose(model.nextToPlace(entry.judge, entry.draft, id));
  }

  // --- Listening ----------------------------------------------------------

  const muted = () => model.mutedSpans(current().judge, current().draft, mode, model.variantsToShow(flag));
  const playheadNow = () => (restorePlayhead === null ? (player.position() ?? current().playhead) : restorePlayhead);

  function pause() {
    const at = player.stop();
    const entry = current();
    if (at !== null && entry) entry.playhead = restorePlayhead ?? at;
    restorePlayhead = null;
    renderPlaying();
  }

  /** Plays a range; with `peek`, the playhead goes back to where it was afterwards. */
  async function playRange({ from, to }, { peek = false } = {}) {
    if (audio.state !== 'ready') return;
    pause();
    if (peek) restorePlayhead = current().playhead;
    const id = flag.id;
    try {
      await player.play(from, to, muted());
    } catch {
      return say('The browser would not play the sound.', { error: true });
    }
    if (flag?.id !== id || !player.playing) return;
    renderPlaying();
    let seen = false;
    const step = () => {
      const entry = current();
      if (!player.playing || !entry?.view) return;
      const at = player.position();
      // Turn the page with the sound, but leave a user who has moved away alone.
      const visible = at >= entry.view.from && at <= model.viewEnd(entry.view);
      if (!visible && seen) {
        entry.view = model.follow(entry.view, at);
        renderBoard();
      }
      seen = visible || seen;
      placePlayhead(at);
      window.requestAnimationFrame(step);
    };
    step();
  }

  function ended(at) {
    const entry = current();
    if (entry) entry.playhead = restorePlayhead ?? at;
    restorePlayhead = null;
    renderPlaying();
  }

  function togglePlay() {
    const entry = current();
    if (player.playing) return pause();
    if (!entry?.draft) return;
    playRange(model.playRange(entry.playhead, entry.draft.region, entry.judge.duration, entry.selection));
  }

  function setSpeed(next) {
    speed = next;
    player.setRate(next);
    renderPlaying();
  }

  function hearSwear() {
    const { start, end } = model.findMark(current().draft, current().chosen);
    show(start, end);
    playRange({ from: start, to: end }, { peek: true });
  }

  function setMode(next) {
    mode = next;
    if (player.playing) player.setMuted(muted());
    renderPlaying();
    renderBoard();
  }

  const playEdge = (time) => {
    show(time);
    return playRange(model.edgeRange(time, current().judge.duration), { peek: true });
  };

  function listenTo(cut) {
    const { duration } = current().judge;
    const range = { from: Math.max(0, cut.start - 1), to: Math.min(duration, cut.end + 1) };
    show(range.from, range.to);
    playRange(range, { peek: true });
  }

  function seek(time) {
    const entry = current();
    const wasPlaying = player.playing;
    pause();
    entry.playhead = time;
    entry.selection = null;
    render();
    if (wasPlaying) togglePlay();
  }

  // --- The waveform's view ------------------------------------------------

  const width = () => ui.wave.clientWidth;

  function setView(view) {
    current().view = view;
    renderBoard();
  }

  function zoomBy(factor) {
    const { view } = current();
    if (!view) return;
    const at = model.timeToX(view, playheadNow());
    setView(model.zoomAt(view, factor, at >= 0 && at <= view.width ? at : view.width / 2));
  }

  function showRegion() {
    const { judge, draft } = current();
    setView(model.fitView(width(), judge.duration, draft.region.from, draft.region.to));
  }

  const showWhole = () => setView(model.fitView(width(), current().judge.duration, 0, current().judge.duration));

  /** Brings a stretch into view if it is not there already. */
  function show(from, to = from) {
    const { view, judge } = current();
    if (!view || (from >= view.from && to <= model.viewEnd(view))) return;
    setView(
      (to - from) * view.scale > view.width
        ? model.fitView(view.width, judge.duration, from, to)
        : model.centreOn(view, (from + to) / 2),
    );
  }

  const xOf = (event, node) => event.clientX - node.getBoundingClientRect().left;

  function turnWheel(event) {
    const { view } = current();
    if (!view) return;
    event.preventDefault();
    const unit = event.deltaMode === 1 ? 30 : 1;
    const along = event.shiftKey ? event.deltaX || event.deltaY : event.deltaX;
    if (Math.abs(along) > Math.abs(event.deltaY) || event.shiftKey) setView(model.panBy(view, along * unit));
    else setView(model.zoomAt(view, 1.0015 ** (-event.deltaY * unit), xOf(event, ui.wave)));
  }

  /** Follows a press until it is let go. `moved` is false throughout for a click. */
  function drag(event, node, { move, done = () => {} }) {
    const from = event.clientX;
    let moved = false;
    node.setPointerCapture(event.pointerId);
    const onMove = (e) => {
      moved ||= Math.abs(e.clientX - from) >= DRAG_PIXELS;
      if (moved) move(e);
    };
    const stop = (e) => {
      for (const [name, listener] of listeners) node.removeEventListener(name, listener);
      done(e, moved);
    };
    const listeners = [['pointermove', onMove], ['pointerup', stop], ['pointercancel', stop]];
    for (const [name, listener] of listeners) node.addEventListener(name, listener);
  }

  function pressWave(event) {
    const entry = current();
    if (event.button !== 0 || !entry?.view) return;
    const began = model.xToTime(entry.view, xOf(event, ui.wave));
    drag(event, ui.wave, {
      move: (e) => {
        const now = model.xToTime(entry.view, xOf(e, ui.wave));
        entry.selection = { from: model.round(Math.min(began, now)), to: model.round(Math.max(began, now)) };
        renderBoard();
        renderAdd();
        renderMarkBar();
      },
      done: (e, moved) => {
        if (moved || e.type === 'pointercancel') return;
        const mark = model.liveMarks(entry.judge, entry.draft).find((m) => m.start <= began && began <= m.end);
        if (mark) entry.chosen = mark.id;
        seek(model.round(began));
      },
    });
  }

  function pressOverview(event) {
    const entry = current();
    if (event.button !== 0 || !entry?.view) return;
    const go = (e) =>
      setView(model.centreOn(entry.view, (xOf(e, ui.overview) / ui.overview.clientWidth) * entry.judge.duration));
    go(event);
    drag(event, ui.overview, { move: go });
  }

  let dragCount = 0;

  /** An edge that can be dragged, or focused and nudged. `what` says which, when asked. */
  function edge(className, what) {
    const node = el('div', {
      class: `edge ${className}`, role: 'slider', tabindex: '0', 'aria-orientation': 'horizontal',
      onpointerdown: (event) => {
        if (event.button !== 0) return;
        event.stopPropagation();
        event.preventDefault();
        node.focus({ focusVisible: false });
        const entry = current();
        const key = `drag ${dragCount++}`;
        const start = entry.draft;
        const began = timeOf(start, what());
        const x = event.clientX;
        if (what().mark) choose(what().mark);
        // Always from where it was picked up: a region pushed out on the way is let back in.
        drag(event, node, {
          move: (e) => change(moveEdge(start, what(), began + (e.clientX - x) / entry.view.scale), key),
        });
      },
      onfocus: () => what().mark && current().chosen !== what().mark && choose(what().mark),
      onkeydown: (event) => {
        const by = model.nudgeFor({ key: event.key, shift: event.shiftKey });
        if (by === 0 || event.ctrlKey || event.altKey || event.metaKey) return;
        event.preventDefault();
        const { draft } = current();
        change(moveEdge(draft, what(), timeOf(draft, what()) + by, Math.sign(by)), `nudge ${JSON.stringify(what())}`);
        show(timeOf(current().draft, what()));
      },
    });
    return node;
  }

  const timeOf = (draft, { region, mark, side }) =>
    region ? draft.region[region] : model.findMark(draft, mark)[side];

  const moveEdge = (draft, { region, mark, side }, time, step = 0) =>
    region
      ? model.moveRegionEdge(current().judge, draft, region, time, step)
      : model.moveMarkEdge(current().judge, draft, mark, side, time);

  // --- Saving -------------------------------------------------------------

  const unsaved = (id) => {
    const entry = work.get(id);
    if (!entry) return false;
    return entry.note !== entry.savedNote || (!!entry.draft && model.isDirty(entry.judge, entry.draft, entry.baseline));
  };

  async function attempt(action) {
    if (busy) return false;
    busy = true;
    render();
    try {
      await action();
      return true;
    } catch (error) {
      say(`${error.message} Nothing is lost: what you marked is still here.`, { error: true });
      return false;
    } finally {
      busy = false;
      render();
    }
  }

  async function sendNote() {
    const { id } = flag;
    const entry = current();
    const sent = entry.note;
    const got = await api.note(id, sent);
    entry.savedNote = got.note;
    // The server trims; what was typed meanwhile stays.
    if (entry.note === sent) entry.note = got.note;
    if (flag?.id !== id) return;
    flag = { ...flag, note: got.note };
    if (ui.note.value === sent) ui.note.value = entry.note;
    renderDetails();
  }

  async function saveNote() {
    if (await attempt(sendNote)) say('Note saved.');
    refreshList();
  }

  /** Saved at once: there is nothing to go over first. */
  async function categorize(category) {
    const { id } = flag;
    if ((flag.category ?? '') === category) return;
    const saved = await attempt(async () => {
      const got = await api.categorize(id, category);
      if (flag?.id === id) flag = { ...flag, category: got.category };
      totals = { ...totals, key: null };
      renderDetails();
    });
    if (saved) say('Kind of clip saved.');
    refreshList();
  }

  async function send(body) {
    const { id } = flag;
    const entry = current();
    const sent = entry.draft;
    const saved = await attempt(async () => {
      if (entry.note !== entry.savedNote) await sendNote();
      const got = await api.review(id, body);
      if (got.judge) {
        entry.baseline = model.createDraft(got);
        if (entry.draft === sent) {
          const place = model.liveMarks(entry.judge, sent).findIndex((mark) => mark.id === entry.chosen);
          entry.draft = entry.baseline;
          entry.history = [];
          entry.chosen = model.liveMarks(entry.judge, entry.draft)[place]?.id ?? null;
        }
      }
      if (openId !== id) return;
      flag = got;
      savedId = id;
      renderDetails();
    });
    await refreshList();
    if (saved && savedId === id) {
      render();
      ui.saved.scrollIntoView({ block: 'nearest' });
    }
  }

  async function saveReview() {
    const { judge, draft } = current();
    if (model.blockers(judge, draft).length > 0) return;
    await send(model.reviewBody(judge, draft));
  }

  async function saveAndNext() {
    const { id } = flag;
    await saveReview();
    if (savedId !== id || openId !== id) return;
    const next = model.nextToReview(flags, id);
    if (!next) return;
    window.location.hash = next.id;
    say('Saved. This is the next one.');
  }

  async function saveSilent() {
    const id = flag.id;
    const entry = current();
    const marks = entry.draft && (flag.review?.outcome === 'marked' || model.isDirty(entry.judge, entry.draft, entry.baseline));
    if (marks && !(await ask('Save this as “stayed silent, but no cut here”? It replaces the verdicts and marks on this flag.', 'Replace them'))) return;
    if (flag?.id === id) await send({ outcome: 'silent_no_cut' });
  }

  async function discard() {
    const id = flag.id;
    const entry = current();
    if (!(await ask('Discard the changes you have not saved on this flag?', 'Discard changes')) || flag?.id !== id) return;
    entry.note = ui.note.value = entry.savedNote;
    entry.history = [];
    entry.draft = entry.baseline;
    if (entry.draft) afterChange();
    else render();
  }

  async function captureAgain() {
    const { id } = flag;
    audio = { id: null, state: 'none', error: null, samples: null, rate: 1 };
    if (await attempt(async () => {
      const got = await api.capture(id);
      if (openId === id) take(got);
    })) {
      polls = 0;
      await refreshList();
    }
  }

  async function deleteFlag() {
    const { id } = flag;
    const what = whatItIs(flag);
    if (!(await ask(`Delete this ${what}, its audio and its review? This cannot be undone.`, `Delete ${what}`))) return;
    const gone = await attempt(async () => {
      try {
        await api.remove(id);
      } catch (error) {
        if (error.status !== 404) throw error;
      }
    });
    if (!gone) return;
    work.delete(id);
    if (openId === id) {
      window.location.hash = '';
      await open(null);
    }
    say(what === 'flag' ? 'Flag deleted.' : 'Clip deleted.');
    await refreshList();
  }

  // --- Drawing ------------------------------------------------------------

  const isSample = (f) => f.kind === 'sample';
  /** Nobody flagged a sample. */
  const whatItIs = (f) => (isSample(f) ? 'clip' : 'flag');

  function render() {
    renderList();
    renderEmpty();
    renderTotals();
    ui.flag.hidden = !flag;
    if (!flag) return;
    renderHeading();
    renderState();
    const ready = !!current().draft;
    ui.board.hidden = ui.judging.hidden = ui.saving.hidden = ui.save.hidden = !ready;
    if (ready) {
      renderBoard();
      renderCuts();
      renderMarks();
      renderAdd();
      renderSaving();
      renderMarkBar();
    }
    renderCompared();
    renderPlaying();
    renderNote();
    ui.discard.hidden = !unsaved(flag.id);
    for (const node of [ui.save, ui.silent, ui.discard, ui.remove, ui.saveNote]) node.disabled ||= busy;
    if (!busy) ui.silent.disabled = ui.discard.disabled = ui.remove.disabled = false;
  }

  function renderList() {
    const groups = [
      ['To review', flags.filter((f) => !f.reviewed)],
      ['Reviewed', flags.filter((f) => f.reviewed)],
    ];
    const nodes = listError ? [el('p', { class: 'error small', role: 'alert' }, listError)] : [];
    if (flags.length > 0) {
      const home = el('a', { class: 'flag home', href: '#' }, 'All clips together');
      if (!openId) home.setAttribute('aria-current', 'page');
      nodes.push(home);
    }
    for (const [name, members] of groups) {
      if (members.length === 0) continue;
      nodes.push(el('h2', {}, `${name} (${members.length})`));
      for (const f of members) {
        const state = model.stateOf(f);
        const link = el(
          'a',
          { class: 'flag', href: `#${f.id}` },
          el('b', {}, `${model.kindName(f.kind)} at ${clock(f.position)}`),
          el('span', { title: nameOf(f) }, nameOf(f)),
          el('span', { class: state.key }, state.text),
          f.category ? el('span', { class: 'muted' }, model.categoryName(f.category)) : null,
          unsaved(f.id) ? el('span', { class: 'unsaved' }, 'unsaved changes') : null,
        );
        if (f.id === openId) link.setAttribute('aria-current', 'page');
        nodes.push(link);
      }
    }
    // Redrawn whole; keep the keyboard's place in it.
    const focused = document.activeElement?.getAttribute?.('href');
    const inside = focused && ui.list.contains(document.activeElement);
    ui.list.replaceChildren(...nodes);
    if (inside) nodes.find((node) => node.getAttribute('href') === focused)?.focus();
    // On a narrow window the list is short and scrolls; bring the open flag into it once.
    const open = nodes.find((node) => node.getAttribute('aria-current'));
    if (open && shownInList !== openId) {
      ui.list.scrollTop = open.offsetTop - ui.list.offsetTop - 30;
      shownInList = openId;
    }
  }

  const nameOf = (f) => f.title || `Untitled video (${f.video_id})`;

  function renderEmpty() {
    ui.empty.hidden = !!flag;
    if (flag) return;
    const next = model.nextToReview(flags, null);
    const content = [];
    if (openError) content.push(el('p', { class: 'error', role: 'alert' }, openError));
    else if (openId) content.push(el('p', {}, 'Opening…'));
    if (!openId || openError) {
      if (flags.length === 0 && !listError) {
        content.push(el('p', {}, 'No flags yet. While a video plays, press Flag under the YouTube player when a swear gets through or a cut is wrong. Or use “Add swears from a video”.'));
      } else if (next) {
        content.push(el('p', {}, 'Choose a clip, or ', el('a', { href: `#${next.id}` }, 'start with the first to review'), '.'));
      } else if (!listError) content.push(el('p', {}, 'Nothing is waiting for you. Choose a clip to look at it again.'));
    }
    ui.empty.replaceChildren(...content);
  }

  function renderHeading() {
    const { video, clip } = flag;
    setText(ui.heading, `${model.kindName(flag.kind)} at ${clock(flag.position)}`);
    const link = model.safeLink(video.clip_url) ?? model.safeLink(video.watch_url);
    const parts = [nameOf({ title: video.title, video_id: video.video_id })];
    if (video.channel) parts.push(' · ', video.channel);
    parts.push(` · ${isSample(flag) ? 'added' : 'flagged'} ${new Date(flag.created_at).toLocaleString()}`);
    if (link) {
      parts.push(' · ', el(
        'a',
        { href: link, target: '_blank', rel: 'noopener noreferrer' },
        model.safeLink(video.clip_url) && clip.start !== null ? `Open on YouTube at ${clock(clip.start)}` : 'Open on YouTube',
      ));
    }
    ui.about.replaceChildren(...parts);

    // Only a flag can be about sound that went away: a sample is there for its cut.
    ui.silent.hidden = ui.aboutSilent.hidden = isSample(flag);
    setText(ui.remove, `Delete ${whatItIs(flag)}`);

    const next = model.nextToReview(flags, flag.id);
    ui.saved.hidden = !flag.review;
    if (!flag.review) return;
    const silent = flag.review.outcome === 'silent_no_cut';
    const unlisted = flag.review.swears.filter((swear) => !swear.on_list).length;
    const lines = [
      el(
        'div',
        {},
        el('strong', {}, savedId === flag.id ? 'Saved. ' : 'Reviewed. '),
        silent
          ? 'Kept as “stayed silent, but no cut here”; not scored.'
          : `${flag.review.swears.length === 1 ? '1 swear' : `${flag.review.swears.length} swears`} marked. You can change it and save again.`,
      ),
    ];
    if (unlisted > 0) {
      lines.push(el('div', { class: 'small warn' }, `${unlisted === 1 ? '1 swear is' : `${unlisted} swears are`} not on your Bad Words List: kept here, but not scored.`));
    }
    if (savedId === flag.id) {
      const waiting = flags.filter((f) => !f.reviewed && f.clip_status === 'pending').length;
      lines.push(next
        ? el('div', { class: 'row' }, button('Review the next one', () => (window.location.hash = next.id), 'next'), el('span', { class: 'muted small' }, `${model.kindName(next.kind)} at ${clock(next.position)}, ${nameOf(next)}`))
        : el('div', { class: 'muted small' }, waiting ? `Nothing else is ready. Still getting the audio of ${waiting}.` : 'That was the last one to review.'));
    }
    ui.saved.replaceChildren(...lines);
  }

  function renderState() {
    const { clip } = flag;
    const content = [];
    let bad = false;
    if (clip.status === 'pending') {
      content.push(el('div', {}, 'Getting the audio around this moment. This page will show it when it is here; you can write a note meanwhile.'));
    } else if (clip.status === 'failed') {
      bad = true;
      content.push(
        el('div', {}, el('strong', {}, 'The audio could not be fetched. '), clip.error ?? ''),
        el('div', { class: 'row' }, button('Try again', captureAgain, 'retry', { disabled: busy })),
      );
    } else if (audio.id === flag.id && audio.state === 'loading') {
      content.push(el('div', { class: 'muted' }, 'Loading the audio…'));
    } else if (audio.id === flag.id && audio.state === 'failed') {
      bad = true;
      content.push(
        el('div', {}, el('strong', {}, 'The clip could not be opened. '), audio.error),
        el('div', { class: 'row' }, audio.gone
          ? button('Fetch the audio again', captureAgain, 'retry', { disabled: busy })
          : button('Try again', loadAudio, 'retry')),
      );
    }
    ui.state.className = bad ? 'panel bad' : 'panel';
    ui.state.hidden = content.length === 0;
    ui.state.replaceChildren(...content);
  }

  function box(node, view, from, to) {
    // Held near the view, or a zoomed-in clip would ask for elements of 100,000 px.
    const left = model.clamp(model.timeToX(view, from), -60, view.width + 60);
    const right = model.clamp(model.timeToX(view, to), -60, view.width + 60);
    node.style.left = `${left}px`;
    node.style.width = `${Math.max(0, right - left)}px`;
    return { left, width: right - left };
  }

  function tag(node, place, text, room) {
    setText(node, text);
    node.style.left = `${Math.max(4, 4 - place.left)}px`;
    node.hidden = place.width + Math.min(0, place.left) < room;
  }

  function renderBoard() {
    const entry = current();
    const wide = width();
    if (!wide || !entry?.draft) return;
    const { judge, draft } = entry;
    entry.view = entry.view
      ? model.resizeView(entry.view, wide)
      : model.fitView(wide, judge.duration, draft.region.from, draft.region.to);
    const { view } = entry;

    drawWave(view);
    keyed(ui.ticks, model.ticks(view), (t) => t.label, () => ({ node: el('div', { class: 'tick' }) }), ({ node }, t) => {
      node.style.left = `${model.timeToX(view, t.time)}px`;
      setText(node, t.label);
    });

    const tagged = (className) => () => {
      const label = el('span', { class: 'tag' });
      return { node: el('div', { class: className }, label), label };
    };
    keyed(ui.cuts, judge.cuts.map((cut, index) => ({ ...cut, index })), (cut) => cut.index, tagged('cut'), ({ node, label }, cut) => {
      tag(label, box(node, view, cut.start, cut.end), `cut today, ${(cut.end - cut.start).toFixed(2)} s`, 105);
    });
    const heardAs = model.variantsToShow(flag).find(({ name }) => model.variantMode(name) === mode);
    keyed(
      ui.others,
      (heardAs?.cuts ?? []).map((cut, index) => ({ ...cut, index })),
      (cut) => cut.index,
      tagged('other'),
      ({ node, label }, cut) => {
        const place = box(node, view, cut.start, cut.end);
        tag(label, place, `${model.variantName(heardAs.name)}, ${(cut.end - cut.start).toFixed(2)} s`, 0);
      },
    );
    const live = model.liveMarks(judge, draft);
    keyed(ui.marks, live, (mark) => mark.id, tagged('mark'), ({ node, label }, mark) => {
      node.className = mark.id === entry.chosen ? 'mark chosen' : 'mark';
      tag(label, box(node, view, mark.start, mark.end), mark.phrase || 'swear', 40);
    });
    keyed(ui.unheard, model.uncovered(judge), (gap) => gap.from, tagged('unheard'), ({ node, label }, gap) => {
      tag(label, box(node, view, gap.from, gap.to), 'not heard by the filter', 140);
    });
    const { from, to } = draft.region;
    keyed(ui.shades, [[0, from], [to, judge.duration]].map(([a, b], i) => ({ a, b, i })), (s) => s.i, () => ({ node: el('div', { class: 'shade' }) }), ({ node }, s) => {
      box(node, view, s.a, s.b);
    });

    const heard = judge.words
      .map((word, index) => ({ ...word, index }))
      .filter((word) => word.end > view.from && word.start < model.viewEnd(view))
      .map((word) => {
        const x = Math.max(2, model.timeToX(view, word.start));
        const bar = model.timeToX(view, word.end) - x;
        return { ...word, x, bar, width: Math.max(bar, word.text.length * 7) };
      });
    keyed(ui.words, model.layLabels(heard, 3), (word) => word.index, () => ({ node: el('div', { class: 'word' }) }), ({ node }, word) => {
      setText(node, word.text);
      node.title = `Heard as “${word.text.trim()}”, ${seconds(word.start)} to ${seconds(word.end)}`;
      node.style.left = `${word.x}px`;
      node.style.width = `${Math.max(2, word.bar)}px`;
      node.style.top = `${198 + word.lane * 21}px`;
    });

    ui.selection.hidden = !entry.selection;
    if (entry.selection) box(ui.selection, view, entry.selection.from, entry.selection.to);
    ui.flagged.hidden = isSample(flag);
    box(ui.flagged, view, judge.position, judge.position);

    placeEdge(ui.regionEdges.from, view, from, judge.limits, 'Start of the stretch being judged');
    placeEdge(ui.regionEdges.to, view, to, judge.limits, 'End of the stretch being judged');
    const edges = [...live].sort((a, b) => a.id - b.id).flatMap((mark) => [{ mark, side: 'start' }, { mark, side: 'end' }]);
    keyed(
      ui.edges,
      edges,
      ({ mark, side }) => `${mark.id} ${side}`,
      ({ mark, side }) => ({ node: edge(`${side} of-mark`, () => ({ mark: mark.id, side })) }),
      ({ node }, { mark, side }) => {
        const set = mark[`${side}Set`];
        node.className = `edge ${side} of-mark${set ? '' : ' unset'}${mark.id === entry.chosen ? ' chosen' : ''}`;
        const range = side === 'start' ? [judge.limits[0], mark.end] : [mark.start, judge.limits[1]];
        placeEdge(node, view, mark[side], range, `${side === 'start' ? 'Start' : 'End'} of ${model.title(mark)}`, set ? '' : ', not checked yet');
      },
    );

    const share = (time) => `${(time / judge.duration) * 100}%`;
    ui.overviewRegion.style.left = share(from);
    ui.overviewRegion.style.width = share(to - from);
    ui.overviewWindow.style.left = share(view.from);
    ui.overviewWindow.style.width = share(view.width / view.scale);
    setText(
      ui.stretch,
      `You are judging ${seconds(from)} to ${seconds(to)} s, the unshaded stretch: mark every swear in it. Drag its grey edges to judge more or less.`,
    );
    ui.stretch.className = 'small';
    placePlayhead(playheadNow());
  }

  function placeEdge(node, view, time, [low, high], label, more = '') {
    const x = model.timeToX(view, time);
    node.style.left = `${model.clamp(x, -60, view.width + 60)}px`;
    for (const [name, value] of [
      ['aria-label', label],
      ['aria-valuemin', low],
      ['aria-valuemax', high],
      ['aria-valuenow', time],
      ['aria-valuetext', `${seconds(time)} seconds${more}`],
    ]) node.setAttribute(name, String(value));
  }

  function placePlayhead(at) {
    const { view } = current();
    if (!view) return;
    const x = model.timeToX(view, at);
    ui.playhead.hidden = x < 0 || x > view.width;
    ui.playhead.style.left = `${x}px`;
    setText(ui.time, `${seconds(at)} s, ${clock(flag.clip.start + at)} in the video`);
  }

  /** Sizes a canvas to the screen's own pixels, and says whether it had to be cleared for it. */
  function prepare(canvas, wide, high) {
    const ratio = window.devicePixelRatio || 1;
    const [w, h] = [Math.round(wide * ratio), Math.round(high * ratio)];
    if (canvas.width !== w) canvas.width = w;
    if (canvas.height !== h) canvas.height = h;
    const context = canvas.getContext('2d');
    context.clearRect(0, 0, w, h);
    context.fillStyle = '#4da3ff';
    return { context, w, h };
  }

  function bars(context, samples, rate, view, w, h) {
    const found = model.peaks(samples, rate, { ...view, scale: view.scale * (w / view.width) }, w);
    // Against the loudest there is in the clip, so quiet speech can be seen too.
    const top = (audio.top ??= model.peaks(samples, rate, { from: 0, scale: rate / samples.length }, 1)
      .reduce((most, value) => Math.max(most, Math.abs(value)), 0.001));
    for (let x = 0; x < w; x++) {
      const high = (1 - found[x * 2 + 1] / top) * (h / 2);
      const low = (1 - found[x * 2] / top) * (h / 2);
      context.fillRect(x, high, 1, Math.max(1, low - high));
    }
  }

  let drawn = null;
  function drawWave(view) {
    const same = drawn && drawn.audio === audio && drawn.view.from === view.from && drawn.view.scale === view.scale &&
      drawn.view.width === view.width && drawn.ratio === window.devicePixelRatio;
    if (same) return;
    const whole = drawn?.audio !== audio || drawn.view.width !== view.width;
    drawn = { audio, view, ratio: window.devicePixelRatio };
    const main = prepare(ui.canvas, view.width, WAVE_HEIGHT);
    if (audio.samples) bars(main.context, audio.samples, audio.rate, view, main.w, main.h);
    if (!whole) return;
    const small = prepare(ui.overviewCanvas, view.width, 26);
    const all = { from: 0, width: view.width, scale: view.width / view.duration };
    if (audio.samples) bars(small.context, audio.samples, audio.rate, all, small.w, small.h);
  }

  function renderPlaying() {
    setText(ui.play, player.playing ? 'Pause' : 'Play');
    for (const { rate, node } of ui.speeds) node.setAttribute('aria-pressed', String(rate === speed));
    ui.play.disabled = audio.state !== 'ready';
    const variants = flag ? model.variantsToShow(flag) : [];
    const modes = [
      { key: 'original', label: 'Original' },
      { key: 'cut', label: 'As cut today' },
      ...variants.map(({ name, run }) => ({
        key: model.variantMode(name), label: model.variantName(name), title: model.runText(run),
      })),
      { key: 'marked', label: 'As marked' },
    ];
    // Another clip, or this one no longer marked, may not have what was being heard.
    if (!modes.some(({ key }) => key === mode)) setMode('original');
    keyed(
      ui.modes,
      modes,
      ({ key }) => key,
      ({ key }) => ({ node: button('', () => setMode(key)) }),
      ({ node }, { key, label, title = '' }) => {
        setText(node, label);
        node.title = title;
        node.setAttribute('aria-pressed', String(key === mode));
      },
    );
    if (current()?.view) placePlayhead(playheadNow());
  }

  /** Offers `names` to compare with the baseline, when there is a choice, and says which it is. */
  function pick({ picker }, names) {
    const chosen = names.includes(compared) ? compared : (names[0] ?? null);
    picker.hidden = names.length < 2;
    keyed(
      picker,
      names,
      (name) => name,
      (name) => ({
        node: button(model.variantName(name), () => {
          compared = name;
          renderCompared();
          renderTotals();
        }),
      }),
      ({ node }, name) => node.setAttribute('aria-pressed', String(name === chosen)),
    );
    return chosen;
  }

  const COLUMNS = ['Way of cutting', 'Swears covered', 'Heard anyway', 'Cut for nothing', 'Cuts on no swear'];
  const scoreTable = (caption, rows) =>
    el(
      'table',
      {},
      el('caption', {}, caption),
      el('thead', {}, el('tr', {}, ...COLUMNS.map((name) => el('th', { scope: 'col' }, name)))),
      el('tbody', {}, ...rows.map(({ name, run, score }) => el(
        'tr',
        {},
        el('th', { scope: 'row' }, model.variantName(name), ' ', el('span', { class: 'muted small' }, model.runText(run))),
        ...model.scoreCells(score).map((cell) => el('td', {}, cell)),
      ))),
    );

  const warnUnlike = (a, b) => {
    const text = model.unlikeText(a, b);
    return text ? [el('div', { class: 'warn small' }, text)] : [];
  };

  function renderCompared() {
    const variants = flag ? model.variantsToShow(flag) : [];
    ui.compared.hidden = variants.length === 0;
    if (variants.length === 0) return;
    const other = pick(ui.comparison, model.otherVariants([flag]));
    const rows = [model.BASELINE, other]
      .map((name) => variants.find((variant) => variant.name === name))
      .filter(Boolean)
      .map(({ name, run, cuts }) => ({ name, run, score: model.score(flag.review, cuts) }));
    ui.comparison.table.replaceChildren(
      ...warnUnlike(...rows.map(({ run }) => run)),
      scoreTable('This clip', rows),
      ...(rows.length < 2
        ? [el('div', { class: 'muted small' }, 'Nothing to compare it with: only one of the two reports has this clip.')]
        : []),
    );
  }

  function renderTotals() {
    const { records, state, error } = totals;
    const waiting = state === 'loading' && records.length === 0 && flags.some((f) => f.outcome === 'marked');
    ui.totals.hidden = !!openId || (records.length === 0 && !waiting && !error);
    if (ui.totals.hidden) return;
    const other = pick(ui.totalsComparison, model.otherVariants(records));
    const { samples, flags: flagged, special } = model.totals(records, other);
    const comparable = samples.clips + flagged.clips + special.clips > 0;
    let problem = '';
    if (error) problem = `The reviewed clips could not be read. ${error}`;
    else if (waiting) problem = 'Reading the reviewed clips…';
    else if (!comparable) {
      problem = 'To compare ways of cutting, make two reports of these clips with the evaluator, “baseline” and one more. The README says how, under “Comparing ways of cutting”.';
    }
    setText(ui.totalsState, problem);
    ui.totalsState.hidden = !problem;

    const runOf = (name) =>
      records.flatMap((record) => record.variants ?? []).find((variant) => variant.name === name)?.run;
    const part = (heading, set, about) => {
      if (set.reviewed === 0) return [];
      const counted = `${set.clips} of ${set.reviewed} reviewed ${set.reviewed === 1 ? 'clip' : 'clips'}`;
      return [
        el('h3', {}, heading),
        set.clips > 0
          ? scoreTable(counted, [
            { name: model.BASELINE, run: runOf(model.BASELINE), score: set.baseline },
            { name: other, run: runOf(other), score: set.other },
          ])
          : el('div', { class: 'small' }, counted),
        el('div', { class: 'muted small' }, set.clips < set.reviewed ? `Only clips in both reports are counted. ${about}` : about),
      ];
    };
    ui.totalsComparison.table.replaceChildren(...(comparable
      ? [
        ...warnUnlike(runOf(model.BASELINE), runOf(other)),
        ...part('Swears added from videos', samples, 'Swears today’s filter found. This says nothing about ones it missed.'),
        ...part('Flags', flagged, 'You flag what went wrong, so these are mostly failures.'),
        ...part('Special cases', special, 'Clips you called noisy or hard to hear. They are in neither table above.'),
      ]
      : []));
  }

  function renderCuts() {
    const { judge, draft } = current();
    const touched = model.cutsToJudge(judge, draft.region);
    setText(ui.cutsHeading, touched.length > 1 ? `${touched.length} cuts to judge` : 'The cut to judge');
    ui.cutsHeading.hidden = touched.length === 0;
    ui.noCuts.hidden = touched.length > 0;
    keyed(
      ui.cutCards,
      touched,
      (index) => index,
      (index) => {
        const cut = judge.cuts[index];
        const verdicts = VERDICTS.map(([key, label]) => [key, button(label, () => judgeCut(index, key))]);
        return {
          verdicts,
          node: el(
            'section',
            { class: 'panel card', 'aria-label': `Cut at ${seconds(cut.start)}` },
            el(
              'div',
              { class: 'row' },
              el('strong', {}, cut.phrases.join(' + ') || cut.phrase),
              el('span', { class: 'muted small' },
                `${seconds(cut.start)} to ${seconds(cut.end)}, ${(cut.end - cut.start).toFixed(2)} s. ${cut.source === 'player' ? 'The player was making this cut.' : isSample(flag) ? 'Found by the filter.' : 'Found by the filter; the player may not have had it yet.'}`),
              el('span', { class: 'grow' }),
              button('Listen', () => listenTo(cut), 'plain', { title: 'From 1 s before the cut to 1 s after it' }),
            ),
            el('div', { class: 'row', role: 'group', 'aria-label': 'Verdict' }, ...verdicts.map(([, b]) => b)),
          ),
        };
      },
      ({ verdicts }, index) => {
        for (const [key, node] of verdicts) node.setAttribute('aria-pressed', String(draft.verdicts[index] === key));
      },
    );
  }

  function markCard({ id }) {
    const mark = () => model.findMark(current().draft, id);
    const error = el('div', { class: 'error small', role: 'alert', id: `error-${id}` });
    const phrase = el('input', {
      type: 'text', class: 'word-field', maxLength: 100, autocomplete: 'off', spellcheck: false,
      onfocus: () => current().chosen !== id && choose(id),
      oninput: () => change(model.setPhrase(current().draft, id, phrase.value), `phrase ${id}`),
    });
    const sides = ['start', 'end'].map((side) => {
      const refuse = (text) => {
        setText(error, text ?? '');
        input.setAttribute('aria-invalid', String(!!text));
      };
      const commit = () => {
        const value = model.parseTime(input.value);
        const { judge, draft } = current();
        const refusal = model.refuseMarkTime(judge, mark(), side, value);
        refuse(refusal);
        if (refusal) return;
        change(model.moveMarkEdge(judge, draft, id, side, value));
        input.value = seconds(mark()[side]);
      };
      const input = el('input', {
        type: 'text', class: 'time', inputMode: 'decimal', autocomplete: 'off', 'aria-describedby': `error-${id}`,
        onfocus: () => {
          if (current().chosen !== id) choose(id);
          input.select();
        },
        onchange: commit,
        onkeydown: (event) => {
          if (event.key !== 'Escape') return;
          input.value = seconds(mark()[side]);
          refuse(null);
        },
      });
      const accept = button('Accept', () => {
        change(model.acceptEdge(current().draft, id, side));
        // Not to a text field, where the keys that play and set edges would be off.
        play.focus();
      }, 'accept');
      const play = button('Play edge', () => playEdge(mark()[side]), 'plain', { title: 'From 0.3 s before it to 0.3 s after it' });
      const name = side === 'start' ? 'Start' : 'End';
      const group = el('div', { class: 'edge-group' }, el('label', { class: 'field' }, name, input), play, accept);
      return { side, name, input, accept, play, group, refuse };
    });
    const both = button('Accept both', () => {
      change(model.acceptEdge(current().draft, id));
      zoom.focus();
    }, 'accept');
    const zoom = button('Zoom to it', () => {
      const { start, end } = mark();
      setView(model.fitView(width(), current().judge.duration, start - 0.25, end + 0.25));
    });
    const remove = button('Remove', () => removeSwear(id));
    const about = el('div', { class: 'small' });
    const node = el(
      'section',
      { class: 'panel card swear', onpointerdown: () => current().chosen !== id && choose(id) },
      el('div', { class: 'row' }, el('label', { class: 'field' }, 'Word', phrase), both, el('span', { class: 'grow' }), zoom, remove),
      el('div', { class: 'row' }, ...sides.map((s) => s.group)),
      error,
      about,
    );
    return { node, phrase, sides, both, remove, about };
  }

  function renderMarks() {
    const { judge, draft, chosen } = current();
    // A card belongs to one flag's draft; ids start again with the next.
    if (ui.markCards.owner !== flag.id || ui.markCards.baseline !== current().baseline) {
      for (const holder of [ui.markCards, ui.cutCards]) {
        holder.kept?.clear();
        holder.replaceChildren();
      }
      ui.markCards.owner = flag.id;
      ui.markCards.baseline = current().baseline;
      renderCuts();
    }
    const live = model.liveMarks(judge, draft);
    ui.howTo.hidden = live.length === 0;
    keyed(ui.markCards, live, (mark) => mark.id, markCard, (parts, mark) => {
      const checked = mark.startSet && mark.endSet;
      parts.node.className = `panel card swear${checked ? '' : ' unset'}${mark.id === chosen ? ' chosen' : ''}`;
      parts.node.setAttribute('aria-label', `Swear: ${model.title(mark)}`);
      if (parts.phrase.value !== mark.phrase) parts.phrase.value = mark.phrase;
      for (const { side, name, input, accept, play, refuse } of parts.sides) {
        const time = mark[side];
        // What is being typed is left alone, unless the edge was moved some other way.
        if (parts[side] !== time || document.activeElement !== input) {
          if (parts[side] !== time || input.getAttribute('aria-invalid') !== 'true') input.value = seconds(time);
          if (parts[side] !== time) refuse(null);
        }
        parts[side] = time;
        // It stays when it is done with: were it to go, the fields after it would move
        // under the pointer.
        const set = mark[`${side}Set`];
        accept.disabled = set;
        setText(accept, set ? 'Checked' : 'Accept');
        accept.setAttribute('aria-label', `${set ? 'Checked' : 'Accept'}: the ${side} of ${model.title(mark)}`);
        play.setAttribute('aria-label', `Play the ${side} of ${model.title(mark)}`);
        play.disabled = audio.state !== 'ready';
        input.title = name;
      }
      parts.both.hidden = mark.startSet || mark.endSet;
      const lines = [];
      if (!checked) {
        lines.push(el('div', { class: 'warn' }, isSample(flag)
          ? 'Placed at the edges of the cut, which is wider than the swear. Move each edge to where the swear really is, or accept it if it is right.'
          : 'Placed by the filter’s own guess. Move each edge to where the swear really is, or accept it if it is right.'));
      }
      if (mark.onList === false) lines.push(el('div', { class: 'warn' }, 'Not on your Bad Words List. It is kept in this review but not scored, since the filter only looks for words on the list. To have it scored, add it to the list and save this review again.'));
      parts.about.replaceChildren(...lines);
      if (mark.cut === null && !checked) setText(lines[0], 'Placed at the playhead. Move each edge to where the swear really is, or accept it if it is right.');
    });
  }

  function renderAdd() {
    const { selection } = current();
    setText(ui.addHint, selection
      ? `Over the selection, ${seconds(selection.from)} to ${seconds(selection.to)}.`
      : 'At the playhead, or drag across the waveform first to say where.');
  }

  function renderSaving() {
    const { judge, draft, baseline } = current();
    const stops = model.blockers(judge, draft);
    ui.stopsHeading.hidden = ui.stops.hidden = stops.length === 0;
    ui.stops.replaceChildren(...stops.map((stop) => el('li', {}, button(stop.text, () => goTo(stop), 'link'))));
    setText(ui.claim, model.claim(judge, draft));
    const silent = flag.review?.outcome === 'silent_no_cut' && !model.isDirty(judge, draft, baseline);
    const doubt = silent ? null : model.doubt(flag.kind, judge, draft);
    ui.missing.hidden = !doubt;
    setText(ui.missing, doubt ?? '');
    const unchanged = flag.review?.outcome === 'marked' && !model.isDirty(judge, draft, baseline);
    ui.save.disabled = busy || stops.length > 0 || unchanged;
    // Kept as silent, there is nothing to save again, only something else to say instead.
    ui.save.className = silent ? 'save plain' : 'save';
    setText(ui.save, silent ? 'Save as a review instead' : unchanged ? 'Review saved' : flag.review ? 'Save changed review' : 'Save review');
  }

  /** Under the waveform: what to do next, and the buttons that do it. */
  function renderMarkBar() {
    const { judge, draft, baseline, chosen, selection } = current();
    const mark = model.liveMarks(judge, draft).find((m) => m.id === chosen);
    const [cut] = model.unjudged(judge, draft);
    const stops = model.blockers(judge, draft);
    const starts = '“Swear starts here”';
    const ends = '“Swear ends here”';
    const press = (what) => `press ${starts} where ${what} begins and ${ends} where it stops.`;
    // Several swears under one cut all start as the whole cut, so say which is being placed.
    const siblings = mark ? model.liveMarks(judge, draft).filter((m) => m.cut !== null && m.cut === mark.cut) : [];
    const placed = siblings.filter((m) => m.startSet && m.endSet).length;
    const which = mark && model.title(mark) + (siblings.length > 1 ? ` (${placed + 1} of ${siblings.length})` : '');
    let task;
    if (selection) task = 'You have dragged across part of the clip. Play plays just that.';
    else if (mark && !mark.startSet && !mark.endSet) task = `Play it, then ${press(which)}`;
    else if (mark && !mark.endSet) task = `Now press ${ends} where ${which} stops.`;
    else if (mark && !mark.startSet) task = `Now press ${starts} where ${which} begins.`;
    else if (!mark && cut !== undefined) {
      const { start, phrases, phrase } = judge.cuts[cut];
      task = phrases.length > 1
        ? `${phrases.length} swears under one cut, to mark one at a time. Play it, then ${press('the first')}`
        : `Play it, then ${press(`“${phrases[0] ?? phrase}” (near ${seconds(start)})`)}`;
    } else if (mark) {
      task = `${model.title(mark)} is marked: ${seconds(mark.start)} to ${seconds(mark.end)}, ${(mark.end - mark.start).toFixed(2)} s.`;
      if (stops.length > 0) task += ` ${stops[0].text}`;
    } else task = `If you hear a swear here, press ${starts} where it begins and ${ends} where it stops.`;
    setText(ui.markTask, task);
    ui.useSelection.hidden = !selection;
    ui.markStart.hidden = ui.markEnd.hidden = !!selection;
    ui.hearSwear.hidden = !!selection;
    ui.hearSwear.disabled = !mark || audio.state !== 'ready';
    const unchanged = flag.review?.outcome === 'marked' && !model.isDirty(judge, draft, baseline);
    ui.saveNext.disabled = busy || stops.length > 0 || unchanged;
    setText(ui.saveNext, unchanged ? 'Saved' : model.nextToReview(flags, flag.id) ? 'Save and next' : 'Save');
  }

  /** Takes the user to what a line under "Before you can save" is about. */
  function goTo({ cut, mark, side }) {
    if (cut !== undefined) {
      const { start, end } = current().judge.cuts[cut];
      show(start, end);
      const card = ui.cutCards.kept.get(cut);
      card.node.scrollIntoView({ block: 'nearest' });
      return card.verdicts[0][1].focus();
    }
    choose(mark);
    const found = model.findMark(current().draft, mark);
    show(found.start, found.end);
    const card = ui.markCards.kept.get(mark);
    card.node.scrollIntoView({ block: 'nearest' });
    (side === 'phrase' ? card.phrase : card.sides.find((s) => s.side === side).input).focus();
  }

  function renderNote() {
    const { note, savedNote } = current();
    const changed = note !== savedNote;
    ui.saveNote.disabled = busy || !changed;
    setText(ui.noteState, changed ? 'Not saved yet' : note ? 'Saved' : '');
    for (const { key, node } of ui.categories) {
      node.disabled = busy;
      node.setAttribute('aria-pressed', String((flag.category ?? '') === key));
    }
    setText(ui.categoryText, model.categoryText(flag));
  }

  function renderDetails() {
    if (!flag || !ui.details.open) return ui.detailsBody.replaceChildren();
    ui.detailsBody.replaceChildren(
      button('Copy as JSON', copyDetails),
      ...model.details(flag).flatMap(({ heading, rows }) => [
        el('h3', {}, heading),
        el('dl', {}, ...rows.flatMap(([name, value]) => [el('dt', {}, name), el('dd', {}, value)])),
      ]),
    );
  }

  async function copyDetails() {
    const text = JSON.stringify(model.withoutAnswers(flag), null, 2);
    try {
      await window.navigator.clipboard.writeText(text);
      say('Copied.');
    } catch {
      // A browser may refuse a page the clipboard; then the user can copy it by hand.
      const box = el('textarea', { readOnly: true, value: text, 'aria-label': 'The flag as JSON' });
      ui.detailsBody.append(box);
      box.focus();
      box.select();
      say('The browser would not copy it. It is selected below: press Ctrl+C.', { error: true });
    }
  }

  // --- Wiring -------------------------------------------------------------

  function pressKey(event) {
    if (event.key === 'Tab') byKeyboard = true;
    if (!current()?.draft || event.defaultPrevented || document.querySelector('dialog[open]')) return;
    const tagName = event.target?.tagName ?? '';
    const target = /^(INPUT|TEXTAREA|SELECT)$/.test(tagName)
      ? 'text'
      : byKeyboard && /^(BUTTON|A|SUMMARY)$/.test(tagName) ? 'button' : null;
    const what = model.shortcut({ key: event.key, ctrl: event.ctrlKey || event.metaKey, alt: event.altKey, target });
    if (!what) return;
    event.preventDefault();
    if (what === 'play') { if (!event.repeat) togglePlay(); }
    else if (what === 'undo') undo();
    else if (what === 'remove') { if (current().chosen !== null) removeSwear(current().chosen); }
    else if (what === 'slower') setSpeed(model.stepSpeed(speed, -1));
    else if (what === 'faster') setSpeed(model.stepSpeed(speed, 1));
    else edgeAtPlayhead(what);
  }

  async function start() {
    build();
    document.addEventListener('keydown', pressKey);
    document.addEventListener('pointerdown', () => (byKeyboard = false), true);
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState !== 'visible') return;
      // A report may have been made while the user was away making it.
      totals = { ...totals, key: null };
      refreshList();
      reread();
    });
    // Closed, or put by for the browser's back button, which would wake it as it was.
    window.addEventListener('pagehide', () => {
      if (adding) endAdding('Stopped when you left the page.');
      window.clearTimeout(pollTimer);
    });
    window.addEventListener('hashchange', () => open(model.flagIdFromHash(window.location.hash)));
    window.addEventListener('beforeunload', (event) => {
      if ([...work.keys()].some(unsaved)) event.preventDefault();
    });
    if (window.ResizeObserver) new window.ResizeObserver(() => flag && renderBoard()).observe(ui.wave);
    render();
    await Promise.all([refreshList(), open(model.flagIdFromHash(window.location.hash))]);
  }

  return { start, ended };
}

if (globalThis.document?.getElementById('review')) {
  let page = null;
  const player = createPlayer({
    createContext: () => new AudioContext(),
    onEnded: (at) => page.ended(at),
  });
  page = createReviewPage({
    document,
    window,
    root: document.getElementById('review'),
    api: createApi((...request) => fetch(...request)),
    player,
  });
  page.start();
}
