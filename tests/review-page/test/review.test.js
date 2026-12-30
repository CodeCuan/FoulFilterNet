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
  /** What was asked about videos, in order, and what is answered: a value, or an error thrown. */
  asks = [];
  session = null;
  answers = [];
  made = 0;
  /** The time, ms; `tick` moves it on. */
  clock = 1e12;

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
      categorize: async (id, category) => (await write('category', id, category), put(id, { category: category || null })),
      note: async (id, note) => (await write('note', id, note), put(id, { note })),
      review: async (id, body) => (
        await write('review', id, body), put(id, { review: stored(body, (phrase) => phrase !== 'heck') })
      ),
      capture: async (id) => (await write('capture', id), put(id, { clip: { status: 'pending' }, judge: null })),
      remove: async (id) => (await write('remove', id), void this.flags.delete(id)),
      clip: async () => new ArrayBuffer(8),
      watching: async (...call) => (this.asks.push(['watching', ...call]), this.session),
      // As the server does: whoever asks, the session is then there, and at work.
      watch: async (...call) => {
        this.asks.push(['watch', ...call]);
        this.session = { state: 'fetching' };
      },
      samples: async (request) => {
        this.asks.push(['samples', request.requestId, request.videoId, request.count]);
        const answer = this.answers.length > 1 ? this.answers.shift() : this.answers[0];
        if (answer instanceof Error) throw answer;
        return await answer;
      },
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
      rate: 1,
      setRate(rate) { this.rate = rate; },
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
      ...this, newId: () => `id-${++this.made}`, now: () => this.clock, ask: async (text) => (this.asked.push(text), this.answer),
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
    const details = bench.one((n) => n.className === 'details', 'the details');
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
    const details = bench.one((n) => n.className === 'details', 'the details');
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

const ID = 'jNQXAC9IVRw';
const sample = (changes = {}) => flag({
  kind: 'sample', request_id: 'id-1:49400', position: 49.4, sample: { from: 48.4, to: 51.4 },
  player_cuts: null, player: null,
  judge: judge({ position: 27.4, region: [26.4, 29.4], cuts: [{ start: 27.4, end: 28.4, phrase: 'damn', phrases: ['damn'], source: 'server' }] }),
  ...changes,
});
const run = { model: 'turbo', padding: 'off', started_at: null };
const variants = [
  { name: 'baseline', run, cuts: [{ start: 27.4, end: 28.4, phrase: 'damn' }] },
  { name: 'profiles', run, cuts: [{ start: 27.6, end: 28.05, phrase: 'damn' }] },
];
const review = stored({
  outcome: 'marked', region: [26.4, 29.4],
  cuts: [{ start: 27.4, end: 28.4, verdict: 'timing' }], swears: [{ phrase: 'damn', start: 27.6, end: 28.1 }],
});
const rows = (bench) =>
  bench.all((n) => n.tagName === 'TR').slice(1).map((row) => row.childNodes.map((cell) => cell.textContent));

describe('marking by ear', () => {
  let bench;
  const other = sample({ id: B, position: 70 });
  beforeEach(async () => (bench = await new Bench(sample(), other).start(`#${A}`)));
  const at = async (time) => {
    if (!bench.player.playing) await bench.click('Play');
    bench.player.at = time;
  };
  const drag = async (from, to) => {
    const wave = bench.one((n) => n.className === 'wave', 'the wave');
    // The view fits the region, 26.4 to 29.4, with room at its sides; read it off an edge.
    const x = (time) => {
      const px = (label) => Number.parseFloat(bench.edge(label).style.left);
      const [a, b] = [px('Start of the stretch being judged'), px('End of the stretch being judged')];
      return a + ((time - 26.4) / 3) * (b - a);
    };
    wave.dispatchEvent(event('pointerdown', { clientX: x(from), button: 0, pointerId: 1 }));
    wave.dispatchEvent(event('pointermove', { clientX: x(to) }));
    wave.dispatchEvent(event('pointerup', { clientX: x(to) }));
    await settle();
  };
  const value = (label) => Number(bench.edge(label).getAttribute('aria-valuenow'));

  it('needs no verdict first', async () => {
    await at(27.6);
    await bench.click('Swear starts here');
    assert.equal(value('Start of “damn”'), 27.6);
    assert.equal(bench.button('Right swear, cut too long or short').getAttribute('aria-pressed'), 'true');
  });
  it('goes on playing', async () => {
    await at(27.6);
    await bench.click('Swear starts here');
    assert.equal(bench.player.playing, true);
  });
  it('says what is still to be placed', async () => {
    await at(27.6);
    await bench.click('Swear starts here');
    assert.match(bench.text, /Now press “Swear ends here” where “damn” stops/);
  });
  it('is done with the two edges', async () => {
    await at(27.6);
    await bench.click('Swear starts here');
    await at(28.1);
    await bench.click('Swear ends here');
    assert.match(bench.text, /“damn” is marked: 27\.600 to 28\.100, 0\.50 s/);
    assert.equal(bench.button('Save and next').disabled, false);
  });
  it('is one step to undo', async () => {
    await at(27.6);
    await bench.click('Swear starts here');
    const undo = event('keydown', { key: 'z', ctrlKey: true });
    Object.defineProperty(undo, 'target', { value: {} });
    bench.document.dispatchEvent(undo);
    await settle();
    assert.equal(bench.unsaved, false);
  });
  it('takes both edges from a drag', async () => {
    await drag(27.6, 28.1);
    await bench.click('This is the swear');
    assert.ok(Math.abs(value('Start of “damn”') - 27.6) < 0.005);
    assert.ok(Math.abs(value('End of “damn”') - 28.1) < 0.005);
    assert.equal(bench.button('Save and next').disabled, false);
  });
  it('offers a drag as the swear only when there is one', () =>
    assert.equal(bench.all((n) => n.textContent === 'This is the swear').length, 0));
  it('plays just what is marked', async () => {
    await at(27.6);
    await bench.click('Swear starts here');
    await at(28.1);
    await bench.click('Swear ends here');
    await bench.click('Hear just the swear');
    assert.deepEqual(bench.player.plays.at(-1), [27.6, 28.1]);
  });
  it('saves and goes to the next', async () => {
    await drag(27.6, 28.1);
    await bench.click('This is the swear');
    await bench.click('Save and next');
    assert.equal(bench.sent[0][0], 'review');
    assert.equal(bench.window.location.hash, `#${B}`);
  });
  it('stays when saving fails', async () => {
    await drag(27.6, 28.1);
    await bench.click('This is the swear');
    bench.fail = new ApiError('The disk is full.');
    await bench.click('Save and next');
    assert.equal(bench.window.location.hash, `#${A}`);
    assert.match(bench.text, /Nothing is lost/);
  });
  it('takes the swears of one cut one at a time, and says which', async () => {
    const burst = sample({
      judge: judge({ region: [26.4, 29.4], cuts: [{ start: 27.4, end: 28.4, phrase: 'damn, damn', phrases: ['damn', 'damn'], source: 'server' }] }),
    });
    bench = await new Bench(burst).start(`#${A}`);
    assert.match(bench.text, /2 swears under one cut, to mark one at a time\. .* where the first begins/);
    await drag(27.5, 27.8);
    await bench.click('This is the swear');
    assert.match(bench.text, /where “damn” \(2 of 2\) begins/);
  });
  it('cannot be saved before it is marked', () =>
    assert.equal(bench.button('Save and next').disabled, true));

  describe('the speed', () => {
    it('is full to begin with', () =>
      assert.equal(bench.button('Full speed').getAttribute('aria-pressed'), 'true'));
    it('is set', async () => {
      await bench.click('Half speed');
      assert.equal(bench.player.rate, 0.5);
      assert.equal(bench.button('Half speed').getAttribute('aria-pressed'), 'true');
    });
    it('is stepped with the keys', async () => {
      await bench.key(',');
      assert.equal(bench.player.rate, 0.75);
      await bench.key('.');
      assert.equal(bench.player.rate, 1);
    });
    it('stays for the next clip', async () => {
      await bench.click('Half speed');
      await bench.go(B);
      assert.equal(bench.button('Half speed').getAttribute('aria-pressed'), 'true');
    });
  });
});

describe('a sample', () => {
  let bench;
  beforeEach(async () => (bench = await new Bench(sample({ variants })).start(`#${A}`)));
  const mark = () => bench.click('Right swear, cut too long or short');

  it('is called a swear, not a flag', () => {
    assert.match(bench.text, /Swear at 0:49/);
    assert.match(bench.text, /· added /);
    assert.doesNotMatch(bench.text, /flagged here|Stayed silent/);
  });
  it('is marked from the cut’s edges, not the word’s', async () => {
    await mark();
    assert.equal(bench.edge('Start of “damn”').getAttribute('aria-valuenow'), '27.4');
    assert.equal(bench.edge('End of “damn”').getAttribute('aria-valuenow'), '28.4');
  });
  it('still asks for the edges', async () => {
    await mark();
    assert.match(bench.text, /Placed at the edges of the cut/);
    assert.equal(bench.button('Save review').disabled, true);
  });
  it('is deleted as a clip', async () => {
    await bench.click('Delete clip');
    assert.match(bench.asked[0], /this clip/);
    assert.match(bench.text, /Clip deleted/);
  });

  describe('before it is reviewed', () => {
    it('offers no other way of cutting', () =>
      assert.doesNotMatch(bench.text, /Baseline|Word profiles|How each way of cutting does here/));
    it('does not give them away in what is recorded', async () => {
      const details = bench.one((n) => n.className === 'details', 'the details');
      details.open = true;
      details.dispatchEvent(event('toggle'));
      await bench.click('Copy as JSON');
      assert.doesNotMatch(bench.text, /27\.6 to 28\.05|baseline/);
      assert.doesNotMatch(bench.window.copied, /baseline/);
    });
  });

  describe('once it is', () => {
    beforeEach(async () => {
      await mark();
      await bench.type(bench.field('Start'), '27.6');
      await bench.type(bench.field('End'), '28.1');
      await bench.click('Save review');
    });
    it('shows how each way of cutting does', () =>
      assert.deepEqual(rows(bench), [
        ['Baseline turbo, off', '1 of 1', '0.000 s', '0.500 s', '0'],
        ['Word profiles turbo, off', '0 of 1', '0.050 s', '0.000 s', '0'],
      ]));
    it('plays them', async () => {
      await bench.click('Word profiles');
      await bench.click('Play');
      assert.deepEqual(bench.player.muted, [{ start: 27.6, end: 28.05 }]);
    });
    it('draws the one being heard', async () => {
      await bench.click('Word profiles');
      assert.match(bench.text, /Word profiles, 0\.45 s/);
      await bench.click('Original');
      assert.doesNotMatch(bench.text, /Word profiles, 0\.45 s/);
    });
    it('says which is being heard', async () => {
      await bench.click('Baseline');
      assert.equal(bench.button('Baseline').getAttribute('aria-pressed'), 'true');
      assert.equal(bench.button('Original').getAttribute('aria-pressed'), 'false');
    });
  });
});

describe('a flag kept as silent', () => {
  it('offers no other way of cutting: it can still be marked', async () => {
    const bench = await new Bench(flag({ variants, review: stored({ outcome: 'silent_no_cut' }) })).start(`#${A}`);
    assert.doesNotMatch(bench.text, /Baseline/);
  });
});

describe('going on to a clip without what was being heard', () => {
  it('goes back to the original', async () => {
    const bench = await new Bench(sample({ variants, review }), second()).start(`#${A}`);
    await bench.click('Word profiles');
    await bench.go(B);
    assert.equal(bench.button('Original').getAttribute('aria-pressed'), 'true');
    await bench.click('Play');
    assert.deepEqual(bench.player.muted, []);
  });
});

describe('all clips together', () => {
  const C = '20261225-115800-00000003';
  const third = { ...variants[1], name: 'wide', cuts: [{ start: 27, end: 29, phrase: 'damn' }] };

  it('counts samples and flags apart, and how many are in both reports', async () => {
    const bench = await new Bench(
      sample({ variants, review }),
      sample({ id: B, variants: [variants[0]], review }),
      flag({ id: C, variants, review }),
    ).start();
    assert.match(bench.text, /Swears added from videos\s+1 of 2 reviewed clips/);
    assert.match(bench.text, /Flags\s+1 of 1 reviewed clip\b/);
    assert.equal(rows(bench).length, 5); // Two tables: the second's heading is among them.
  });
  it('says what the samples cannot show', async () => {
    const bench = await new Bench(sample({ variants, review })).start();
    assert.match(bench.text, /Swears today’s filter found\. This says nothing about ones it missed\./);
  });
  it('compares one other at a time', async () => {
    const bench = await new Bench(sample({ variants: [...variants, third], review })).start();
    assert.doesNotMatch(bench.one((n) => n.tagName === 'TBODY', 'the table').textContent, /Wide/);
    await bench.click('Wide');
    assert.deepEqual(rows(bench).map(([name]) => name), ['Baseline turbo, off', 'Wide turbo, off']);
    assert.equal(bench.button('Wide').getAttribute('aria-pressed'), 'true');
  });
  it('says how to make reports when there are none', async () => {
    const bench = await new Bench(sample({ variants: [], review })).start();
    assert.match(bench.text, /make two reports/);
  });
  it('is not there before anything is reviewed, nor while a clip is open', async () => {
    const none = await new Bench(sample({ variants })).start();
    assert.doesNotMatch(none.text, /How each way of cutting does over all/);
    const open = await new Bench(sample({ variants, review })).start(`#${A}`);
    assert.doesNotMatch(open.text, /How each way of cutting does over all/);
  });
  it('is gone back to from the list, and read again', async () => {
    const bench = await new Bench(sample({ variants: [], review })).start(`#${A}`);
    bench.flags.set(A, sample({ variants, review }));
    await bench.go(bench.one((n) => n.textContent === 'All clips together', 'the way back').href);
    assert.match(bench.text, /1 of 1 reviewed clip/);
  });
  it('says so when the clips cannot be read', async () => {
    const bench = new Bench(sample({ variants, review }));
    bench.api.get = async () => { throw new ApiError('FoulFilter did not answer.'); };
    await bench.start();
    assert.match(bench.text, /could not be read\. FoulFilter did not answer/);
  });
});

describe('adding swears from a video', () => {
  let bench;
  beforeEach(async () => {
    bench = await new Bench().start();
    bench.answers = [{ heard: 1, wanted: 10, ids: [], done: false }];
  });
  const link = () => bench.field('YouTube link');
  const press = async (typed = `https://youtu.be/${ID}`) => {
    await bench.type(link(), typed);
    await bench.click('Add');
  };
  const waiting = () => bench.window.timers.filter((timer) => timer.run && timer.wait === 3000);
  const tick = async () => {
    bench.clock += 3000;
    const [timer] = waiting();
    const { run } = timer;
    timer.run = null;
    run();
    await settle();
  };
  const names = () => bench.asks.map(([name]) => name);

  it('starts the video and asks, with the count typed', async () => {
    await bench.type(bench.one((n) => n.getAttribute('aria-label') === 'How many swears', 'the count'), '4');
    await press();
    assert.deepEqual(bench.asks, [['watching', ID], ['watch', ID], ['samples', 'id-1', ID, 4]]);
  });
  it('counts up', async () => {
    await press();
    assert.match(bench.text, /Listening… heard 1 of 10/);
    bench.answers = [{ heard: 4, wanted: 10, ids: [], done: false }];
    await tick();
    assert.match(bench.text, /Listening… heard 4 of 10/);
  });
  it('is the same request each time', async () => {
    await press();
    await tick();
    assert.deepEqual(names(), ['watching', 'watch', 'samples', 'samples']);
    assert.deepEqual(bench.asks[3], bench.asks[2]);
  });
  it('keeps the session going, but seldom: each time moves its playhead to the start', async () => {
    await press();
    for (let i = 0; i < 14; i++) await tick();
    assert.equal(names().filter((name) => name === 'watch').length, 1);
    await tick();
    assert.equal(names().filter((name) => name === 'watch').length, 2);
  });
  it('starts the session again at once after no answer: the service may have restarted', async () => {
    await press();
    bench.answers = [new ApiError('FoulFilter did not answer.'), { heard: 1, wanted: 10, ids: [], done: false }];
    await tick();
    await tick();
    assert.deepEqual(names().slice(3), ['samples', 'watch', 'samples']);
  });
  for (const state of ['queued', 'fetching', 'preparing', 'transcribing']) {
    it(`leaves a session that is ${state} to whoever is watching`, async () => {
      bench.session = { state };
      await press();
      await tick();
      assert.deepEqual(names(), ['watching', 'samples', 'watching', 'samples']);
    });
  }
  it('says it is waiting for them, and that the count may stand still', async () => {
    bench.session = { state: 'transcribing' };
    bench.answers = [{ heard: 0, wanted: 10, ids: [], done: false }];
    await press();
    assert.match(bench.text, /already being filtered/);
    assert.match(bench.text, /heard 0 of 10/);
    assert.match(bench.text, /can stay at 0 until nearly all of it is heard/);
  });
  it('says no such thing of its own session', async () => {
    await press();
    assert.doesNotMatch(bench.text, /already being filtered/);
  });
  it('takes over when they leave', async () => {
    bench.session = { state: 'transcribing' };
    await press();
    bench.session = null;
    await tick();
    assert.deepEqual(names().slice(2), ['watching', 'watch', 'samples']);
  });
  it('does not try again a fetch that failed while they watched', async () => {
    bench.session = { state: 'fetching' };
    await press();
    bench.session = { state: 'failed' };
    bench.answers = [new ApiError('Sign in to confirm you’re not a bot.', 409)];
    await tick();
    assert.deepEqual(names().slice(2), ['watching', 'samples']);
    assert.equal(waiting().length, 0);
  });
  it('tries again one that failed before, being asked to', async () => {
    bench.session = { state: 'failed' };
    await press();
    assert.deepEqual(names(), ['watching', 'watch', 'samples']);
  });
  it('starts one again that is no longer working', async () => {
    bench.session = { state: 'complete' };
    await press();
    assert.deepEqual(names(), ['watching', 'watch', 'samples']);
  });
  it('stops at the answer, and lists the clips', async () => {
    await press();
    bench.flags.set(A, sample({ clip: { status: 'captured', error: null, start: 22, end: 72 } }));
    bench.answers = [{ heard: 1, wanted: 10, ids: [A], done: true }];
    await tick();
    assert.equal(waiting().length, 0);
    assert.match(bench.text, /Added 1 swear in 1 clip\. That is all there are\./);
    assert.match(bench.text, /To review \(1\)/);
  });
  it('stops at a refusal, and gives the reason', async () => {
    await press();
    bench.answers = [new ApiError('Sign in to confirm you’re not a bot.', 409)];
    await tick();
    assert.equal(waiting().length, 0);
    assert.match(bench.text, /Sign in to confirm/);
    assert.equal(bench.button('Add').disabled, false);
  });
  it('asks again when there was no answer, as the same request', async () => {
    bench.answers = [new ApiError('FoulFilter did not answer.'), { heard: 2, wanted: 10, ids: [], done: false }];
    await press();
    assert.match(bench.text, /did not answer\. Trying again/);
    await tick();
    assert.match(bench.text, /heard 2 of 10/);
    assert.deepEqual(bench.asks.at(-1), ['samples', 'id-1', ID, 10]);
  });
  it('stops when told to', async () => {
    await press();
    await bench.click('Stop');
    assert.equal(waiting().length, 0);
    assert.equal(bench.document.activeElement, bench.button('Add'));
  });
  it('stops when the page is left', async () => {
    await press();
    bench.window.dispatchEvent(event('pagehide'));
    assert.equal(waiting().length, 0);
  });
  it('does not go on when the page is left with a question still out', async () => {
    let answer;
    bench.answers = [new Promise((resolve) => (answer = resolve))];
    await press();
    bench.window.dispatchEvent(event('pagehide'));
    answer({ heard: 1, wanted: 10, ids: [], done: false });
    await settle();
    assert.equal(waiting().length, 0);
  });
  it('is another request the next time', async () => {
    await press();
    await bench.click('Stop');
    await bench.click('Add');
    assert.equal(bench.asks.at(-1)[1], 'id-2');
  });
  it('goes on with its own session the next time, though that is at work', async () => {
    await press();
    await bench.click('Stop');
    await bench.click('Add');
    assert.deepEqual(names().slice(3), ['watch', 'samples']);
  });
  it('does not take a session for its own once that must have run out', async () => {
    await press();
    await bench.click('Stop');
    bench.clock += 120_000;
    await bench.click('Add');
    assert.deepEqual(names().slice(3), ['watching', 'samples']);
  });
  it('knows its own by the video', async () => {
    await press();
    await bench.click('Stop');
    await press('abcdefghijk');
    assert.deepEqual(names().slice(3), ['watching', 'samples']);
  });
  it('takes Enter in a field for Add', async () => {
    await bench.type(link(), ID);
    link().dispatchEvent(event('keydown', { key: 'Enter' }));
    await settle();
    assert.deepEqual(names(), ['watching', 'watch', 'samples']);
  });
  it('asks nothing for what is no link, and says so', async () => {
    await press('https://example.com/watch?v=jNQXAC9IVRw');
    assert.deepEqual(bench.asks, []);
    assert.match(bench.text, /not a link to a YouTube video/);
    assert.equal(link().getAttribute('aria-invalid'), 'true');
  });
  it('asks nothing for a count it cannot have', async () => {
    await bench.type(bench.one((n) => n.getAttribute('aria-label') === 'How many swears', 'the count'), '51');
    await press();
    assert.deepEqual(bench.asks, []);
    assert.match(bench.text, /Ask for 1 to 50 swears/);
  });
});

describe('coming back to the page', () => {
  const comeBack = async (bench) => {
    bench.document.dispatchEvent(event('visibilitychange'));
    await settle();
  };

  it('shows a report made meanwhile on the clip that is open', async () => {
    const bench = await new Bench(sample({ variants: [], review })).start(`#${A}`);
    assert.doesNotMatch(bench.text, /Word profiles/);
    bench.flags.set(A, sample({ variants, review }));
    await comeBack(bench);
    assert.equal(rows(bench).length, 2);
  });
  it('leaves an unsaved review and note as they were', async () => {
    const bench = await new Bench(sample({ variants: [] })).start(`#${A}`);
    await bench.click('Right swear, cut too long or short');
    await bench.type(bench.field('Start'), '27.6');
    const note = bench.one((n) => n.tagName === 'TEXTAREA', 'the note');
    await bench.type(note, 'Half typed');
    bench.flags.set(A, sample({ variants, note: 'From elsewhere' }));
    await comeBack(bench);
    assert.equal(bench.field('Start').value, '27.600');
    assert.equal(note.value, 'Half typed');
    assert.equal(bench.unsaved, true);
  });
  it('keeps what a save answered, though the clip was read before it', async () => {
    const bench = await new Bench(flag({ variants })).start(`#${A}`);
    await bench.judgeAll();
    for (const accept of bench.all((n) => n.tagName === 'BUTTON' && n.textContent === 'Accept')) accept.dispatchEvent(event('click'));
    await settle();
    const { get } = bench.api;
    let answer;
    bench.api.get = async (id) => {
      const old = await get(id);
      await new Promise((resolve) => (answer = resolve));
      return old;
    };
    await comeBack(bench);
    await bench.click('Save review');
    answer();
    await settle();
    assert.match(bench.text, /Review saved/);
    assert.equal(rows(bench).length, 2);
  });
  it('says nothing when the service is not there', async () => {
    const bench = await new Bench(sample({ variants, review })).start(`#${A}`);
    bench.api.get = async () => { throw new ApiError('FoulFilter did not answer.'); };
    await comeBack(bench);
    assert.doesNotMatch(bench.text, /did not answer/);
  });
});

describe('two reports not made alike', () => {
  const unlike = [variants[0], { ...variants[1], run: { ...run, model: 'base' } }];
  it('are warned of under a clip', async () => {
    const bench = await new Bench(sample({ variants: unlike, review })).start(`#${A}`);
    assert.match(bench.text, /not made alike: different models/);
  });
  it('are warned of over the totals', async () => {
    const bench = await new Bench(sample({ variants: unlike, review })).start();
    assert.match(bench.text, /not made alike: different models/);
  });
  it('are not when they are', async () => {
    const bench = await new Bench(sample({ variants, review })).start();
    assert.doesNotMatch(bench.text, /not made alike/);
  });
});

describe('text from a report', () => {
  it('is only ever text', async () => {
    const markup = '<img src=x onerror=alert(1)>';
    const bench = await new Bench(sample({
      review, variants: variants.map((variant) => ({ ...variant, run: { model: markup, padding: markup, started_at: markup } })),
    })).start(`#${A}`);
    assert.ok(bench.text.includes(markup));
    await bench.go('');
    assert.ok(bench.text.includes(markup));
    assert.equal(bench.all((n) => n.tagName === 'IMG').length, 0);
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
  it('is asked about a video, and for its swears', async () => {
    const calls = [];
    const api = createApi(async (path, o) => {
      calls.push([o.method, path, o.body && JSON.parse(o.body)]);
      return { ok: true, status: 202, json: async () => ({ heard: 1, wanted: 2, ids: [] }) };
    });
    await api.watching(ID);
    await api.watch(ID);
    const answer = await api.samples({ requestId: 'r', videoId: ID, count: 2 });
    assert.deepEqual(calls, [
      ['GET', `/watch/youtube/${ID}`, undefined],
      ['POST', '/watch', { provider: 'youtube', video_id: ID, position: 0 }],
      ['POST', '/flags/samples', { request_id: 'r', provider: 'youtube', video_id: ID, count: 2 }],
    ]);
    assert.deepEqual(answer, { heard: 1, wanted: 2, ids: [], done: false });
  });
  it('says the samples are made with a 201', async () => {
    const api = createApi(async () => ({ ok: true, status: 201, json: async () => ({ heard: 0, wanted: 2, ids: [] }) }));
    assert.equal((await api.samples({})).done, true);
  });
  it('has no session for a video it does not know', async () => {
    const api = createApi(async () => ({ ok: false, status: 404, json: async () => ({ detail: 'No.' }) }));
    assert.equal(await api.watching(ID), null);
  });
  it('has its own sentence passed on', () =>
    assert.rejects(
      createApi(async () => ({ ok: false, status: 409, json: async () => ({ detail: 'No.' }) })).capture(A),
      (error) => error.message === 'No.' && error.status === 409,
    ));
  it('is said to be gone when it does not answer', () =>
    assert.rejects(createApi(async () => { throw new TypeError(); }).list(), /did not answer/));
});

describe('the kind of clip', () => {
  const pressed = (bench, name) => bench.button(name).getAttribute('aria-pressed');
  it('is saved as soon as it is chosen', async () => {
    const bench = await new Bench(flag()).start(`#${A}`);
    assert.equal(pressed(bench, 'Ordinary'), 'true');
    await bench.click('Noisy');
    assert.deepEqual(bench.sent, [['category', A, 'noisy']]);
    assert.equal(pressed(bench, 'Noisy'), 'true');
    assert.match(bench.text, /scored by itself/);
  });
  it('is in the list', async () => {
    const bench = await new Bench(flag({ category: 'misheard' })).start();
    assert.match(bench.text, /Misheard, not a swear/);
  });
  it('can be taken back', async () => {
    const bench = await new Bench(flag({ category: 'noisy' })).start(`#${A}`);
    await bench.click('Ordinary');
    assert.deepEqual(bench.sent, [['category', A, '']]);
  });
  it('leaves an unsaved note as it was', async () => {
    const bench = await new Bench(flag()).start(`#${A}`);
    const note = bench.one((n) => n.tagName === 'TEXTAREA', 'the note');
    await bench.type(note, 'Half typed');
    await bench.click('Noisy');
    assert.equal(note.value, 'Half typed');
  });
  it('stays as it was when it cannot be saved', async () => {
    const bench = await new Bench(flag()).start(`#${A}`);
    bench.fail = new ApiError('No room.');
    await bench.click('Noisy');
    assert.equal(pressed(bench, 'Ordinary'), 'true');
    assert.match(bench.text, /No room/);
  });
});
