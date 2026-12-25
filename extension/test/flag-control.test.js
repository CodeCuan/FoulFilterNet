// flag-control.js over a small fake document, with the real model.

import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { createFlagControl } from '../src/flag-control.js';
import { fakeDocument } from './fake-dom.js';

const ID = '20261225-115713-85cc3011';
const SAVED = { ok: true, flag: { id: ID } };
const flush = () => new Promise((resolve) => setImmediate(resolve));

function setup({ reply = SAVED } = {}) {
  const sent = [];
  const timers = [];
  let position = 65.25;
  let ids = 0;
  let answer = reply;
  const control = createFlagControl({
    document: fakeDocument(),
    send: async (message) => {
      sent.push(message);
      return answer;
    },
    capture: () => ({ provider: 'youtube', videoId: 'YwARwww5aFo', position, title: null, channel: null, cuts: null, session: null, revision: null, player: null }),
    serverUrl: () => 'http://localhost:9000',
    newRequestId: () => `r${++ids}`,
    setTimeout: (fn, ms) => timers.push({ fn, ms }),
    clearTimeout: () => {},
  });
  control.update({ page: 1, on: true, ad: false });
  const part = (name) => control.element.children.find((c) => c.getAttribute('data-part') === name);
  const s = {
    control, sent, timers, part,
    set position(p) { position = p; },
    set reply(r) { answer = r; },
    async press(name, detail = 1) {
      const event = Object.assign(new Event('click', { cancelable: true }), { detail });
      part(name).dispatchEvent(event);
      await flush();
    },
    type(text) {
      part('note').value = text;
      part('note').dispatchEvent(new Event('input'));
    },
    key(key, target, extra = {}) {
      const event = Object.assign(new Event('keydown', { cancelable: true }), { key, ...extra });
      Object.defineProperty(event, 'target', { value: target });
      control.element.dispatchEvent(event);
      return event;
    },
    async save() {
      await s.press('flag-button');
      await s.press('missed');
    },
    shown: () => control.element.children.filter((c) => c.shown && (c.textContent || c.tagName === 'INPUT')).map((c) => c.getAttribute('data-part')),
  };
  return s;
}

describe('flag control: what it shows', () => {
  it('is only the button at first', () => assert.deepEqual(setup().shown(), ['flag-button']));
  it('is hidden while the switch is off', () => {
    const s = setup();
    s.control.update({ page: 1, on: false, ad: false });
    assert.equal(s.control.element.shown, false);
  });
  it('cannot be pressed during an ad', () => {
    const s = setup();
    s.control.update({ page: 1, on: true, ad: true });
    assert.equal(s.part('flag-button').disabled, true);
  });
  it('keeps a choice open through an ad', async () => {
    const s = setup();
    await s.press('flag-button');
    s.control.update({ page: 1, on: true, ad: true });
    await s.press('missed');
    assert.equal(s.sent[0].position, 65.25);
  });
  it('offers the choices after a click', async () => {
    const s = setup();
    await s.press('flag-button');
    assert.deepEqual(s.shown(), ['at', 'missed', 'bad-cut', 'cancel']);
  });
  it('announces through a live region that is always there', () => {
    assert.deepEqual([setup().part('flag-status').getAttribute('role'), setup().part('flag-status').shown], ['status', true]);
  });
  it('sets every style as important', () => {
    const s = setup();
    const all = [s.control.element, ...s.control.element.children].flatMap((e) => [...e.style.values.values()]);
    assert.ok(all.every((v) => v.priority === 'important'));
  });
});

describe('flag control: saving', () => {
  it('sends the playhead of the first click, not of the choice', async () => {
    const s = setup();
    await s.press('flag-button');
    s.position = 99;
    await s.press('bad-cut');
    assert.deepEqual([s.sent[0].position, s.sent[0].kind], [65.25, 'bad_cut']);
  });
  it('links to the flag on the review page of the saved server', async () => {
    const s = setup();
    await s.save();
    assert.equal(s.part('review').href, `http://localhost:9000/review#${ID}`);
  });
  it('opens the link in a new tab that cannot reach back', () => {
    const link = setup().part('review');
    assert.deepEqual([link.target, link.rel], ['_blank', 'noopener noreferrer']);
  });
  it('retries with the same request id', async () => {
    const s = setup({ reply: { ok: false, error: { kind: 'timeout' } } });
    await s.save();
    s.reply = SAVED;
    await s.press('retry');
    assert.deepEqual([s.sent.map((m) => m.requestId), s.part('flag-status').textContent], [['r1', 'r1'], 'Saved']);
  });
  it('gives each flag its own request id', async () => {
    const s = setup();
    await s.save();
    await s.save();
    assert.deepEqual(s.sent.map((m) => m.requestId), ['r1', 'r2']);
  });
  it('goes on after a navigation, on a timer', async () => {
    const s = setup({ reply: { ok: false, error: { kind: 'unreachable' } } });
    await s.save();
    s.control.update({ page: 2, on: true, ad: false });
    s.reply = SAVED;
    s.timers[0].fn();
    await flush();
    assert.deepEqual([s.sent.length, s.shown()], [2, ['flag-button']]);
  });
  it('leaves the service alone while the switch is off', async () => {
    const s = setup({ reply: { ok: false, error: { kind: 'unreachable' } } });
    await s.save();
    s.control.update({ page: 2, on: false, ad: false });
    s.timers[0].fn();
    assert.deepEqual([s.sent.length, s.timers.length], [1, 2]);
  });
});

describe('flag control: the note box and the keyboard', () => {
  it('saves the note on Enter', async () => {
    const s = setup();
    await s.save();
    s.type('stayed silent');
    s.key('Enter', s.part('note'));
    await flush();
    assert.deepEqual([s.sent[1].note, s.part('flag-status').textContent], ['stayed silent', 'Note saved']);
  });
  it('saves the note with its button', async () => {
    const s = setup();
    await s.save();
    s.type('x');
    await s.press('save-note');
    assert.equal(s.sent[1].note, 'x');
  });
  it('leaves the Enter that ends a composition alone', async () => {
    const s = setup();
    await s.save();
    s.type('x');
    s.key('Enter', s.part('note'), { isComposing: true });
    assert.equal(s.sent.length, 1);
  });
  it('leaves Enter, Space and Tab on a button to the browser', async () => {
    const s = setup();
    await s.press('flag-button');
    assert.deepEqual(['Enter', ' ', 'Tab'].map((k) => s.key(k, s.part('missed')).defaultPrevented), [false, false, false]);
  });
  it('does not rewrite the text while it is typed', async () => {
    const s = setup();
    await s.save();
    let writes = 0;
    const note = s.part('note');
    note.value = 'abc';
    Object.defineProperty(note, 'value', { get: () => 'abc', set: () => writes++ });
    note.dispatchEvent(new Event('input'));
    s.control.update({ page: 1, on: true, ad: false });
    assert.equal(writes, 0);
  });
  it('cancels a choice on Escape, back to the button', async () => {
    const s = setup();
    await s.press('flag-button');
    s.key('Escape', s.part('missed'));
    assert.deepEqual([s.shown(), s.part('flag-button').focuses], [['flag-button'], 1]);
  });
  it('keeps an unsent note on Escape', async () => {
    const s = setup();
    await s.save();
    s.type('x');
    s.key('Escape', s.part('note'));
    assert.equal(s.part('note').value, 'x');
  });
  it('moves a keyboard to the first choice', async () => {
    const s = setup();
    await s.press('flag-button', 0);
    assert.equal(s.part('missed').focuses, 1);
  });
  it('moves nothing for a mouse, so space still pauses the video', async () => {
    const s = setup();
    await s.press('flag-button', 1);
    assert.equal(s.part('missed').focuses, 0);
  });
  it('does nothing once destroyed', async () => {
    const s = setup();
    s.control.destroy();
    await s.press('flag-button');
    assert.deepEqual([s.shown(), s.control.element.removed], [['flag-button'], true]);
  });
});
