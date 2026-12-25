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
