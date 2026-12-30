import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import * as m from '../../../src/FoulFilterNet.Web/wwwroot/review-model.js';
import { flag, judge, stored } from './samples.js';

const near = (actual, expected, slack = 1e-6) =>
  assert.ok(Math.abs(actual - expected) <= slack, `${actual} is not ${expected}`);
const fresh = (j = judge()) => m.createDraft(flag({ judge: j }));
const texts = (j, draft) => m.blockers(j, draft).map((b) => b.text).join('\n');

describe('a new draft', () => {
  it('takes the default region', () => assert.deepEqual(fresh().region, { from: 23.5, to: 30.51 }));
  it('marks nothing', () => assert.deepEqual(fresh().marks, []));
  it('is null until there is something to judge', () =>
    assert.equal(m.createDraft(flag({ judge: null })), null));
});

describe('which cuts need a verdict', () => {
  const j = judge();
  it('are those the region touches', () => assert.deepEqual(m.cutsToJudge(j, fresh().region), [0, 1]));
  it('do not include one that only meets its edge', () =>
    assert.deepEqual(m.cutsToJudge(j, { from: 28.4, to: 29.51 }), []));
  it('grow with the region', () =>
    assert.deepEqual(m.cutsToJudge(j, m.moveRegionEdge(j, fresh(), 'to', 42).region), [0, 1, 2]));
});

describe('moving the region', () => {
  const j = judge();
  it('stops at the limits', () => assert.equal(m.moveRegionEdge(j, fresh(), 'from', -5).region.from, 3));
  it('goes to the nearer side of a cut', () => {
    assert.equal(m.moveRegionEdge(j, fresh(), 'from', 27.6).region.from, 27.4);
    assert.equal(m.moveRegionEdge(j, fresh(), 'from', 28.2).region.from, 28.4);
    assert.equal(m.moveRegionEdge(j, fresh(), 'to', 29.6).region.to, 29.51);
  });
  it('lets a nudge through a cut, either way', () => {
    const at = m.moveRegionEdge(j, fresh(), 'from', 27.4);
    const through = m.moveRegionEdge(j, at, 'from', 27.41, 1);
    assert.equal(through.region.from, 28.4);
    assert.equal(m.moveRegionEdge(j, through, 'from', 28.39, -1).region.from, 27.4);
  });
  it('never crosses the other edge', () => {
    const { from, to } = m.moveRegionEdge(j, fresh(), 'from', 45).region;
    assert.ok(from < to);
  });
  it('holds an added swear', () => {
    const { draft } = m.addMark(j, fresh(), 24);
    assert.equal(m.moveRegionEdge(j, draft, 'from', 26).region.from, 24);
  });
  it('leaves out a cut with its marks, and takes them back', () => {
    const marked = m.setVerdict(j, fresh(), 0, 'good');
    const without = m.moveRegionEdge(j, marked, 'from', 29);
    assert.equal(m.liveMarks(j, without).length, 0);
    assert.equal(m.liveMarks(j, m.moveRegionEdge(j, without, 'from', 27)).length, 1);
  });
  it('settles when a limit splits a cut', () => {
    const split = judge({ cuts: [{ start: 46, end: 48, phrase: 'a', phrases: ['a'] }] });
    assert.equal(m.moveRegionEdge(split, fresh(split), 'to', 46.9).region.to, 47);
  });
});

describe('a verdict', () => {
  const j = judge();
  it('marks the word where it was heard', () => {
    const [mark] = m.setVerdict(j, fresh(), 0, 'timing').marks;
    assert.deepEqual([mark.phrase, mark.start, mark.end], ['damn', 27.62, 28.11]);
  });
  it('leaves both edges unconfirmed', () => {
    const [mark] = m.setVerdict(j, fresh(), 0, 'good').marks;
    assert.deepEqual([mark.startSet, mark.endSet], [false, false]);
  });
  it('falls back to the cut when the word was not heard', () => {
    const [mark] = m.setVerdict(j, fresh(), 1, 'good').marks;
    assert.deepEqual([mark.start, mark.end], [29.51, 30.51]);
  });
  it('marks nothing for what is not a swear', () =>
    assert.deepEqual(m.setVerdict(j, fresh(), 0, 'not_a_swear').marks, []));
  it('keeps the marks between the two that mean a swear', () => {
    const good = m.moveMarkEdge(j, m.setVerdict(j, fresh(), 0, 'good'), 1, 'start', 27.7);
    assert.deepEqual(m.setVerdict(j, good, 0, 'timing').marks, good.marks);
  });
  it('gives moved marks back after a slip to "not a swear"', () => {
    const moved = m.moveMarkEdge(j, m.setVerdict(j, fresh(), 0, 'good'), 1, 'start', 27.7);
    const back = m.setVerdict(j, m.setVerdict(j, moved, 0, 'not_a_swear'), 0, 'good');
    assert.deepEqual(back.marks, moved.marks);
  });
  it('adopts a swear already marked there', () => {
    const { draft } = m.addMark(j, fresh(), 0, { from: 27.6, to: 28.1 });
    const judged = m.setVerdict(j, m.setPhrase(draft, 1, 'Damn'), 0, 'good');
    assert.deepEqual(judged.marks.map((mark) => [mark.start, mark.cut]), [[27.6, 0]]);
  });
});

describe('a merged cut', () => {
  const j = judge({
    cuts: [{ start: 27, end: 30, phrase: 'go to hell+damn+damn', phrases: ['go to hell', 'damn', 'damn'] }],
    words: [
      { text: ' go', start: 27.1, end: 27.3 }, { text: ' to', start: 27.3, end: 27.4 },
      { text: ' Hell!', start: 27.4, end: 27.8 }, { text: ' damn', start: 28, end: 28.4 },
      { text: ' damn.', start: 29, end: 29.4 },
    ],
  });
  it('gets a mark for each phrase, each at its own words', () =>
    assert.deepEqual(
      m.setVerdict(j, fresh(j), 0, 'good').marks.map((mark) => [mark.phrase, mark.start, mark.end]),
      [['go to hell', 27.1, 27.8], ['damn', 28, 28.4], ['damn', 29, 29.4]],
    ));
  it('does not take part of a word for the phrase', () =>
    assert.deepEqual(
      m.wordTimes({ words: [{ text: 'damnation', start: 1, end: 2 }] }, { start: 1, end: 2, phrases: ['damn'] }),
      [null],
    ));
});

describe('marks', () => {
  const j = judge();
  const marked = m.setVerdict(j, fresh(), 0, 'good');
  it('are confirmed one edge at a time by moving', () => {
    const [mark] = m.moveMarkEdge(j, marked, 1, 'end', 28.2).marks;
    assert.deepEqual([mark.end, mark.startSet, mark.endSet], [28.2, false, true]);
  });
  it('are confirmed by accepting an edge, or both', () => {
    assert.equal(m.acceptEdge(marked, 1, 'start').marks[0].endSet, false);
    assert.equal(m.acceptEdge(marked, 1, 'end').marks[0].endSet, true);
    assert.equal(m.acceptEdge(marked, 1).marks[0].startSet, true);
  });
  it('cannot be turned inside out', () =>
    assert.equal(m.moveMarkEdge(j, marked, 1, 'start', 99).marks[0].start, 28.1));
  it('stay inside the limits', () =>
    assert.equal(m.moveMarkEdge(j, marked, 1, 'start', 0).marks[0].start, 3));
  it('push the region out', () =>
    assert.equal(m.moveMarkEdge(j, marked, 1, 'start', 20).region.from, 20));
  it('added at the playhead are guesses; over a selection they are not', () => {
    assert.equal(m.addMark(j, fresh(), 25).draft.marks[0].startSet, false);
    assert.equal(m.addMark(j, fresh(), 25, { from: 25, to: 26 }).draft.marks[0].startSet, true);
  });
  it('are not added where nothing may be marked', () =>
    assert.equal(m.addMark(j, fresh(), 0, { from: 0, to: 2 }), null));
  it('are pushed along by [ past the end, whose place is a guess again', () => {
    const [mark] = m.setEdgeAtPlayhead(j, m.acceptEdge(marked, 1), 1, 'start', 29).marks;
    assert.deepEqual([mark.start, mark.end, mark.startSet, mark.endSet], [29, 29.49, true, false]);
  });
  it('are pushed back by ] before the start', () => {
    const [mark] = m.setEdgeAtPlayhead(j, m.acceptEdge(marked, 1), 1, 'end', 27).marks;
    assert.deepEqual([mark.start, mark.end, mark.startSet, mark.endSet], [26.51, 27, false, true]);
  });
  it('forget that a word was off the list when it changes', () => {
    const off = { ...marked, marks: [{ ...marked.marks[0], onList: false }] };
    assert.equal(m.setPhrase(off, 1, 'heck').marks[0].onList, null);
  });
});

describe('a typed time', () => {
  const j = judge();
  const mark = { start: 27.62, end: 28.11 };
  it('is seconds, or minutes and seconds', () =>
    assert.deepEqual(['29.64', ' 29,64 s', '0:29.640', '.5', ''].map(m.parseTime), [29.64, 29.64, 29.64, 0.5, null]));
  it('is refused with a reason', () => {
    assert.match(m.refuseMarkTime(j, mark, 'start', null), /seconds/);
    assert.match(m.refuseMarkTime(j, mark, 'start', 1), /from 3\.000 to 47\.000/);
    assert.match(m.refuseMarkTime(j, mark, 'start', 28.2), /before the end/);
    assert.match(m.refuseMarkTime(j, mark, 'end', 27), /after the start/);
    assert.equal(m.refuseMarkTime(j, mark, 'end', 28.2), null);
  });
});

describe('what stops a save', () => {
  const j = judge();
  const judged = m.setVerdict(j, m.setVerdict(j, fresh(), 0, 'good'), 1, 'not_a_swear');
  it('is a cut with no verdict', () =>
    assert.deepEqual(m.blockers(j, fresh()).map((b) => b.cut), [0, 1]));
  it('is an edge nobody confirmed', () => assert.match(texts(j, judged), /start and end of “damn”/));
  it('is only the edge that is left', () =>
    assert.match(texts(j, m.acceptEdge(judged, 1, 'start')), /Check the end of/));
  it('is a swear without its word', () =>
    assert.match(texts(j, m.setPhrase(m.acceptEdge(judged, 1), 1, ' ! ')), /needs its word/));
  it('is a cut said to be a swear with none marked', () =>
    assert.match(texts(j, m.removeMark(judged, 1)), /none is marked/));
  it('is a swear marked in what is not one', () => {
    const { draft } = m.addMark(j, m.acceptEdge(judged, 1), 0, { from: 29.8, to: 30.2 });
    assert.match(texts(j, m.setPhrase(draft, 2, 'heck')), /marked inside it/);
  });
  it('is not a swear that only brushes such a cut', () => {
    const { draft } = m.addMark(j, m.acceptEdge(judged, 1), 0, { from: 29, to: 29.6 });
    assert.equal(texts(j, m.setPhrase(draft, 2, 'heck')), '');
  });
  it('is nothing once all is settled', () => assert.equal(texts(j, m.acceptEdge(judged, 1)), ''));
});

describe('the request', () => {
  const j = judge();
  const draft = m.acceptEdge(m.setVerdict(j, m.setVerdict(j, fresh(), 0, 'timing'), 1, 'not_a_swear'), 1);
  it('is what the server asks for', () =>
    assert.deepEqual(m.reviewBody(j, draft), {
      outcome: 'marked',
      region: [23.5, 30.51],
      cuts: [
        { start: 27.4, end: 28.4, verdict: 'timing' },
        { start: 29.51, end: 30.51, verdict: 'not_a_swear' },
      ],
      swears: [{ phrase: 'damn', start: 27.62, end: 28.11 }],
    }));
  it('says what is claimed', () => {
    assert.match(m.claim(j, draft), /only one between 23\.500 and 30\.510/);
    assert.match(m.claim(j, fresh()), /no swear between/);
  });

  it('is doubted when it leaves out what was flagged', () => {
    const away = m.moveRegionEdge(j, fresh(), 'to', 26);
    assert.match(m.doubt('missed', j, fresh()), /none is marked/);
    assert.match(m.doubt('bad_cut', j, away), /no cut is in this stretch/);
    assert.match(m.doubt('bad_cut', judge({ cuts: [] }), away), /only went silent/);
    assert.equal(m.doubt('missed', j, draft) ?? m.doubt('bad_cut', j, draft), null);
  });

  describe('once saved', () => {
    const again = m.createDraft(flag({ review: stored(m.reviewBody(j, draft), () => false) }));
    it('opens with its marks confirmed', () => assert.equal(texts(j, again), ''));
    it('sends the same again', () => assert.deepEqual(m.reviewBody(j, again), m.reviewBody(j, draft)));
    it('remembers which cut a mark goes with', () => assert.equal(again.marks[0].cut, 0));
    it('knows a word is off the list', () => assert.equal(again.marks[0].onList, false));
  });
});

describe('unsaved changes', () => {
  const j = judge();
  const base = fresh();
  it('are none at first', () => assert.equal(m.isDirty(j, base, base), false));
  it('are there after a verdict', () => assert.equal(m.isDirty(j, m.setVerdict(j, base, 0, 'good'), base), true));
  it('are gone when a change is put back', () => {
    const out = m.moveRegionEdge(j, base, 'from', 20);
    assert.equal(m.isDirty(j, m.moveRegionEdge(j, out, 'from', 23.5), base), false);
  });
});

describe('the list', () => {
  const f = (id, reviewed, clip_status = 'captured', outcome = null) => ({ id, reviewed, clip_status, outcome });
  const flags = m.sortFlags([f('a', true), f('b', false), f('c', false, 'pending'), f('d', false)]);
  it('puts the unreviewed first', () => assert.deepEqual(flags.map((x) => x.id), ['b', 'c', 'd', 'a']));
  it('offers the next that can be reviewed', () => assert.equal(m.nextToReview(flags, 'b').id, 'd'));
  it('goes round to the top', () => assert.equal(m.nextToReview(flags, 'd').id, 'b'));
  it('offers none when none is left', () => assert.equal(m.nextToReview([f('a', false)], 'a'), null));
  it('names each state', () =>
    assert.deepEqual(
      [f('a', false), f('a', false, 'pending'), f('a', false, 'failed'), f('a', true), f('a', true, 'failed', 'silent_no_cut')].map((x) => m.stateOf(x).text),
      ['to review', 'getting audio…', 'no audio', 'reviewed', 'reviewed: silent, no cut'],
    ));
  it('reads an id from the address, and nothing else', () => {
    assert.equal(m.flagIdFromHash('#20261225-115713-85cc3011'), '20261225-115713-85cc3011');
    assert.equal(m.flagIdFromHash('#../x'), null);
  });
});

describe('a link', () => {
  it('is made of a YouTube address', () =>
    assert.equal(m.safeLink('https://www.youtube.com/watch?v=a&t=2s'), 'https://www.youtube.com/watch?v=a&t=2s'));
  for (const url of [
    'javascript:alert(1)', 'http://www.youtube.com/x', 'https://www.youtube.com.evil.example/', 'https://youtube.com/',
    'https://a:b@www.youtube.com/', 'https://www.youtube.com:444/', '/x', null, 7,
  ]) {
    it(`is not made of ${url}`, () => assert.equal(m.safeLink(url), null));
  }
});

describe('the view', () => {
  const view = m.fitView(1000, 50, 23.5, 30.5);
  it('opens on the region, not the clip', () => {
    assert.ok(view.from > 23 && view.from < 23.5);
    assert.ok(m.viewEnd(view) > 30.5 && m.viewEnd(view) < 31);
  });
  it('maps a time there and back', () => near(m.xToTime(view, m.timeToX(view, 27.123)), 27.123));
  it('keeps the time under the pointer when zooming', () => {
    const before = m.xToTime(view, 300);
    near(m.xToTime(m.zoomAt(view, 3, 300), 300), before);
  });
  it('zooms finer than 5 ms to the pixel', () => assert.ok(m.zoomAt(view, 1e9, 500).scale >= 200));
  it('zooms out to the clip and no further', () => {
    const out = m.zoomAt(view, 1e-9, 500);
    assert.deepEqual([out.from, m.viewEnd(out)], [0, 50]);
  });
  it('pans to the clip’s ends and no further', () => {
    assert.equal(m.panBy(view, -1e9).from, 0);
    near(m.viewEnd(m.panBy(view, 1e9)), 50);
  });
  it('follows only what has left it', () => {
    assert.equal(m.follow(view, 25), view);
    assert.ok(m.follow(view, 40).from < 40 && m.viewEnd(m.follow(view, 40)) > 40);
  });
  it('is ruled in round numbers', () =>
    assert.deepEqual(m.ticks(m.fitView(1000, 50, 24, 30)).map((t) => t.label), ['24', '25', '26', '27', '28', '29', '30']));
});

describe('drawing', () => {
  it('leaves out labels with no room', () =>
    assert.deepEqual(
      m.layLabels([{ x: 0, width: 50 }, { x: 10, width: 50 }, { x: 20, width: 50 }, { x: 60, width: 9 }], 2).map((l) => [l.x, l.lane]),
      [[0, 0], [10, 1], [60, 0]],
    ));
  it('finds what the filter had not heard', () =>
    assert.deepEqual(m.uncovered(judge({ coverage: [[30, 40], [5, 20]] })), [{ from: 0, to: 5 }, { from: 20, to: 30 }, { from: 40, to: 50 }]));
  it('keeps the lowest and highest sample under a pixel', () =>
    assert.deepEqual([...m.peaks(Float32Array.of(0, 1, -1, 0, 0.5, 0.25), 6, { from: 0, scale: 2 }, 2)], [-1, 1, 0, 0.5]));
});

describe('listening', () => {
  const j = judge();
  const draft = m.setVerdict(j, fresh(), 0, 'good');
  it('mutes nothing, the cuts, or the marks', () => {
    assert.deepEqual(m.mutedSpans(j, draft, 'original'), []);
    assert.equal(m.mutedSpans(j, draft, 'cut').length, 3);
    assert.deepEqual(m.mutedSpans(j, draft, 'marked'), [{ start: 27.62, end: 28.11 }]);
  });
  it('joins mutes that touch', () =>
    assert.deepEqual(
      m.mutedSpans(judge({ cuts: [{ start: 1, end: 3 }, { start: 2, end: 2.5 }, { start: 3, end: 4 }] }), draft, 'cut'),
      [{ start: 1, end: 4 }],
    ));
  it('fades inside the muted span only', () => {
    const { initial, points } = m.gainSchedule([{ start: 2, end: 3 }], 1, 4);
    assert.equal(initial, 1);
    assert.deepEqual(points, [{ time: 2, value: 1 }, { time: 2.003, value: 0 }, { time: 2.997, value: 0 }, { time: 3, value: 1 }]);
  });
  it('starts silent inside a mute', () => {
    const { initial, points } = m.gainSchedule([{ start: 2, end: 3 }], 2.5, 4);
    assert.equal(initial, 0);
    assert.deepEqual(points.map((p) => p.time), [2.997, 3]);
  });
  it('plays the region, on from the playhead, and round again', () => {
    const region = { from: 10, to: 20 };
    assert.deepEqual(m.playRange(10, region, 50), { from: 10, to: 20 });
    assert.deepEqual(m.playRange(15, region, 50), { from: 15, to: 20 });
    assert.deepEqual(m.playRange(20, region, 50), { from: 10, to: 20 });
    assert.deepEqual(m.playRange(30, region, 50), { from: 30, to: 50 });
  });
  it('plays a selection before anything else', () =>
    assert.deepEqual(m.playRange(30, { from: 10, to: 20 }, 50, { from: 11, to: 12 }), { from: 11, to: 12 }));
  it('plays 300 ms either side of an edge', () => {
    near(m.edgeRange(10, 50).from, 9.7);
    near(m.edgeRange(10, 50).to, 10.3);
  });
});

describe('keys', () => {
  it('do their work', () =>
    assert.deepEqual([' ', '[', ']', 'Delete', 'x'].map((key) => m.shortcut({ key })), ['play', 'start', 'end', 'remove', null]));
  it('are off in a text field', () =>
    assert.deepEqual([' ', '[', ']', 'Delete'].map((key) => m.shortcut({ key, target: 'text' })), [null, null, null, null]));
  it('leave the space key to a button the keyboard is on', () =>
    assert.equal(m.shortcut({ key: ' ', target: 'button' }), null));
  it('nudge 10 ms, or 1 with Shift', () => {
    assert.equal(m.nudgeFor({ key: 'ArrowRight' }), 0.01);
    assert.equal(m.nudgeFor({ key: 'ArrowLeft', shift: true }), -0.001);
    assert.equal(m.nudgeFor({ key: 'a' }), 0);
  });
});

describe('the details', () => {
  const sections = m.details(flag({ player_cuts: null }));
  const all = JSON.stringify(m.details(flag()));
  it('hold the player’s state, the settings and the cuts', () => {
    for (const text of ['covered', 'large-v3-turbo', '49.4 to 50.4  damn']) assert.ok(all.includes(text), text);
  });
  it('say what was not recorded', () =>
    assert.deepEqual(sections.find((s) => s.heading.startsWith('Cuts')).rows, [['', 'not recorded']]));
});

describe('a sample', () => {
  const sample = (changes) => flag({ kind: 'sample', ...changes });
  const judged = (j) => m.setVerdict(j, m.createDraft(sample({ judge: j })), 0, 'good').marks;
  it('is marked at the cut’s edges, though the word was heard', () => {
    const [mark] = judged(judge());
    assert.deepEqual([mark.start, mark.end, mark.startSet, mark.endSet], [27.4, 28.4, false, false]);
  });
  it('gets a mark for each phrase of a merged cut, each at the cut’s edges', () => {
    const j = judge({ cuts: [{ start: 27, end: 30, phrase: 'damn+hell', phrases: ['damn', 'hell'] }] });
    assert.deepEqual(judged(j).map((mark) => [mark.phrase, mark.start, mark.end]), [['damn', 27, 30], ['hell', 27, 30]]);
  });
  it('is doubted only when its cut is left out', () => {
    const j = judge();
    const draft = m.createDraft(sample({ judge: j }));
    assert.equal(m.doubt('sample', j, draft), null);
    assert.match(m.doubt('sample', j, { ...draft, region: { from: 5, to: 6 } }), /no cut is in this stretch/);
  });
  it('has its stretch among the details', () => {
    const [own] = m.details(sample({ sample: { from: 1, to: 2.5 } }));
    assert.deepEqual(own.rows.at(-1), ['sample', '1 to 2.5']);
  });
});

describe('a score', () => {
  const swear = (start, end, on_list = true) => ({ phrase: 'x', start, end, on_list });
  const review = (...swears) => ({ outcome: 'marked', region: [10, 20], swears });
  const cut = (start, end) => ({ start, end, phrase: 'x' });
  const of = (swears, cuts) => m.score(review(...swears), cuts);

  it('covers a mark one cut holds whole, its own edges included', () =>
    assert.deepEqual(of([swear(12, 13)], [cut(12, 13)]), { marks: 1, covered: 1, leak: 0, worst: 0, extra: 0, wrong: 0 }));
  it('does not cover one that sticks out by a millisecond', () =>
    assert.deepEqual(of([swear(12, 13)], [cut(12.001, 13)]), { marks: 1, covered: 0, leak: 0.001, worst: 0.001, extra: 0, wrong: 0 }));
  it('is not put off by how numbers are kept', () =>
    assert.equal(of([swear(12.3, 13)], [cut(12.1 + 0.2 + 1e-9, 13)]).covered, 1));
  it('needs one cut to hold it: two that meet inside it leave nothing to hear, but do not', () => {
    const { covered, leak } = of([swear(12, 13)], [cut(11.5, 12.5), cut(12.5, 13.5)]);
    assert.deepEqual([covered, leak], [0, 0]);
  });
  it('gives all of a swear that is not cut as heard', () =>
    assert.deepEqual(of([swear(12, 12.4)], []), { marks: 1, covered: 0, leak: 0.4, worst: 0.4, extra: 0, wrong: 0 }));
  it('gives the total heard, and the most of any one swear', () => {
    const { leak, worst } = of([swear(12, 13), swear(15, 16)], [cut(12.1, 13), cut(15.02, 16)]);
    assert.deepEqual([leak, worst], [0.12, 0.1]);
  });
  it('counts what is cut beside the marks, once', () => {
    near(of([swear(12, 13)], [cut(11.5, 13.25)]).extra, 0.75);
    near(of([swear(12, 13)], [cut(11.5, 13), cut(11.6, 13.25)]).extra, 0.75);
  });
  it('counts marks that overlap once', () =>
    near(of([swear(12, 13), swear(12, 13)], [cut(11, 14)]).extra, 2));
  it('counts a cut on no swear, and its seconds', () =>
    assert.deepEqual(of([swear(12, 13)], [cut(12, 13), cut(15, 16)]), { marks: 1, covered: 1, leak: 0, worst: 0, extra: 1, wrong: 1 }));
  it('takes a cut that only meets a mark for one on no swear', () =>
    assert.equal(of([swear(12, 13)], [cut(13, 14)]).wrong, 1));
  it('looks only inside the region', () =>
    assert.deepEqual(of([], [cut(5, 6), cut(25, 26)]), { marks: 0, covered: 0, leak: 0, worst: 0, extra: 0, wrong: 0 }));
  it('does not call a cut wrong that is centred outside, but counts its part inside', () => {
    const { extra, wrong } = of([], [cut(19.5, 21)]);
    assert.deepEqual([extra, wrong], [0.5, 0]);
  });
  it('does when it is centred on the region’s edge, as the evaluator does', () =>
    assert.equal(of([], [cut(19, 21)]).wrong, 1));
  it('covers a mark with a cut that runs on out of the region', () => {
    const { covered, extra, wrong } = of([swear(19, 19.5)], [cut(18.9, 25)]);
    assert.deepEqual([covered, extra, wrong], [1, 0.6, 0]);
  });
  it('does not hold a cut over a swear on no list against it', () => {
    const result = of([swear(12, 13, false)], [cut(11.9, 13)]);
    assert.deepEqual(result, { marks: 0, covered: 0, leak: 0, worst: 0, extra: 0.1, wrong: 0 });
  });
  it('leaves out a swear on no list', () =>
    assert.deepEqual(of([swear(12, 13, false)], []), { marks: 0, covered: 0, leak: 0, worst: 0, extra: 0, wrong: 0 }));
  it('reads as cells', () => {
    assert.deepEqual(m.scoreCells({ marks: 2, covered: 1, leak: 0.12, worst: 0.1, extra: 1.5, wrong: 3 }),
      ['1 of 2', '0.120 s, worst 0.100 s', '1.500 s', '3']);
    assert.deepEqual(m.scoreCells({ marks: 0, covered: 0, leak: 0, worst: 0, extra: 0, wrong: 0 })[0], 'no swears');
  });
});

describe('the totals', () => {
  const marked = (swears = [{ phrase: 'x', start: 12, end: 13, on_list: true }]) =>
    ({ outcome: 'marked', region: [10, 20], swears });
  const variant = (name, start, end) => ({ name, cuts: [{ start, end, phrase: 'x' }] });
  const base = variant('baseline', 11.5, 14);
  const other = variant('profiles', 12.25, 13);
  const clip = (kind, review, ...variants) => ({ kind, review, variants });
  const both = clip('sample', marked(), base, other);

  it('add up the clips both reports have', () => {
    const { samples } = m.totals([both, both, clip('sample', marked(), base)], 'profiles');
    assert.deepEqual([samples.clips, samples.reviewed], [2, 3]);
    assert.deepEqual(samples.baseline, { marks: 2, covered: 2, leak: 0, worst: 0, extra: 3, wrong: 0 });
    assert.deepEqual(samples.other, { marks: 2, covered: 0, leak: 0.5, worst: 0.25, extra: 0, wrong: 0 });
  });
  it('keep samples and flags apart', () => {
    const { samples, flags } = m.totals([both, clip('missed', marked(), base, other), clip('bad_cut', marked(), base, other)], 'profiles');
    assert.deepEqual([samples.clips, flags.clips], [1, 2]);
  });
  it('keep the special cases apart from both', () => {
    const of = (category) => ({ ...both, category });
    const { samples, special } = m.totals([both, of('noisy'), of('hard_to_hear'), of('misheard')], 'profiles');
    assert.deepEqual([samples.clips, special.clips], [2, 2]);
  });
  it('count a report that cuts nothing in a clip, unlike one without it', () => {
    const { samples } = m.totals([clip('sample', marked(), base, { name: 'profiles', cuts: [] })], 'profiles');
    assert.deepEqual([samples.clips, samples.other.leak], [1, 1]);
  });
  it('leave out what is not reviewed, or kept as silent', () => {
    const { flags } = m.totals([clip('missed', null, base, other), clip('missed', { outcome: 'silent_no_cut' }, base, other)], 'profiles');
    assert.deepEqual([flags.clips, flags.reviewed], [0, 0]);
  });
  it('are nothing without anything to compare', () =>
    assert.equal(m.totals([both], null).samples.clips, 0));
  it('offer every report but the baseline, of reviewed clips', () =>
    assert.deepEqual(m.otherVariants([both, clip('sample', marked(), variant('a', 1, 2)), clip('sample', null, variant('b', 1, 2))]), ['a', 'profiles']));
});

describe('whether two reports were made alike', () => {
  const run = (changes) => ({ model: 'turbo', padding: 'a', started_at: '2026-12-30T10:00:00+00:00', ...changes });
  it('says nothing when they were', () => assert.equal(m.unlikeText(run(), run({ started_at: '2026-12-30T12:59:00+00:00' })), ''));
  it('warns of another model', () => assert.match(m.unlikeText(run(), run({ model: 'base' })), /different models/));
  it('warns when they are hours apart, whichever is first', () => {
    const later = run({ started_at: '2026-12-30T13:01:00+00:00' });
    assert.match(m.unlikeText(run(), later), /hours apart/);
    assert.match(m.unlikeText(later, run()), /hours apart/);
  });
  it('gives both reasons', () =>
    assert.match(m.unlikeText(run(), run({ model: 'base', started_at: '2026-12-31T10:00:00+00:00' })), /different models, and hours apart/));
  it('does not mind padding, which may be what is tried', () => assert.equal(m.unlikeText(run(), run({ padding: 'b' })), ''));
  it('does not guess at what a report leaves out', () => {
    assert.equal(m.unlikeText(run(), run({ model: null, started_at: null })), '');
    assert.equal(m.unlikeText(undefined, run()), '');
    assert.equal(m.unlikeText(run({ started_at: 'whenever' }), run()), '');
  });
});

describe('variants', () => {
  const variants = [{ name: 'baseline', cuts: [{ start: 2, end: 3 }, { start: 1, end: 2 }] }];
  const review = { outcome: 'marked' };
  it('are kept back until the clip is marked', () => {
    assert.deepEqual(m.variantsToShow({ variants, review: null }), []);
    assert.deepEqual(m.variantsToShow({ variants, review: { outcome: 'silent_no_cut' } }), []);
    assert.equal(m.variantsToShow({ variants, review }), variants);
  });
  it('are none from a service without them', () => assert.deepEqual(m.variantsToShow({ review }), []));
  it('are heard like the others', () =>
    assert.deepEqual(m.mutedSpans(judge(), fresh(), m.variantMode('baseline'), variants), [{ start: 1, end: 3 }]));
  it('mute nothing once gone', () => assert.deepEqual(m.mutedSpans(judge(), fresh(), m.variantMode('x'), variants), []));
  it('are not taken for a way of listening by their name', () => {
    const named = [{ name: 'original', cuts: [{ start: 1, end: 2 }] }];
    assert.deepEqual(m.mutedSpans(judge(), fresh(), 'original', named), []);
  });
  it('have names fit to read', () =>
    assert.deepEqual(['baseline', 'profiles', 'wide-f-words', '-'].map(m.variantName), ['Baseline', 'Word profiles', 'Wide f words', '-']));
  it('say what they were made with', () => {
    assert.equal(m.runText({ model: 'turbo', padding: null, started_at: 'whenever' }), 'turbo, whenever');
    assert.match(m.runText({ started_at: '2026-12-30T10:00:00+00:00' }), /2026/);
    assert.equal(m.runText(undefined), '');
  });
});

describe('a video to add from', () => {
  const ID = 'jNQXAC9IVRw';
  for (const typed of [
    ID, ` ${ID} `, `https://www.youtube.com/watch?v=${ID}`, `https://www.youtube.com/watch?list=x&v=${ID}&t=5s`,
    `youtube.com/watch?v=${ID}`, `https://m.youtube.com/watch?v=${ID}`, `https://youtu.be/${ID}?si=x`,
    `https://www.youtube.com/shorts/${ID}`, `https://www.youtube.com/live/${ID}`,
  ]) it(`is read from ${typed}`, () => assert.equal(m.videoIdFrom(typed), ID));
  for (const typed of [
    '', 'hello', 'https://www.youtube.com/', `https://example.com/watch?v=${ID}`, `https://youtube.com.evil.example/watch?v=${ID}`,
    'https://www.youtube.com/watch?v=short', `https://www.youtube.com/watch?v=${ID}x`, 'https://youtu.be/../../etc', 'https://',
  ]) it(`is not found in “${typed}”`, () => assert.equal(m.videoIdFrom(typed), null));
  it('gives 1 to 50 swears', () =>
    assert.deepEqual(['1', ' 50 ', '0', '51', '', '1.5', '-3', 'ten'].map(m.parseCount), [1, 50, null, null, null, null, null, null]));
  it('says what came of it', () => {
    assert.equal(m.addedText({ heard: 11, wanted: 10, ids: ['a', 'b'] }), 'Added 11 swears in 2 clips.');
    assert.equal(m.addedText({ heard: 1, wanted: 10, ids: ['a'] }), 'Added 1 swear in 1 clip. That is all there are.');
    assert.match(m.addedText({ heard: 0, wanted: 10, ids: [] }), /no swear in it you do not have already/);
  });
});

describe('placing a swear by ear', () => {
  const two = judge({
    region: [26, 32],
    cuts: [
      { start: 27, end: 28, phrase: 'damn', phrases: ['damn'] },
      { start: 30, end: 31, phrase: 'hell', phrases: ['hell'] },
    ],
  });
  const burst = judge({
    region: [26, 31],
    cuts: [{ start: 27, end: 30, phrase: 'damn, hell', phrases: ['damn', 'hell'] }],
  });
  const fresh = (of) => m.createDraft(flag({ kind: 'sample', judge: of }));

  it('is of the nearest cut with no verdict yet', () => {
    const { draft, id } = m.placeEdge(two, fresh(two), null, 'start', 30.2);
    assert.equal(m.findMark(draft, id).phrase, 'hell');
    assert.deepEqual(draft.verdicts, { 1: 'timing' });
  });
  it('is of the swear chosen, when there is one', () => {
    const first = m.placeEdge(two, fresh(two), null, 'start', 27.2);
    const { draft, id } = m.placeEdge(two, first.draft, first.id, 'end', 27.6);
    assert.equal(id, first.id);
    const { start, end, startSet, endSet } = m.findMark(draft, id);
    assert.deepEqual([start, end, startSet, endSet], [27.2, 27.6, true, true]);
  });
  it('adds a swear where the filter cut nothing', () => {
    const none = judge({ cuts: [] });
    const { draft, id } = m.placeEdge(none, fresh(none), null, 'start', 25);
    assert.deepEqual([m.findMark(draft, id).start, m.findMark(draft, id).startSet], [25, true]);
  });
  it('is nothing when every swear is placed and none is chosen', () => {
    const placed = m.placeSpan(burst, fresh(burst), null, { from: 27.1, to: 27.5 });
    const all = m.placeSpan(burst, placed.draft, m.nextToPlace(burst, placed.draft, placed.id), { from: 28, to: 28.4 });
    assert.equal(m.placeEdge(burst, all.draft, null, 'start', 27.2), null);
  });
  it('goes on to the next swear of the same cut', () => {
    const { draft, id } = m.placeSpan(burst, fresh(burst), null, { from: 27.1, to: 27.5 });
    assert.equal(m.findMark(draft, id).phrase, 'damn');
    assert.equal(m.findMark(draft, m.nextToPlace(burst, draft, id)).phrase, 'hell');
  });
  it('goes on to a cut not judged yet by choosing none', () => {
    const { draft, id } = m.placeSpan(two, fresh(two), null, { from: 27.1, to: 27.5 });
    assert.equal(m.nextToPlace(two, draft, id), null);
  });
  it('stays with the last one', () => {
    const one = judge({ region: [26, 29], cuts: [two.cuts[0]] });
    const { draft, id } = m.placeSpan(one, fresh(one), null, { from: 27.1, to: 27.5 });
    assert.equal(m.nextToPlace(one, draft, id), id);
  });
  it('is another swear when dragged clear of the one that is done', () => {
    const one = judge({ region: [26, 29], cuts: [two.cuts[0]] });
    const { draft, id } = m.placeSpan(one, fresh(one), null, { from: 27.1, to: 27.5 });
    assert.equal(m.placeSpan(one, draft, id, { from: 28, to: 28.4 }), null);
  });
  it('is not a cut the drag does not touch', () =>
    assert.equal(m.placeSpan(two, fresh(two), null, { from: 28.5, to: 28.9 }), null));
});

describe('the speeds', () => {
  it('are stepped through and stop at the ends', () => {
    assert.deepEqual([m.stepSpeed(1, -1), m.stepSpeed(0.25, -1), m.stepSpeed(0.5, 1), m.stepSpeed(1, 1)], [0.75, 0.25, 0.75, 1]);
  });
  it('have keys', () => assert.deepEqual([m.shortcut({ key: ',' }), m.shortcut({ key: '.' })], ['slower', 'faster']));
});
