import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { INITIAL_FLAG, RETRY_DELAYS_MS, clock, flagView, reduceFlag, whyNotSaved } from '../src/flag-model.js';

const ID = '20261225-115713-85cc3011';
const SAVED = Object.freeze({ ok: true, flag: { id: ID } });
const DOWN = Object.freeze({ ok: false, error: { kind: 'unreachable' } });
const REFUSED = Object.freeze({ ok: false, error: { kind: 'http', status: 400, detail: 'position is after the end.' } });
const capture = (position = 847.3) => ({
  provider: 'youtube', videoId: 'YwARwww5aFo', position, title: null, channel: null, cuts: null, session: null, revision: null, player: null,
});

/** The model, with its effects kept. */
function model() {
  const m = {
    state: INITIAL_FLAG,
    effects: [],
    do(...events) {
      for (const event of events) {
        const step = reduceFlag(m.state, event);
        m.state = step.state;
        m.effects.push(...step.effects);
      }
      return m;
    },
    get view() { return flagView(m.state); },
    get sent() { return m.effects.filter((e) => e.type === 'send').map((e) => e.task); },
    get waits() { return m.effects.filter((e) => e.type === 'wait'); },
    get lastKey() { return m.sent.at(-1).key; },
    reply(result, key = m.lastKey) { return m.do({ type: 'reply', key, result }); },
    flag(requestId = 'r1', position = 847.3) { return m.do({ type: 'flag', capture: capture(position), requestId }); },
    choose(kind = 'missed') { return m.do({ type: 'choose', kind }); },
    saved() { return m.flag().choose().reply(SAVED); },
    note(text) { return m.do({ type: 'draft', text }, { type: 'save-note' }); },
  };
  return m.do({ type: 'page', page: 1 });
}

describe('flag model: flagging', () => {
  it('starts with only the button', () => {
    const v = model().view;
    assert.deepEqual([v.flag, v.choices, v.retry, v.note, v.status], [true, false, false, false, '']);
  });
  it('offers the choices, with the time, after a click', () => {
    const v = model().flag().view;
    assert.deepEqual([v.flag, v.choices, v.at], [false, true, 'at 14:07:']);
  });
  it('sends nothing yet', () => assert.deepEqual(model().flag().effects, []));
  it('does nothing without a capture', () => {
    assert.equal(model().do({ type: 'flag', capture: null, requestId: 'r' }).state.phase, 'idle');
  });
  it('does nothing away from a video', () => {
    assert.equal(model().do({ type: 'page', page: null }).flag().state.phase, 'idle');
  });
  it('sends the capture of the first click with the choice', () => {
    const { message } = model().flag().choose('bad_cut').sent[0];
    assert.deepEqual([message.type, message.requestId, message.kind, message.position], ['ff/flag', 'r1', 'bad_cut', 847.3]);
  });
  it('sends once for two clicks on a choice', () => assert.equal(model().flag().choose().choose().sent.length, 1));
  it('goes back to the button on cancel', () => {
    assert.equal(model().flag().do({ type: 'cancel' }).view.flag, true);
  });
  it('says it is saving', () => assert.equal(model().flag().choose().view.status, 'Saving…'));
  it('then says Saved, with a note box and the id for the link', () => {
    const v = model().saved().view;
    assert.deepEqual([v.status, v.note, v.flagId, v.problem], ['Saved', true, ID, false]);
  });
  it('keeps the button there for the next flag', () => assert.equal(model().saved().view.flag, true));
  it('starts another flag from "Saved" with one click', () => {
    assert.equal(model().saved().flag('r2', 900).view.at, 'at 15:00:');
  });
  it('puts "Saved" away on close', () => assert.equal(model().saved().do({ type: 'close' }).state.phase, 'idle'));
  it('changes nothing for an event it does not know', () => {
    const { state } = model();
    assert.equal(reduceFlag(state, { type: 'x' }).state, state);
  });
});

describe('flag model: a save that failed', () => {
  const failed = (result = DOWN) => model().flag().choose().reply(result);
  it('says so, and why', () => assert.match(failed().view.status, /^Not saved \(14:07\): FoulFilterNet cannot be reached/));
  it('offers Retry', () => assert.equal(failed().view.retry, true));
  it('retries with the same message, request id and all', () => {
    const m = failed().do({ type: 'retry' });
    assert.equal(m.sent[1].message, m.sent[0].message);
  });
  it('is saved by a retry', () => assert.equal(failed().do({ type: 'retry' }).reply(SAVED).view.status, 'Saved'));
  it('does not retry by itself while it is shown', () => assert.deepEqual(failed().waits, []));
  it('can be dropped', () => assert.equal(failed().do({ type: 'cancel' }).state.phase, 'idle'));
  it('goes on in the background when another flag is started', () => {
    const m = failed().flag('r2');
    assert.deepEqual([m.view.choices, m.waits], [true, [{ type: 'wait', key: 'flag:r1', ms: RETRY_DELAYS_MS[0] }]]);
  });
  it('treats a reply it cannot read as the extension failing', () => {
    assert.match(failed(null).view.status, /extension/);
  });
});

describe('flag model: moving on', () => {
  const next = { type: 'page', page: 2 };
  it('resets the row on another video', () => {
    for (const m of [model().flag(), model().flag().choose(), model().saved(), model().flag().choose().reply(DOWN)]) {
      assert.deepEqual([m.do(next).state.phase, m.view.status], ['idle', '']);
    }
  });
  it('takes the answer of a save in flight without showing it', () => {
    const m = model().flag().choose().do(next).reply(SAVED);
    assert.deepEqual([m.state.phase, m.state.background.length], ['idle', 0]);
  });
  it('tries a save in flight again when it fails', () => {
    const m = model().flag().choose().do(next).reply(DOWN);
    assert.deepEqual(m.waits, [{ type: 'wait', key: 'flag:r1', ms: RETRY_DELAYS_MS[0] }]);
  });
  it('sends the same request when the time comes', () => {
    const m = model().flag().choose().do(next).reply(DOWN).do({ type: 'due', key: 'flag:r1' });
    assert.equal(m.sent[1].message, m.sent[0].message);
  });
  it('sends nothing while the switch is off, and waits again', () => {
    const m = model().flag().choose().do(next).reply(DOWN).do({ type: 'due', key: 'flag:r1', quiet: true });
    assert.deepEqual([m.sent.length, m.waits.length], [1, 2]);
  });
  it('never comes back on another video, however it ends', () => {
    const m = model().flag().choose().do(next);
    for (let i = 0; i <= RETRY_DELAYS_MS.length; i++) m.reply(DOWN, 'flag:r1');
    assert.deepEqual([m.state.phase, m.state.background.length, m.waits.length], ['idle', 0, RETRY_DELAYS_MS.length]);
  });
  it('keeps the first of two quick flags going', () => {
    const m = model().flag().choose().flag('r2').choose();
    m.reply(SAVED, 'flag:r1');
    assert.deepEqual([m.state.phase, m.state.background.length], ['saving', 0]);
  });
  it('shows a flag given up on, on its own video, once the row is free', () => {
    const m = model().flag().choose().flag('r2');
    m.reply(REFUSED, 'flag:r1');
    assert.equal(m.view.choices, true);
    assert.match(m.do({ type: 'cancel' }).view.status, /^Not saved \(14:07\): position is after the end/);
  });
  it('waits for a note being typed before showing it', () => {
    const m = model().flag().choose().flag('r2').choose().reply(SAVED, 'flag:r2').do({ type: 'draft', text: 'half a' });
    assert.equal(m.reply(REFUSED, 'flag:r1').view.draft, 'half a');
  });
});

describe('flag model: the note', () => {
  it('goes to the saved flag', () => {
    assert.deepEqual(model().saved().note(' too long ').sent[1].message, { type: 'ff/flag-note', id: ID, note: 'too long' });
  });
  it('is confirmed', () => assert.equal(model().saved().note('x').reply(SAVED).view.status, 'Note saved'));
  it('sends nothing for an empty box', () => assert.equal(model().saved().do({ type: 'save-note' }).sent.length, 1));
  it('sends it once', () => assert.equal(model().saved().note('x').do({ type: 'save-note' }).sent.length, 2));
  it('can be changed, and says Saved until it is sent again', () => {
    const m = model().saved().note('x').reply(SAVED).do({ type: 'draft', text: 'xy' });
    assert.deepEqual([m.view.status, m.view.canSaveNote], ['Saved', true]);
  });
  it('can be cleared', () => assert.equal(model().saved().note('x').reply(SAVED).note('').sent[2].message.note, ''));
  it('says when it was not saved, and keeps the text', () => {
    const v = model().saved().note('x').reply(DOWN).view;
    assert.match(v.status, /^Note not saved: /);
    assert.deepEqual([v.draft, v.canSaveNote], ['x', true]);
  });
  it('says when the flag has gone', () => {
    const v = model().saved().note('x').reply({ ok: false, error: { kind: 'http', status: 404 } }).view;
    assert.match(v.status, /no longer there/);
  });
  it('is not closed away while unsent', () => {
    assert.equal(model().saved().do({ type: 'draft', text: 'x' }, { type: 'close' }).view.draft, 'x');
  });
  for (const [how, event] of [
    ['another video', { type: 'page', page: 2 }],
    ['another flag', { type: 'flag', capture: capture(), requestId: 'r2' }],
  ]) {
    it(`is sent when typed but not sent before ${how}`, () => {
      const m = model().saved().do({ type: 'draft', text: 'half a' }, event);
      assert.equal(m.sent[1].message.note, 'half a');
    });
  }
  it('sends the newer text after the one in flight', () => {
    const m = model().saved().note('a').do({ type: 'draft', text: 'ab' }, { type: 'page', page: 2 });
    const [wait] = m.waits;
    assert.equal(m.sent.length, 2);
    assert.equal(m.do({ type: 'due', key: wait.key }).sent[2].message.note, 'ab');
  });
  it('is not mistaken for the note of the flag before', () => {
    const m = model().saved().note('a');
    const first = m.lastKey;
    m.do({ type: 'page', page: 2 });
    assert.equal(m.reply(DOWN, first).view.status, '');
  });
});

describe('whyNotSaved', () => {
  const why = (error, type = 'flag') => whyNotSaved(error, type);
  it('tells the user to restart a service from before flags', () => {
    assert.match(why({ kind: 'http', status: 404, detail: '404 Not Found' }), /too old.*Restart it/);
  });
  it('gives the service\'s own sentence when it has one', () => {
    assert.equal(why({ kind: 'http', status: 503, detail: 'The disk refused.' }), 'The disk refused.');
  });
  it('tells the user to reload the page when the extension went away', () => {
    assert.match(why({ kind: 'extension', detail: 'Extension context invalidated.' }), /reload this page/);
  });
  it('has a sentence for a timeout', () => assert.match(why({ kind: 'timeout' }), /too long/));
  it('has a sentence for something else on the port', () => assert.match(why({ kind: 'bad_response' }), /server address/));
  it('caps what a server says', () => assert.equal(why({ kind: 'http', status: 400, detail: 'x'.repeat(999) }).length, 200));
});

describe('clock', () => {
  it('writes minutes and seconds', () => assert.equal(clock(221.9), '3:41'));
  it('writes hours', () => assert.equal(clock(3730), '1:02:10'));
});
