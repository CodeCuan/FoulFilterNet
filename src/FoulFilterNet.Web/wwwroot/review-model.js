// The review page's decisions, with no DOM, no audio and no network, so that Node
// can test them. review.js draws what this says and passes on what the user does;
// the design is docs/09-flag-review-plan.md, the server's contract is under F01 in
// docs/STATUS.md, and samples and variants are in docs/10-real-clips-plan.md.
//
// Every time here is in seconds from the clip's start, held to the millisecond.
//
// A *draft* is one review in progress. It is never changed in place: each function
// returns another, which is what makes undo and "is anything unsaved" simple.
//
//   region    the stretch being judged, {from, to}
//   verdicts  the verdict on a cut, by its index in judge.cuts
//   marks     the real swears: {id, phrase, start, end, startSet, endSet, cut, onList}
//             `cut` is the index of the cut it was prefilled for, null for a missed
//             swear; `startSet` and `endSet` say the user moved or accepted that edge
//   stash     marks put aside when their cut was called "not a swear", by cut index
//   sample    the record is a sample: marks start out at the cut's edges
//
// Two things always hold after a change: the region splits no cut (but where the
// limits do), and it holds every mark that will be saved.

/** The shortest swear that can be marked, seconds. */
export const MIN_MARK = 0.01;
/** The shortest stretch that can be judged, seconds. */
export const MIN_REGION = 0.1;
/** What an added swear starts out as, seconds. */
export const NEW_MARK = 0.4;
/** How far either side of an edge "play edge" plays, seconds. */
export const EDGE_REACH = 0.3;
/** One arrow key, and one with Shift, seconds. */
export const NUDGE = 0.01;
export const FINE_NUDGE = 0.001;
/** A cut's mute is faded inside its own span, so nothing outside it is altered. */
export const FADE = 0.003;
/** The closest zoom: half a millisecond to the pixel. */
export const MAX_PIXELS_PER_SECOND = 2000;

/** The server compares cuts to within this. */
const SAME = 0.002;
/** A heard word this far outside its cut still belongs to it. */
const WORD_SLACK = 0.3;

export const round = (seconds) => Math.round(seconds * 1000) / 1000;
export const clamp = (value, low, high) => Math.min(Math.max(value, low), high);
const overlaps = (a, from, to) => a.start < to && a.end > from;

// --- The draft -------------------------------------------------------------

/** What to start from: the saved review if there is one, or the server's default region. */
export function createDraft(flag) {
  const judge = flag.judge;
  if (!judge) return null;
  const saved = flag.review?.outcome === 'marked' ? flag.review : null;
  const draft = {
    region: span(saved?.region ?? judge.region),
    verdicts: {},
    marks: [],
    stash: {},
    sample: flag.kind === 'sample',
    nextId: 1,
  };
  if (!saved) return draft;

  judge.cuts.forEach((cut, index) => {
    const judged = saved.cuts.find(
      (other) => Math.abs(other.start - cut.start) <= SAME && Math.abs(other.end - cut.end) <= SAME,
    );
    if (judged) draft.verdicts[index] = judged.verdict;
  });
  for (const swear of saved.swears) {
    draft.marks.push({
      id: draft.nextId++,
      phrase: swear.phrase,
      start: swear.start,
      end: swear.end,
      startSet: true,
      endSet: true,
      cut: cutUnder(judge, draft.verdicts, swear),
      onList: swear.on_list,
    });
  }
  return draft;
}

const span = ([from, to]) => ({ from, to });

/** The cut kept as a swear that covers most of a saved swear, or null. */
function cutUnder(judge, verdicts, swear) {
  let best = null;
  let most = 0;
  judge.cuts.forEach((cut, index) => {
    const shared = Math.min(cut.end, swear.end) - Math.max(cut.start, swear.start);
    if (isSwear(verdicts[index]) && shared > most) {
      best = index;
      most = shared;
    }
  });
  return best;
}

const isSwear = (verdict) => verdict === 'good' || verdict === 'timing';

/** What a save would send, and what is still unconfirmed: what "unsaved" compares. */
const essence = (judge, draft) =>
  JSON.stringify([
    draft.region,
    draft.verdicts,
    liveMarks(judge, draft).map((m) => [m.phrase, m.start, m.end, m.startSet, m.endSet]),
  ]);

export const isDirty = (judge, draft, baseline) =>
  draft !== baseline && essence(judge, draft) !== essence(judge, baseline);

/** Indexes of the cuts that need a verdict: those the region touches. */
export function cutsToJudge(judge, region) {
  const touched = [];
  judge.cuts.forEach((cut, index) => {
    if (overlaps(cut, region.from, region.to)) touched.push(index);
  });
  return touched;
}

/**
 * The marks that count. One made for a cut goes quiet while the region leaves its
 * cut out, and is there again when the region takes it back in.
 */
export function liveMarks(judge, draft) {
  const touched = new Set(cutsToJudge(judge, draft.region));
  return draft.marks
    .filter((mark) => mark.cut === null || touched.has(mark.cut))
    .sort((a, b) => a.start - b.start || a.end - b.end || a.id - b.id);
}

// --- The region ------------------------------------------------------------

/** Grows a region until it splits no cut and holds every mark that counts. */
function settle(judge, draft) {
  const [low, high] = judge.limits;
  let { from, to } = draft.region;
  for (;;) {
    const before = { from, to };
    for (const cut of judge.cuts) {
      if (overlaps(cut, from, to)) {
        from = Math.min(from, cut.start);
        to = Math.max(to, cut.end);
      }
    }
    from = clamp(from, low, high);
    to = clamp(to, low, high);
    for (const mark of liveMarks(judge, { ...draft, region: { from, to } })) {
      from = Math.min(from, mark.start);
      to = Math.max(to, mark.end);
    }
    if (from === before.from && to === before.to) break;
  }
  return { ...draft, region: { from: round(from), to: round(to) } };
}

/**
 * Moves one edge of the region (`side` is 'from' or 'to'). An edge put inside a cut
 * goes to the cut's nearer side, or with `step` (-1 or 1, a nudge) on through it: a
 * nudge that snapped back would never get past.
 */
export function moveRegionEdge(judge, draft, side, value, step = 0) {
  const [low, high] = judge.limits;
  const other = side === 'from' ? draft.region.to : draft.region.from;
  let edge =
    side === 'from'
      ? clamp(value, low, Math.max(low, other - MIN_REGION))
      : clamp(value, Math.min(high, other + MIN_REGION), high);
  for (const cut of side === 'from' ? judge.cuts : [...judge.cuts].reverse()) {
    if (cut.start < edge && edge < cut.end) {
      const [near, far] = [Math.max(cut.start, low), Math.min(cut.end, high)];
      const up = step === 0 ? far - edge < edge - near : step > 0;
      edge = up ? far : near;
    }
  }
  // Snapping may have carried it over the other edge; then the cut is all there is.
  if (side === 'from' ? edge >= other : edge <= other) return draft;
  return settle(judge, { ...draft, region: { ...draft.region, [side]: round(edge) } });
}

// --- Verdicts and marks ----------------------------------------------------

const tokens = (text) => String(text ?? '').toLowerCase().match(/[a-z0-9']+/g) ?? [];

/** Whether the server would find a word in this at all. */
export const hasWord = (text) => tokens(text).length > 0;

/**
 * Where each phrase of a cut was heard, or null for one that no run of words spells.
 * Two of the same phrase take two runs, in order.
 */
export function wordTimes(judge, cut) {
  const near = judge.words.filter((w) => overlaps(w, cut.start - WORD_SLACK, cut.end + WORD_SLACK));
  const used = new Set();
  return cut.phrases.map((phrase) => {
    const wanted = tokens(phrase).join('');
    for (let first = 0; wanted && first < near.length; first++) {
      let heard = '';
      for (let last = first; last < near.length && !used.has(last); last++) {
        heard += tokens(near[last].text).join('');
        if (!heard || !wanted.startsWith(heard)) break;
        if (heard === wanted) {
          for (let i = first; i <= last; i++) used.add(i);
          return { start: near[first].start, end: near[last].end };
        }
      }
    }
    return null;
  });
}

/** Holds a prefilled stretch to the limits, or null when nothing of it is left. */
function within(judge, { start, end }) {
  const [low, high] = judge.limits;
  const held = { start: round(clamp(start, low, high)), end: round(clamp(end, low, high)) };
  return held.end - held.start >= MIN_MARK ? held : null;
}

function prefill(judge, draft, index) {
  const cut = judge.cuts[index];
  // Not where Whisper heard the word, for a sample: word times are what some ways of
  // cutting are made from, and an edge accepted there would favour them. A cut's own
  // edges are plainly too wide, so they get moved.
  const times = draft.sample ? [] : wordTimes(judge, cut);
  const marks = [...draft.marks];
  let nextId = draft.nextId;
  const phrases = cut.phrases.length > 0 ? cut.phrases : [''];
  phrases.forEach((phrase, i) => {
    // A swear the user had already marked here is that swear, not a second one.
    const known = marks.findIndex(
      (mark) =>
        mark.cut === null &&
        overlaps(mark, cut.start, cut.end) &&
        (tokens(mark.phrase).join(' ') === tokens(phrase).join(' ') || !hasWord(mark.phrase)),
    );
    if (known >= 0) {
      marks[known] = { ...marks[known], cut: index, phrase: marks[known].phrase || phrase };
      return;
    }
    const place = (times[i] && within(judge, times[i])) ?? within(judge, cut);
    if (place) {
      marks.push({
        id: nextId++, phrase, ...place, startSet: false, endSet: false, cut: index, onList: null,
      });
    }
  });
  return { ...draft, marks, nextId };
}

/** Judges a cut, and makes or puts aside the marks that go with the verdict. */
export function setVerdict(judge, draft, index, verdict) {
  const next = { ...draft, verdicts: { ...draft.verdicts, [index]: verdict } };
  const own = draft.marks.filter((mark) => mark.cut === index);
  if (!isSwear(verdict)) {
    if (own.length === 0) return next;
    return {
      ...next,
      marks: draft.marks.filter((mark) => mark.cut !== index),
      stash: { ...draft.stash, [index]: own },
    };
  }
  if (own.length > 0) return next;
  const { [index]: aside, ...stash } = draft.stash;
  return settle(
    judge,
    aside
      ? { ...next, stash, marks: [...draft.marks, ...aside] }
      : prefill(judge, next, index),
  );
}

/**
 * Adds a swear no cut was made for: over `selection` if there is one, whose edges the
 * user has then already placed, or else from the playhead. Returns the draft and its id.
 */
export function addMark(judge, draft, playhead, selection = null) {
  const [low, high] = judge.limits;
  const start = selection ? selection.from : clamp(playhead, low, high - NEW_MARK);
  const place = within(judge, { start, end: selection ? selection.to : start + NEW_MARK });
  if (!place) return null;
  const set = selection !== null;
  const mark = {
    id: draft.nextId, phrase: '', ...place, startSet: set, endSet: set, cut: null, onList: null,
  };
  return {
    id: mark.id,
    draft: settle(judge, { ...draft, marks: [...draft.marks, mark], nextId: draft.nextId + 1 }),
  };
}

const change = (draft, id, changes) => ({
  ...draft,
  marks: draft.marks.map((mark) => (mark.id === id ? { ...mark, ...changes } : mark)),
});

export const findMark = (draft, id) => draft.marks.find((mark) => mark.id === id) ?? null;

export const setPhrase = (draft, id, phrase) =>
  findMark(draft, id)?.phrase === phrase ? draft : change(draft, id, { phrase, onList: null });

export const removeMark = (draft, id) => ({
  ...draft,
  marks: draft.marks.filter((mark) => mark.id !== id),
});

/** Moves one edge ('start' or 'end') by hand, which confirms it; it stops at the other. */
export function moveMarkEdge(judge, draft, id, side, value) {
  const mark = findMark(draft, id);
  if (!mark) return draft;
  const [low, high] = judge.limits;
  const edge =
    side === 'start'
      ? clamp(value, low, mark.end - MIN_MARK)
      : clamp(value, mark.start + MIN_MARK, high);
  return settle(judge, change(draft, id, { [side]: round(edge), [`${side}Set`]: true }));
}

/**
 * `[` and `]`. Beyond the other edge, that one is pushed along and is a guess again:
 * someone marking a new swear by ear sets its start past where it was first put.
 */
export function setEdgeAtPlayhead(judge, draft, id, side, playhead) {
  const mark = findMark(draft, id);
  if (!mark) return draft;
  const [low, high] = judge.limits;
  const at = round(clamp(playhead, low, high));
  const length = mark.end - mark.start;
  if (side === 'start' && at > mark.end - MIN_MARK) {
    const start = Math.min(at, round(high - MIN_MARK));
    const end = round(Math.min(start + length, high));
    return settle(judge, change(draft, id, { start, end, startSet: true, endSet: false }));
  }
  if (side === 'end' && at < mark.start + MIN_MARK) {
    const end = Math.max(at, round(low + MIN_MARK));
    const start = round(Math.max(end - length, low));
    return settle(judge, change(draft, id, { start, end, startSet: false, endSet: true }));
  }
  return moveMarkEdge(judge, draft, id, side, at);
}

const isPlaced = (mark) => mark.startSet && mark.endSet;

/** Cuts in the region that have no verdict yet. */
export const unjudged = (judge, draft) =>
  cutsToJudge(judge, draft.region).filter((index) => !draft.verdicts[index]);

/** Judges a cut to be a swear cut badly, which is what placing its edges by hand says. */
function takeCut(judge, draft, index) {
  const next = setVerdict(judge, draft, index, 'timing');
  const own = next.marks.filter((mark) => mark.cut === index);
  const mark = own.find((m) => !isPlaced(m)) ?? own[0];
  return mark ? { draft: next, id: mark.id } : null;
}

const chosenMark = (judge, draft, id) => liveMarks(judge, draft).find((mark) => mark.id === id);

/**
 * Puts one edge of a swear at `time` with nothing asked first: of the one chosen, or
 * else of the nearest cut not judged yet, or else of a new one where there are none.
 * Returns the draft and the swear's id, or null when it cannot tell which is meant.
 */
export function placeEdge(judge, draft, chosen, side, time) {
  let found = chosenMark(judge, draft, chosen) ? { draft, id: chosen } : null;
  if (!found) {
    const away = (index) => Math.max(judge.cuts[index].start - time, time - judge.cuts[index].end, 0);
    const [nearest] = unjudged(judge, draft).sort((a, b) => away(a) - away(b));
    if (nearest !== undefined) found = takeCut(judge, draft, nearest);
    else if (liveMarks(judge, draft).length === 0) found = addMark(judge, draft, time);
  }
  return found && { draft: setEdgeAtPlayhead(judge, found.draft, found.id, side, time), id: found.id };
}

/**
 * Puts both edges of a swear at once. Null when `selection` is on no swear there is
 * already: then it is another one.
 */
export function placeSpan(judge, draft, chosen, selection) {
  const on = (span) => overlaps(span, selection.from, selection.to);
  const mark = chosenMark(judge, draft, chosen);
  let found = mark && (!isPlaced(mark) || on(mark)) ? { draft, id: chosen } : null;
  if (!found) {
    const index = unjudged(judge, draft).find((i) => on(judge.cuts[i]));
    if (index !== undefined) found = takeCut(judge, draft, index);
  }
  const place = within(judge, { start: selection.from, end: selection.to });
  if (!found || !place) return null;
  const placed = change(found.draft, found.id, { ...place, startSet: true, endSet: true });
  return { draft: settle(judge, placed), id: found.id };
}

/**
 * Which swear to go on to after placing an edge of `id`: that one until both are, then
 * another still to place. Null when what is left is a cut nobody has judged.
 */
export function nextToPlace(judge, draft, id) {
  const live = liveMarks(judge, draft);
  if (live.some((mark) => mark.id === id && !isPlaced(mark))) return id;
  const waiting = live.find((mark) => !isPlaced(mark));
  if (waiting) return waiting.id;
  return unjudged(judge, draft).length > 0 ? null : id;
}

/** Accepts an edge where it is, or both when no side is given. */
export function acceptEdge(draft, id, side = null) {
  return change(draft, id, {
    ...(side !== 'end' && { startSet: true }),
    ...(side !== 'start' && { endSet: true }),
  });
}

/** Reads a typed time: seconds, or minutes and seconds. Null when it is neither. */
export function parseTime(text) {
  const match = /^\s*(?:(\d{1,3}):)?(\d{1,5}(?:[.,]\d*)?|[.,]\d+)\s*s?\s*$/.exec(text);
  if (!match) return null;
  return round(Number(match[1] ?? 0) * 60 + Number(match[2].replace(',', '.')));
}

/** Why a typed time cannot be used for that edge of a mark, or null when it can. */
export function refuseMarkTime(judge, mark, side, value) {
  const [low, high] = judge.limits;
  if (value === null) return 'Type a time in seconds, such as 29.640.';
  if (value < low || value > high) {
    return `A swear can be marked from ${seconds(low)} to ${seconds(high)} s of this clip.`;
  }
  if (side === 'start' && value > mark.end - MIN_MARK) {
    return `The start has to be before the end (${seconds(mark.end)}). Move the end first.`;
  }
  if (side === 'end' && value < mark.start + MIN_MARK) {
    return `The end has to be after the start (${seconds(mark.start)}). Move the start first.`;
  }
  return null;
}

// --- Saving ----------------------------------------------------------------

/**
 * What stops a save, in the order the page shows it, each with what to go to:
 * `{text, cut}` or `{text, mark, side}`. The server checks less than this: not that a
 * cut called a swear has one marked, nor that prefilled edges were confirmed.
 */
export function blockers(judge, draft) {
  const found = [];
  const marks = liveMarks(judge, draft);
  for (const index of cutsToJudge(judge, draft.region)) {
    const cut = judge.cuts[index];
    const verdict = draft.verdicts[index];
    const name = `The cut at ${seconds(cut.start)}`;
    if (!verdict) {
      found.push({ cut: index, text: `${name} needs a verdict.` });
    } else if (
      isSwear(verdict) &&
      !marks.some((mark) => mark.cut === index || overlaps(mark, cut.start, cut.end))
    ) {
      found.push({
        cut: index,
        text: `${name} is said to be a swear, but none is marked for it. Mark it, or choose “Not a swear”.`,
      });
    } else if (verdict === 'not_a_swear') {
      const inside = marks.find((mark) => {
        const middle = (mark.start + mark.end) / 2;
        return cut.start <= middle && middle <= cut.end;
      });
      if (inside) {
        found.push({
          cut: index,
          text: `${name} is “Not a swear”, but ${title(inside)} is marked inside it. Remove the mark, or choose “Right swear”.`,
        });
      }
    }
  }
  for (const mark of marks) {
    if (!hasWord(mark.phrase)) {
      found.push({ mark: mark.id, side: 'phrase', text: `The swear at ${seconds(mark.start)} needs its word.` });
    }
    if (!mark.startSet || !mark.endSet) {
      const which = mark.startSet ? 'end' : mark.endSet ? 'start' : 'start and end';
      found.push({
        mark: mark.id,
        side: mark.startSet ? 'end' : 'start',
        text: `Check the ${which} of ${title(mark)}: move ${which === 'start and end' ? 'them' : 'it'}, or accept as right.`,
      });
    }
  }
  return found;
}

export const title = (mark) =>
  hasWord(mark.phrase) ? `“${mark.phrase.trim()}”` : `the swear at ${seconds(mark.start)}`;

/** The body of `PUT /flags/{id}/review`. */
export function reviewBody(judge, draft) {
  return {
    outcome: 'marked',
    region: [draft.region.from, draft.region.to],
    cuts: cutsToJudge(judge, draft.region).map((index) => ({
      start: judge.cuts[index].start,
      end: judge.cuts[index].end,
      verdict: draft.verdicts[index],
    })),
    swears: liveMarks(judge, draft).map((mark) => ({
      phrase: mark.phrase.trim(),
      start: mark.start,
      end: mark.end,
    })),
  };
}

/** What saving claims, in words: the part of a review that is easy to miss. */
export function claim(judge, draft) {
  const count = liveMarks(judge, draft).length;
  const stretch = `between ${seconds(draft.region.from)} and ${seconds(draft.region.to)}`;
  if (count === 0) return `Saving says there is no swear ${stretch}.`;
  return `Saving says the ${count === 1 ? 'swear marked is the only one' : `${count} swears marked are the only ones`} ${stretch}.`;
}

/** A review that can be saved but does not touch what was flagged: a word of doubt, or null. */
export function doubt(kind, judge, draft) {
  if (kind === 'sample') {
    return cutsToJudge(judge, draft.region).length > 0
      ? null
      : 'This clip was added for its cut, and no cut is in this stretch. Widen it to judge one.';
  }
  if (kind === 'missed') {
    return liveMarks(judge, draft).length > 0
      ? null
      : 'You flagged a missed swear, and none is marked. Add it above if you hear one.';
  }
  if (cutsToJudge(judge, draft.region).length > 0) return null;
  return judge.cuts.length > 0
    ? 'You flagged a bad cut, and no cut is in this stretch. Widen it to judge one.'
    : 'You flagged a bad cut, but none was being made here. If it only went silent, use “Stayed silent, but no cut here”.';
}

// --- The list --------------------------------------------------------------

/** Unreviewed first; within each, as the server sent them, newest first. */
export const sortFlags = (flags) => [
  ...flags.filter((flag) => !flag.reviewed),
  ...flags.filter((flag) => flag.reviewed),
];

export function stateOf(flag) {
  if (flag.reviewed) {
    return flag.outcome === 'silent_no_cut'
      ? { key: 'reviewed', text: 'reviewed: silent, no cut' }
      : { key: 'reviewed', text: 'reviewed' };
  }
  if (flag.clip_status === 'pending') return { key: 'pending', text: 'getting audio…' };
  if (flag.clip_status === 'failed') return { key: 'failed', text: 'no audio' };
  return { key: 'ready', text: 'to review' };
}

/** The unreviewed flag to offer after `id`: the next down the list, round to its top. */
export function nextToReview(flags, id) {
  const at = flags.findIndex((flag) => flag.id === id);
  const round = [...flags.slice(at + 1), ...flags.slice(0, Math.max(at, 0))];
  return round.find((flag) => !flag.reviewed && flag.clip_status === 'captured') ?? null;
}

const KINDS = { missed: 'Missed a swear', bad_cut: 'Bad cut', sample: 'Swear' };
export const kindName = (kind) => KINDS[kind] ?? 'Clip';

/** What kind of clip it can be said to be, as the server knows them; '' is an ordinary one. */
export const CATEGORIES = [
  { key: '', label: 'Ordinary' },
  { key: 'noisy', label: 'Noisy' },
  { key: 'hard_to_hear', label: 'Hard to hear' },
  { key: 'misheard', label: 'Misheard, not a swear' },
  { key: 'close_together', label: 'Swears close together' },
];

/** The server's `FlagCategories.IsSetAside`. */
const SET_ASIDE = ['noisy', 'hard_to_hear'];
export const isSpecial = (flag) => SET_ASIDE.includes(flag.category);

/** What the category of a clip does to the scores, for under the choice. */
export const categoryText = (flag) =>
  isSpecial(flag) ? 'A special case: scored by itself, not with the other clips.'
  : flag.category ? 'Scored with the other clips, and by itself as well.'
  : 'Scored with the other clips.';

/** A category's name for the list, or '' for an ordinary clip. */
export const categoryName = (category) =>
  category ? (CATEGORIES.find(({ key }) => key === category)?.label ?? category) : '';

const FLAG_ID = /^\d{8}-\d{6}-[0-9a-f]{8}$/;
export const flagIdFromHash = (hash) => {
  const id = hash.replace(/^#/, '');
  return FLAG_ID.test(id) ? id : null;
};

/** The URL if it is a YouTube page over https, else null: it came from a record on disk. */
export function safeLink(url) {
  if (typeof url !== 'string') return null;
  try {
    const parsed = new URL(url);
    return parsed.origin === 'https://www.youtube.com' && !parsed.username && !parsed.password
      ? parsed.href
      : null;
  } catch {
    return null;
  }
}

/** How long to wait before the `attempt`th poll, ms: quick at first, never a hammering. */
export const pollDelay = (attempt) => Math.min(2000 * 1.5 ** attempt, 15000);

// --- Times and places ------------------------------------------------------

export const seconds = (value) => value.toFixed(3);

/** A place in the video, as YouTube writes it: 14:07, 1:02:03. */
export function clock(value) {
  const whole = Math.max(0, Math.floor(value));
  const pad = (n) => String(n).padStart(2, '0');
  const [h, m, s] = [Math.floor(whole / 3600), Math.floor(whole / 60) % 60, whole % 60];
  return h > 0 ? `${h}:${pad(m)}:${pad(s)}` : `${m}:${pad(s)}`;
}

// A view is what part of the clip the waveform shows: {from, scale, width, duration},
// `scale` in pixels to the second and `width` in pixels.

const holdView = (view) => {
  const least = view.width / view.duration;
  const scale = clamp(view.scale, least, Math.max(least, MAX_PIXELS_PER_SECOND));
  const from = clamp(view.from, 0, Math.max(0, view.duration - view.width / scale));
  return { ...view, scale, from };
};

export const timeToX = (view, time) => (time - view.from) * view.scale;
export const xToTime = (view, x) => clamp(view.from + x / view.scale, 0, view.duration);
export const viewEnd = (view) => view.from + view.width / view.scale;

/** A view of `from` to `to` with a little room either side. */
export function fitView(width, duration, from, to) {
  const room = Math.max((to - from) * 0.06, 0.05);
  const scale = width / (to - from + 2 * room);
  return holdView({ width, duration, scale, from: from - room });
}

/** Zooms with the time under `x` staying under it. */
export function zoomAt(view, factor, x) {
  const { scale } = holdView({ ...view, scale: view.scale * factor });
  return holdView({ ...view, scale, from: view.from + x / view.scale - x / scale });
}

export const panBy = (view, pixels) => holdView({ ...view, from: view.from + pixels / view.scale });
export const resizeView = (view, width) => holdView({ ...view, width });

/** Turns the page only when `time` is off it. */
export function follow(view, time) {
  if (time >= view.from && time <= viewEnd(view)) return view;
  return holdView({ ...view, from: time - (view.width / view.scale) * 0.1 });
}

export function centreOn(view, time) {
  return holdView({ ...view, from: time - view.width / view.scale / 2 });
}

/** Where to rule the axis: round numbers at least `gap` pixels apart. */
export function ticks(view, gap = 80) {
  const steps = [0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 30, 60];
  const step = steps.find((s) => s * view.scale >= gap) ?? 60;
  const places = step >= 1 ? 0 : step >= 0.1 ? 1 : step >= 0.01 ? 2 : 3;
  const found = [];
  for (let n = Math.ceil(view.from / step - 1e-9); n * step <= viewEnd(view) + 1e-9; n++) {
    found.push({ time: round(n * step), label: (n * step).toFixed(places) });
  }
  return found;
}

/** Puts labels in `lanes` rows, leaving out those with no room. Items carry `x` and `width`. */
export function layLabels(items, lanes) {
  const ends = new Array(lanes).fill(-Infinity);
  const placed = [];
  for (const item of items) {
    const lane = ends.findIndex((end) => end <= item.x);
    if (lane < 0) continue;
    ends[lane] = item.x + item.width + 6;
    placed.push({ ...item, lane });
  }
  return placed;
}

/** The parts of the clip the filter had not heard. */
export function uncovered(judge) {
  const gaps = [];
  let at = 0;
  for (const [from, to] of [...judge.coverage].sort((a, b) => a[0] - b[0])) {
    if (from - at > SAME) gaps.push({ from: at, to: from });
    at = Math.max(at, to);
  }
  if (judge.duration - at > SAME) gaps.push({ from: at, to: judge.duration });
  return gaps;
}

/** The lowest and highest sample under each of `columns` pixels, as [low, high, low, …]. */
export function peaks(samples, rate, view, columns) {
  const out = new Float32Array(columns * 2);
  const step = rate / view.scale;
  const first = view.from * rate;
  for (let column = 0; column < columns; column++) {
    const from = Math.floor(first + column * step);
    // One sample over the edge, so a line drawn at the closest zoom has no gaps.
    const to = Math.min(Math.floor(first + (column + 1) * step) + 1, samples.length);
    let low = Infinity;
    let high = -Infinity;
    for (let i = Math.max(from, 0); i < to; i++) {
      if (samples[i] < low) low = samples[i];
      if (samples[i] > high) high = samples[i];
    }
    if (low <= high) {
      out[column * 2] = low;
      out[column * 2 + 1] = high;
    }
  }
  return out;
}

// --- Playing ---------------------------------------------------------------

/** Stretches in order, those that meet made one. */
function union(spans) {
  const merged = [];
  for (const { start, end } of [...spans].sort((a, b) => a.start - b.start)) {
    const last = merged.at(-1);
    if (last && start <= last.end) last.end = Math.max(last.end, end);
    else merged.push({ start, end });
  }
  return merged;
}

/**
 * What is muted in each way of listening: 'original', 'cut', 'marked', or a variant's
 * `variantMode`.
 */
export function mutedSpans(judge, draft, mode, variants = []) {
  if (mode === 'cut') return union(judge.cuts);
  if (mode === 'marked') return union(liveMarks(judge, draft));
  return union(variants.find((variant) => variantMode(variant.name) === mode)?.cuts ?? []);
}

/**
 * The gain over a stretch: its value at `from`, then points on straight lines, all in
 * clip time.
 */
export function gainSchedule(spans, from, to) {
  const gain = (time) => {
    const muted = spans.find((s) => s.start < time && time < s.end);
    if (!muted) return 1;
    const fade = Math.min(FADE, (muted.end - muted.start) / 2);
    return clamp(1 - Math.min(time - muted.start, muted.end - time) / fade, 0, 1);
  };
  const points = [];
  for (const { start, end } of spans) {
    if (end <= from || start >= to) continue;
    const fade = Math.min(FADE, (end - start) / 2);
    points.push(
      { time: start, value: 1 },
      { time: start + fade, value: 0 },
      { time: end - fade, value: 0 },
      { time: end, value: 1 },
    );
  }
  return { initial: gain(from), points: points.filter((p) => p.time > from && p.time <= to) };
}

/**
 * What Play plays. A selection, if there is one; otherwise on from the playhead to the
 * region's end; from its start again once there; and to the clip's end if the user has
 * put the playhead beyond it.
 */
export function playRange(playhead, region, duration, selection = null) {
  const near = 0.005;
  if (selection) {
    const inside = playhead >= selection.from && playhead < selection.to - near;
    return { from: inside ? playhead : selection.from, to: selection.to };
  }
  if (playhead < region.to - near) return { from: playhead, to: region.to };
  if (playhead <= region.to + near || playhead >= duration - near) return { ...region };
  return { from: playhead, to: duration };
}

export const edgeRange = (time, duration) => ({
  from: Math.max(0, time - EDGE_REACH),
  to: Math.min(duration, time + EDGE_REACH),
});

// --- Keys ------------------------------------------------------------------

/**
 * What a key does, or null to leave it alone. `target` is 'text' in a field, 'button'
 * on a control reached with the keyboard, whose own space and Enter must work.
 */
export function shortcut({ key, ctrl = false, alt = false, target = null }) {
  if (target === 'text' || alt) return null;
  if (ctrl) return key.toLowerCase() === 'z' ? 'undo' : null;
  if (key === ' ') return target === 'button' ? null : 'play';
  if (key === '[') return 'start';
  if (key === ']') return 'end';
  if (key === ',') return 'slower';
  if (key === '.') return 'faster';
  if (key === 'Delete') return 'remove';
  return null;
}

/** How fast a clip can be played, and what each is called. */
export const SPEEDS = [
  { rate: 0.25, label: '¼×', name: 'Quarter speed' },
  { rate: 0.5, label: '½×', name: 'Half speed' },
  { rate: 0.75, label: '¾×', name: 'Three quarter speed' },
  { rate: 1, label: '1×', name: 'Full speed' },
];

/** The next speed up (`by` 1) or down (-1), or the same at the end. */
export const stepSpeed = (rate, by) =>
  SPEEDS[clamp(SPEEDS.findIndex((speed) => speed.rate === rate) + by, 0, SPEEDS.length - 1)].rate;

/** How far a key moves the focused edge, seconds; 0 when it does not. */
export function nudgeFor({ key, shift = false }) {
  const by = shift ? FINE_NUDGE : NUDGE;
  if (key === 'ArrowLeft' || key === 'ArrowDown') return -by;
  if (key === 'ArrowRight' || key === 'ArrowUp') return by;
  if (key === 'PageDown') return -0.1;
  if (key === 'PageUp') return 0.1;
  return 0;
}

// --- Other ways of cutting -------------------------------------------------
//
// A *variant* is what one evaluator report cuts in a clip: {name, run, cuts}. They are
// compared with the saved marks and with each other, never with the player's own cuts:
// those came from another transcription, whose word times differ for other reasons.

/** The report the others are compared with. */
export const BASELINE = 'baseline';

export const variantMode = (name) => `variant ${name}`;

/** A report's name as it is shown. */
export function variantName(name) {
  if (name === 'profiles') return 'Word profiles';
  const spaced = name.replaceAll('-', ' ').trim() || name;
  return spaced[0].toUpperCase() + spaced.slice(1);
}

/** What a report was made with, for beside its name; '' when it does not say. */
export function runText(run) {
  const made = run?.started_at ? new Date(run.started_at) : null;
  const when = made && !Number.isNaN(made.getTime()) ? made.toLocaleString() : run?.started_at;
  return [run?.model, run?.padding, when].filter(Boolean).join(', ');
}

/** How far apart two runs over the same clips may start, ms; the second only cuts anew. */
const RUNS_APART = 3 * 60 * 60 * 1000;

/**
 * Why two reports may differ by more than what is being tried, or ''. Not for padding,
 * which may be the very thing, nor for what a report does not say.
 */
export function unlikeText(a, b) {
  const reasons = [];
  if (a?.model && b?.model && a.model !== b.model) reasons.push('different models');
  // NaN, when either is no time, is not more than anything.
  if (a?.started_at && b?.started_at && Math.abs(new Date(a.started_at) - new Date(b.started_at)) > RUNS_APART) {
    reasons.push('hours apart');
  }
  return reasons.length > 0
    ? `These two reports were not made alike: ${reasons.join(', and ')}. Make both again before trusting the difference.`
    : '';
}

const isMarked = (flag) => flag.review?.outcome === 'marked';

/**
 * The variants the user may be shown: none until the clip has its marks. Seeing where
 * another way of cutting puts an edge would put it in the user's mind too.
 */
export const variantsToShow = (flag) => (isMarked(flag) ? (flag.variants ?? []) : []);

/** The record as it may be shown and copied: without variants that may not be seen yet. */
export const withoutAnswers = (flag) => ({ ...flag, variants: variantsToShow(flag) });

const lengthOf = (spans) => spans.reduce((sum, { start, end }) => sum + end - start, 0);
const clipTo = (spans, from, to) =>
  spans
    .filter((span) => overlaps(span, from, to))
    .map(({ start, end }) => ({ start: Math.max(start, from), end: Math.min(end, to) }));

/**
 * How `cuts` do against a saved review, within its region:
 *
 *   marks    real swears, those on the list: the evaluator cannot score the others either
 *   covered  of those, how many one cut holds whole
 *   leak     seconds of them left to be heard, and `worst`, the most of any one
 *   extra    seconds cut and not marked
 *   wrong    cuts that touch no mark
 *
 * A cut over a swear on no list is neither extra nor wrong: it is a swear all the same. The
 * evaluator, which is never told of that swear, would still call the cut a false positive.
 *
 * A cut centred outside the region is not counted as wrong, as in the evaluator: it may
 * be for a swear out there that nobody judged. Its part inside is still `extra`.
 */
export function score(review, cuts) {
  const [from, to] = review.region;
  const swears = review.swears;
  const marks = swears.filter((swear) => swear.on_list);
  const muted = union(clipTo(cuts, from, to));
  const result = { marks: marks.length, covered: 0, leak: 0, worst: 0, extra: 0, wrong: 0 };
  for (const mark of marks) {
    // To the millisecond, which is what times are kept to: 0.1 + 0.2 must not leak.
    if (cuts.some((cut) => round(mark.start - cut.start) >= 0 && round(cut.end - mark.end) >= 0)) {
      result.covered++;
    }
    const heard = round(mark.end - mark.start - lengthOf(clipTo(muted, mark.start, mark.end)));
    result.leak += heard;
    result.worst = Math.max(result.worst, heard);
  }
  const wanted = union(swears);
  const needed = wanted.reduce((sum, mark) => sum + lengthOf(clipTo(muted, mark.start, mark.end)), 0);
  result.leak = round(result.leak);
  result.extra = round(lengthOf(muted) - needed);
  result.wrong = cuts.filter((cut) => {
    const middle = (cut.start + cut.end) / 2;
    return from <= middle && middle <= to && !swears.some((swear) => overlaps(swear, cut.start, cut.end));
  }).length;
  return result;
}

const add = (a, b) => ({
  marks: a.marks + b.marks,
  covered: a.covered + b.covered,
  leak: round(a.leak + b.leak),
  worst: Math.max(a.worst, b.worst),
  extra: round(a.extra + b.extra),
  wrong: a.wrong + b.wrong,
});

const named = (flag, name) => (flag.variants ?? []).find((variant) => variant.name === name);

/** The names of what can be compared with the baseline, over these records. */
export const otherVariants = (flags) =>
  [...new Set(flags.flatMap((flag) => variantsToShow(flag).map(({ name }) => name)))]
    .filter((name) => name !== BASELINE)
    .sort();

/**
 * The baseline and one other over the reviewed clips that both reports have: `clips` of
 * `reviewed`. Clips kept as "silent, no cut" have no marks and are not among them.
 */
function total(flags, name) {
  const reviewed = flags.filter(isMarked);
  const both = reviewed.filter((flag) => named(flag, BASELINE) && named(flag, name));
  const sum = (which) =>
    both
      .map((flag) => score(flag.review, named(flag, which).cuts))
      .reduce(add, { marks: 0, covered: 0, leak: 0, worst: 0, extra: 0, wrong: 0 });
  return { clips: both.length, reviewed: reviewed.length, baseline: sum(BASELINE), other: sum(name) };
}

/**
 * Samples and flags apart: flags are mostly failures, for that is why they were made. The
 * special cases apart from both, so that audio nobody could cut well decides nothing.
 */
export const totals = (flags, name) => ({
  samples: total(flags.filter((flag) => !isSpecial(flag) && flag.kind === 'sample'), name),
  flags: total(flags.filter((flag) => !isSpecial(flag) && flag.kind !== 'sample'), name),
  special: total(flags.filter(isSpecial), name),
});

/** A score as the cells of a row. */
export const scoreCells = ({ marks, covered, leak, worst, extra, wrong }) => [
  marks === 0 ? 'no swears' : `${covered} of ${marks}`,
  marks > 1 && leak > 0 ? `${seconds(leak)} s, worst ${seconds(worst)} s` : `${seconds(leak)} s`,
  `${seconds(extra)} s`,
  String(wrong),
];

// --- Adding swears from a video --------------------------------------------

/** The most swears that can be asked for at once; the server's limit. */
export const MAX_SAMPLES = 50;

/** How often to ask how many swears there are, ms. */
export const SAMPLE_POLL = 3000;

/**
 * How often to keep the video's Watch Session going, ms. Seldom, as it moves the session's one
 * playhead to the start, from under whoever has opened the video since.
 */
export const SAMPLE_BEAT = 45_000;

/** How long a Watch Session at work outlives its last heartbeat, ms: the server's IdleTimeout. */
export const SESSION_IDLE = 120_000;

const VIDEO_ID = /^[A-Za-z0-9_-]{11}$/;

/** The video's id in a YouTube link, or in what was typed on its own; else null. */
export function videoIdFrom(text) {
  const typed = text.trim();
  if (VIDEO_ID.test(typed)) return typed;
  let url;
  try {
    url = new URL(/^https?:\/\//i.test(typed) ? typed : `https://${typed}`);
  } catch {
    return null;
  }
  const host = url.hostname.replace(/^(www|m|music)\./, '');
  const [, first, second] = url.pathname.split('/');
  const id =
    host === 'youtu.be' ? first
    : host !== 'youtube.com' ? null
    : first === 'watch' ? url.searchParams.get('v')
    : ['shorts', 'live', 'embed'].includes(first) ? second
    : null;
  return id && VIDEO_ID.test(id) ? id : null;
}

/** Reads how many are wanted, or null when it is not a number the server takes. */
export function parseCount(text) {
  const count = /^\s*\d{1,3}\s*$/.test(text) ? Number(text) : 0;
  return count >= 1 && count <= MAX_SAMPLES ? count : null;
}

/** Whether a Watch Session is still at work, and so someone may be watching. */
export const isWorking = (session) =>
  ['queued', 'fetching', 'preparing', 'transcribing'].includes(session?.state);

/** Whether it stopped without a result, for a reason that asking for the swears will give. */
export const hasFailed = (session) => ['failed', 'unsupported'].includes(session?.state);

/** What is said meanwhile; `theirs` when the session is someone else's. */
export const waitingText = ({ heard, wanted }, theirs) =>
  theirs
    ? `This video is already being filtered, so this waits for that: heard ${heard} of ${wanted}. It can stay at ${heard} until nearly all of it is heard.`
    : `Listening… heard ${heard} of ${wanted}`;

/** What came of asking for `wanted` swears, once there is an answer. */
export function addedText({ heard, wanted, ids }) {
  const swears = (n) => (n === 1 ? '1 swear' : `${n} swears`);
  if (ids.length === 0) return 'All of it has been heard, and there is no swear in it you do not have already.';
  const made = `Added ${swears(heard)} in ${ids.length === 1 ? '1 clip' : `${ids.length} clips`}.`;
  return heard < wanted ? `${made} That is all there are.` : made;
}

// --- Details ---------------------------------------------------------------

const words = (key) => key.replaceAll('_', ' ');

/** Everything a flag's record holds, as sections of [name, value] text. */
export function details(flag) {
  const line = (value) => {
    if (value === null || value === undefined || value === '') return '–';
    if (typeof value !== 'object') return String(value);
    if (Array.isArray(value)) {
      if (value.length === 0) return 'none';
      return value.every((v) => typeof v === 'number')
        ? value.join(' to ')
        : value.map(line).join('\n');
    }
    const { start, end, ...rest } = value;
    const others = Object.values(rest).map(line).join('  ');
    return start === undefined ? others : `${start} to ${end}  ${others}`;
  };
  const rows = (object) =>
    object ? Object.entries(object).map(([key, value]) => [words(key), line(value)]) : [['', 'not recorded']];
  const { video, clip, player, player_cuts, analysis, configuration, review, judge, variants, sample, ...own } = flag;
  if (sample) own.sample = [sample.from, sample.to];
  return [
    ['Flag', rows(own)],
    ['Player when flagged', rows(player)],
    ['Cuts the player was making (video time)', rows(player_cuts)],
    ['What the filter had heard (video time)', rows(analysis)],
    ['Settings', rows(configuration)],
    ['Video', rows(video)],
    ['Audio clip', rows(clip)],
    ['Saved review (clip time)', rows(review)],
  ].map(([heading, body]) => ({ heading, rows: body }));
}
