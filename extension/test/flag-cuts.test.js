import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { createPlayedCuts } from '../src/flag-cuts.js';

const HIT = Object.freeze({ start: 10, end: 11, phrase: 'damn' });
const spans = (cuts) => cuts.map((c) => [c.start, c.end]);

/** Play from `from` to `to` in quarter seconds, as timeupdate reports it. */
function play(cuts, from, to, inForce) {
  for (let p = from; p <= to; p += 0.25) cuts.at(p, inForce);
}

describe('played cuts: around a flag', () => {
  it('sends a Hit that was in force when it played', () => {
    const c = createPlayedCuts();
    play(c, 8, 12, [HIT]);
    assert.deepEqual(c.around([HIT], 12), [HIT]);
  });

  it('sends one still ahead of the playhead', () => {
    const c = createPlayedCuts();
    play(c, 5, 8, [HIT]);
    assert.deepEqual(c.around([HIT], 8), [HIT]);
  });

  it('leaves out a Hit that arrived after its stretch had played ("Play now")', () => {
    const c = createPlayedCuts();
    play(c, 8, 12, []);
    c.at(12, [HIT]);
    assert.deepEqual(c.around([HIT], 12), []);
  });

  it('sends only the part that was cut when it arrived halfway', () => {
    const c = createPlayedCuts();
    play(c, 8, 10.5, []);
    play(c, 10.5, 12, [HIT]);
    assert.deepEqual(spans(c.around([HIT], 12)), [[10.5, 11]]);
  });

  it('sends what was cut when a Hit grew after it had played', () => {
    const c = createPlayedCuts();
    play(c, 8, 13, [HIT]);
    assert.deepEqual(spans(c.around([{ ...HIT, end: 12 }], 13)), [[10, 11]]);
  });

  it('goes by the last time a stretch was played', () => {
    const c = createPlayedCuts();
    play(c, 8, 12, []);
    c.interrupt();
    play(c, 8, 12, [HIT]);
    assert.deepEqual(c.around([HIT], 12), [HIT]);
  });

  it('counts a stretch ahead of the flag as cut, even if it once played open', () => {
    const c = createPlayedCuts();
    play(c, 8, 12, []);
    c.interrupt();
    c.at(9, [HIT]);
    assert.deepEqual(c.around([HIT], 9), [HIT]);
  });

  it('does not take a seek for playing', () => {
    const c = createPlayedCuts();
    c.at(5, []);
    c.interrupt();
    c.at(20, [HIT]);
    assert.deepEqual(c.around([HIT], 20), [HIT]);
  });

  it('forgets the previous video', () => {
    const c = createPlayedCuts();
    play(c, 8, 12, []);
    c.reset();
    assert.deepEqual(c.around([HIT], 12), [HIT]);
  });

  it('ignores a position that is not a number', () => {
    const c = createPlayedCuts();
    c.at(NaN, []);
    assert.deepEqual(c.around([HIT], 12), [HIT]);
  });

  it('keeps to a minute either side, holding any cut that touches it', () => {
    const hits = [[30, 39.9], [30, 40.1], [159, 161], [160.1, 161]].map(([start, end]) => ({ start, end, phrase: 'x' }));
    assert.deepEqual(spans(createPlayedCuts().around(hits, 100)), [[30, 40.1], [159, 161]]);
  });

  it('sends the nearest 200, in order', () => {
    const hits = Array.from({ length: 300 }, (_, i) => ({ start: 60 + i * 0.1, end: 60.05 + i * 0.1, phrase: 'x' }));
    const sent = createPlayedCuts().around(hits, 60);
    assert.deepEqual([sent.length, sent[0].start, sent.at(-1).start], [200, 60, hits[199].start]);
  });

  it('copies only the fields the service knows', () => {
    assert.deepEqual(createPlayedCuts().around([{ ...HIT, extra: 1 }], 10), [HIT]);
  });
});
