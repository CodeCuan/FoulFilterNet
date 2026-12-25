import { beforeEach, describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { ApiError, createApi, createReviewPage } from '../../../src/FoulFilterNet.Web/wwwroot/review.js';
import { FakeDocument, FakeWindow, event } from './fake-dom.js';
import { flag, judge, stored, summary } from './samples.js';

const A = '20261225-115713-85cc3011';
const B = '20261225-115800-00000002';
const settle = async () => {
  for (let i = 0; i < 30; i++) await null;
};

class Bench {
  document = new FakeDocument();
  window = new FakeWindow();
  root = this.document.createElement('div');
  asked = [];
  answer = true;
  sent = [];
  fail = null;
  /** Makes the next note or review wait until it is called. */
  hold = null;

  constructor(...flags) {
    this.flags = new Map(flags.map((f) => [f.id, f]));
    const put = (id, changes) => {
      this.flags.set(id, { ...this.flags.get(id), ...changes });
      return structuredClone(this.flags.get(id));
    };
    const write = async (...call) => {
      this.sent.push(call);
      if (this.hold) await this.hold;
      if (this.fail) throw this.fail;
    };
    this.api = {
      list: async () => [...this.flags.values()].map(summary),
      get: async (id) => {
        if (!this.flags.has(id)) throw new ApiError('no', 404);
        return structuredClone(this.flags.get(id));
      },
      note: async (id, note) => (await write('note', id, note), put(id, { note })),
      review: async (id, body) => (
        await write('review', id, body), put(id, { review: stored(body, (phrase) => phrase !== 'heck') })
      ),
      capture: async (id) => (await write('capture', id), put(id, { clip: { status: 'pending' }, judge: null })),
      remove: async (id) => (await write('remove', id), void this.flags.delete(id)),
      clip: async () => new ArrayBuffer(8),
    };
    this.player = {
      playing: false, plays: [], muted: null,
      load() {},
      decode: async () => ({ numberOfChannels: 1, sampleRate: 100, length: 5000, getChannelData: () => new Float32Array(5000) }),
      async play(from, to, muted) {
        this.playing = true;
        this.plays.push([from, to]);
        this.muted = muted;
        this.at = from;
      },
      setMuted(muted) { this.muted = muted; },
      stop() {
        if (!this.playing) return null;
        this.playing = false;
        return this.at;
      },
      position() { return this.playing ? this.at : null; },
    };
  }

  async start(hash = '') {
    if (hash) this.window.location.hash = hash;
    this.page = createReviewPage({
      ...this, ask: async (text) => (this.asked.push(text), this.answer),
    });
    await this.page.start();
    await settle();
    return this;
  }
  all(test) {
    return [...this.root.walk()].filter((node) => node.shown && test(node));
  }
  one(test, what) {
    const [found] = this.all(test);
    assert.ok(found, `nothing shown is ${what}`);
    return found;
  }
  button(name) {
    return this.one((n) => n.tagName === 'BUTTON' && (n.textContent === name || n.getAttribute('aria-label') === name), name);
  }
  async click(name) {
    const button = this.button(name);
    assert.equal(button.disabled, false, `${name} is disabled`);
    button.dispatchEvent(event('click'));
    await settle();
  }
  edge(label) {
    return this.one((n) => n.getAttribute('role') === 'slider' && n.getAttribute('aria-label') === label, label);
  }
  field(name) {
    return this.one((n) => n.tagName === 'INPUT' && n.parentNode.textContent === name, name);
  }
  async type(node, value) {
    node.focus();
    node.value = value;
    node.dispatchEvent(event('input'));
    node.dispatchEvent(event('change'));
    await settle();
  }
  async key(key, target = {}) {
    const pressed = event('keydown', { key });
    Object.defineProperty(pressed, 'target', { value: target });
    this.document.dispatchEvent(pressed);
    await settle();
  }
  async go(hash) {
    this.window.location.hash = hash;
    await settle();
  }
  get text() {
    const read = (node) =>
      node.hidden ? '' : node.childNodes ? node.childNodes.map(read).join(' ') : node.textContent;
    return read(this.root);
  }
  get unsaved() {
    const leaving = event('beforeunload');
    this.window.dispatchEvent(leaving);
    return leaving.defaultPrevented;
  }
  async judgeAll() {
    await this.click('Right swear, cut too long or short');
    this.all((n) => n.textContent === 'Not a swear')[1].dispatchEvent(event('click'));
    await settle();
  }
}

const second = (changes = {}) => flag({ id: B, position: 70, ...changes });

describe('the review page', () => {
  let bench;
  beforeEach(async () => (bench = await new Bench(flag(), second()).start(`#${A}`)));

  it('lists the flags', () => assert.match(bench.text, /To review \(2\)/));
  it('opens the one in the address', () => assert.match(bench.text, /Bad cut at 0:50/));
  it('links to the video at the clip’s start', () => {
    const link = bench.one((n) => n.textContent.startsWith('Open on YouTube at 0:22'), 'the link');
    assert.equal(link.href, 'https://www.youtube.com/watch?v=jNQXAC9IVRw&t=22s');
  });
  it('says what stops saving, and does not save', () => {
    assert.match(bench.text, /27\.400 needs a verdict/);
    assert.equal(bench.button('Save review').disabled, true);
  });
  it('plays from the region’s start', async () => {
    await bench.click('Play');
    assert.deepEqual(bench.player.plays, [[23.5, 30.51]]);
  });
  it('switches what is muted while playing', async () => {
    await bench.click('Play');
    await bench.click('As cut today');
    assert.equal(bench.player.muted.length, 3);
    assert.equal(bench.player.plays.length, 1);
  });
  it('is not unsaved for being looked at', () => assert.equal(bench.unsaved, false));

  describe('with every cut judged', () => {
    beforeEach(() => bench.judgeAll());

    it('still asks for the edges', () => {
      assert.match(bench.text, /Check the start and end of “damn”/);
      assert.equal(bench.button('Save review').disabled, true);
    });
    it('says an unchecked edge is one', () =>
      assert.equal(bench.edge('Start of “damn”').getAttribute('aria-valuetext'), '27.620 seconds, not checked yet'));
    it('nudges an edge with the arrow keys', async () => {
      bench.edge('Start of “damn”').dispatchEvent(event('keydown', { key: 'ArrowRight' }));
      assert.equal(bench.edge('Start of “damn”').getAttribute('aria-valuetext'), '27.630 seconds');
    });
    it('drags an edge', async () => {
      const edge = bench.edge('End of “damn”');
      const node = (type, clientX) => edge.dispatchEvent(event(type, { clientX, button: 0, pointerId: 1 }));
      node('pointerdown', 500);
      node('pointermove', 520);
      node('pointerup', 520);
      assert.ok(Number(edge.getAttribute('aria-valuenow')) > 28.11);
    });
    it('does not take a click on an edge for a check of it', () => {
      const edge = bench.edge('End of “damn”');
      edge.dispatchEvent(event('pointerdown', { clientX: 5, button: 0, pointerId: 1 }));
      edge.dispatchEvent(event('pointerup', { clientX: 6 }));
      assert.match(edge.getAttribute('aria-valuetext'), /not checked/);
    });
    it('takes a typed time', async () => {
      await bench.type(bench.field('Start'), '27.7');
      assert.equal(bench.edge('Start of “damn”').getAttribute('aria-valuenow'), '27.7');
    });
    it('refuses a typed time that cannot be, and says why', async () => {
      await bench.type(bench.field('Start'), '29');
      assert.match(bench.text, /before the end/);
      assert.equal(bench.edge('Start of “damn”').getAttribute('aria-valuenow'), '27.62');
    });
    it('sets an edge at the playhead with [', async () => {
      await bench.click('Play');
      bench.player.at = 27.9;
      await bench.key('[');
      assert.equal(bench.edge('Start of “damn”').getAttribute('aria-valuenow'), '27.9');
    });
    it('leaves the keys to a text field', async () => {
      await bench.key('Delete', { tagName: 'INPUT' });
      assert.match(bench.text, /damn/);
      await bench.key(' ', { tagName: 'TEXTAREA' });
      assert.equal(bench.player.plays.length, 0);
    });
    it('removes a swear with Delete and gives it back', async () => {
      await bench.key('Delete');
      assert.match(bench.text, /none is marked for it/);
      await bench.click('Undo');
      assert.match(bench.text, /Check the start and end/);
    });
    it('takes back its offer to undo once something else has changed', async () => {
      await bench.key('Delete');
      await bench.click('Not a swear');
      assert.equal(bench.all((n) => n.textContent === 'Undo').length, 0);
    });
    it('plays an edge and puts the playhead back', async () => {
      await bench.click('Play the end of “damn”');
      const [[from, to]] = bench.player.plays;
      assert.ok(Math.abs(from - 27.81) < 1e-9 && Math.abs(to - 28.41) < 1e-9);
      bench.player.playing = false;
      bench.page.ended(to);
      assert.match(bench.text, /23\.500 s, 0:45 in the video/);
    });
    it('keeps the marks when the note is saved', async () => {
      await bench.type(bench.one((n) => n.tagName === 'TEXTAREA', 'the note'), 'odd');
      await bench.click('Save note');
      assert.deepEqual(bench.sent, [['note', A, 'odd']]);
      assert.match(bench.text, /Check the start and end of “damn”/);
      assert.equal(bench.unsaved, true);
    });
    it('keeps what was typed while the note was being saved', async () => {
      let release;
      bench.hold = new Promise((resolve) => (release = resolve));
      const note = bench.one((n) => n.tagName === 'TEXTAREA', 'the note');
      await bench.type(note, 'odd');
      await bench.click('Save note');
      await bench.type(note, 'odd one');
      release();
      await settle();
      assert.equal(note.value, 'odd one');
      assert.match(bench.text, /Not saved yet/);
    });
    it('keeps the marks while another flag is looked at', async () => {
      await bench.go(B);
      assert.doesNotMatch(bench.text, /Check the start and end/);
      assert.match(bench.text, /unsaved changes/);
      assert.equal(bench.unsaved, true);
      await bench.go(A);
      assert.match(bench.text, /Check the start and end of “damn”/);
    });
    it('keeps the marks when saving fails', async () => {
      await bench.click('Accept both');
      bench.fail = new ApiError('The disk is full.');
      await bench.click('Save review');
      assert.match(bench.text, /The disk is full\. Nothing is lost/);
      assert.equal(bench.unsaved, true);
      assert.equal(bench.button('Save review').disabled, false);
    });
    it('discards only when told to', async () => {
      bench.answer = false;
      await bench.click('Discard changes');
      assert.equal(bench.unsaved, true);
      bench.answer = true;
      await bench.click('Discard changes');
      assert.equal(bench.unsaved, false);
    });

    describe('and saved', () => {
      beforeEach(async () => {
        await bench.click('Accept both');
        await bench.click('Save review');
      });
      it('sends the review', () => {
        const [[what, id, body]] = bench.sent;
        assert.deepEqual([what, id, body.outcome, body.cuts.length], ['review', A, 'marked', 2]);
        assert.deepEqual(body.swears, [{ phrase: 'damn', start: 27.62, end: 28.11 }]);
      });
      it('says so, with nothing left unsaved', () => {
        assert.match(bench.text, /Saved\. .*1 swear marked/);
        assert.equal(bench.unsaved, false);
      });
      it('offers the next', async () => {
        await bench.click('Review the next one');
        assert.match(bench.text, /Bad cut at 1:10/);
      });
      it('can be changed and saved again', async () => {
        bench.edge('End of “damn”').dispatchEvent(event('keydown', { key: 'ArrowRight' }));
        await bench.click('Save changed review');
        assert.equal(bench.sent[1][2].swears[0].end, 28.12);
      });
    });
  });

  it('adds a missed swear over a selection, and says when it is off the list', async () => {
    const wave = bench.one((n) => n.className === 'wave', 'the wave');
    wave.dispatchEvent(event('pointerdown', { clientX: 100, button: 0, pointerId: 1 }));
    wave.dispatchEvent(event('pointermove', { clientX: 200 }));
    wave.dispatchEvent(event('pointerup', { clientX: 200 }));
    await bench.click('Add a missed swear');
    await bench.type(bench.field('Word'), 'heck');
    for (const no of bench.all((n) => n.textContent === 'Not a swear')) no.dispatchEvent(event('click'));
    await bench.click('Save review');
    assert.match(bench.text, /Not on your Bad Words List\. It is kept in this review but not scored/);
  });

  it('asks before "stayed silent" replaces marks, and not otherwise', async () => {
    await bench.click('Stayed silent, but no cut here');
    assert.deepEqual(bench.asked, []);
    assert.deepEqual(bench.sent, [['review', A, { outcome: 'silent_no_cut' }]]);
    await bench.go(B);
    await bench.judgeAll();
    await bench.click('Stayed silent, but no cut here');
    assert.equal(bench.asked.length, 1);
  });

  it('deletes only when told to', async () => {
    bench.answer = false;
    await bench.click('Delete flag');
    assert.deepEqual(bench.sent, []);
    bench.answer = true;
    await bench.click('Delete flag');
    assert.deepEqual(bench.sent, [['remove', A]]);
    assert.match(bench.text, /To review \(1\)/);
  });

  it('copies the record', async () => {
    const details = bench.one((n) => n.tagName === 'DETAILS', 'the details');
    details.open = true;
    details.dispatchEvent(event('toggle'));
    assert.match(bench.text, /gate reason/);
    await bench.click('Copy as JSON');
    assert.equal(JSON.parse(bench.window.copied).id, A);
  });

  it('asks in a dialog of its own when given no other way', async () => {
    const { document, window, root, api, player } = new Bench(flag());
    document.createElement = ((create) => (tag) =>
      Object.assign(create.call(document, tag), {
        showModal() {},
        close(value) {
          this.returnValue = value;
          this.dispatchEvent(event('close'));
        },
      }))(document.createElement);
    window.location.hash = A;
    await createReviewPage({ document, window, root, api, player }).start();
    const press = async (test) => {
      [...root.walk()].find(test).dispatchEvent(event('click'));
      await settle();
    };
    await press((n) => n.textContent === 'Delete flag');
    await press((n) => n.textContent === 'Delete flag' && n.parentNode.parentNode.tagName === 'DIALOG');
    assert.equal((await api.list()).length, 0);
  });

  it('puts the record where it can be copied by hand when the browser refuses', async () => {
    bench.window.navigator.clipboard.writeText = async () => {
      throw new Error('denied');
    };
    const details = bench.one((n) => n.tagName === 'DETAILS', 'the details');
    details.open = true;
    details.dispatchEvent(event('toggle'));
    await bench.click('Copy as JSON');
    const box = bench.one((n) => n.getAttribute('aria-label') === 'The flag as JSON', 'the record');
    assert.equal(JSON.parse(box.value ?? '').id, A);
  });

  it('says when a flag is not there', async () => {
    await bench.go('20261225-000000-00000000');
    assert.match(bench.text, /There is no such flag/);
  });
});

describe('a flag without its audio', () => {
  const pending = flag({ clip: { status: 'pending', error: null, start: null, end: null }, judge: null });
  let bench;
  beforeEach(async () => (bench = await new Bench(pending).start(`#${A}`)));
  const tick = async () => {
    bench.window.timers.findLast((timer) => timer.run && timer.wait < 5000)?.run();
    await settle();
  };

  it('says it is coming', () => assert.match(bench.text, /Getting the audio/));
  it('is asked about again until it is there, keeping the note', async () => {
    await bench.type(bench.one((n) => n.tagName === 'TEXTAREA', 'the note'), 'odd');
    bench.flags.set(A, flag());
    await tick();
    assert.match(bench.text, /needs a verdict/);
    assert.equal(bench.one((n) => n.tagName === 'TEXTAREA', 'the note').value, 'odd');
  });
  it('gives the reason it failed and tries again', async () => {
    bench.flags.set(A, { ...pending, clip: { ...pending.clip, status: 'failed', error: 'Video unavailable.' } });
    await tick();
    assert.match(bench.text, /Video unavailable\./);
    await bench.click('Try again');
    assert.deepEqual(bench.sent, [['capture', A]]);
    assert.match(bench.text, /Getting the audio/);
  });
  it('can still be called silent', async () => {
    await bench.click('Stayed silent, but no cut here');
    assert.equal(bench.sent.length, 1);
  });
});

describe('text from a video', () => {
  it('is only ever text, and a strange address no link', async () => {
    const title = '<img src=x onerror=alert(1)>';
    const { video } = flag();
    const bench = await new Bench(
      flag({ video: { ...video, title, clip_url: 'javascript:alert(1)', watch_url: 'https://evil.example/' }, judge: judge() }),
    ).start(`#${A}`);
    assert.ok(bench.text.includes(title));
    assert.equal(bench.all((n) => n.tagName === 'IMG').length, 0);
    assert.equal(bench.all((n) => /javascript|evil/.test(n.href)).length, 0);
  });
});

describe('the server', () => {
  it('is told it is JSON even with no body', async () => {
    const calls = [];
    const api = createApi(async (...call) => (calls.push(call), { ok: true, json: async () => ({}) }));
    await api.remove(A);
    await api.capture(A);
    assert.deepEqual(calls.map(([path, o]) => [o.method, path, o.headers['Content-Type'], o.body]), [
      ['DELETE', `/flags/${A}`, 'application/json', undefined],
      ['POST', `/flags/${A}/capture`, 'application/json', undefined],
    ]);
  });
  it('has its own sentence passed on', () =>
    assert.rejects(
      createApi(async () => ({ ok: false, status: 409, json: async () => ({ detail: 'No.' }) })).capture(A),
      (error) => error.message === 'No.' && error.status === 409,
    ));
  it('is said to be gone when it does not answer', () =>
    assert.rejects(createApi(async () => { throw new TypeError(); }).list(), /did not answer/));
});
