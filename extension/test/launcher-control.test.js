// launcher-control.js: what the service worker does with Doorman (D04). A
// fake Doorman client answers from a script; the settings, the switch, the
// snapshot store and the alarms are in-memory fakes; waiting is instant but
// recorded.

import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { DEFAULT_SETTINGS } from '../src/settings.js';
import { LAUNCHER_ALARM, createLauncherControl } from '../src/launcher-control.js';
import { START_POLL_LIMIT_MS, isStarting } from '../src/launcher.js';

const doormanState = (over = {}) => ({ desired: 'on', container: 'running', ready: true, detail: null, idleStopAt: null, ...over });
const ok = (over) => ({ ok: true, state: doormanState(over) });
const READY = ok();
const STARTING = ok({ container: 'starting', ready: false });
const STOPPED = ok({ desired: 'off', container: 'stopped', ready: false });
const IDLE_STOPPED = ok({ desired: 'off', container: 'stopped', ready: false, detail: 'Stopped at 10:53 UTC after 01:00:00 idle.' });
const BY_HAND = ok({ desired: 'off', container: 'running', ready: true, detail: 'Started outside Doorman.' });
const DOWN = { ok: false, error: { kind: 'unreachable', detail: 'Doorman is not reachable at http://localhost:8001 (Failed to fetch).' } };

/**
 * @param {object} [options]
 * @param {object} [options.settings]
 * @param {object[]} [options.states]  Answers to successive GET /state; the last repeats.
 * @param {object} [options.on]  The answer to POST /on.
 * @param {object} [options.off]  The answer to POST /off.
 * @param {object | null} [options.snapshot]  The stored snapshot at start.
 * @param {boolean} [options.deferStates]  GET /state waits for `answerState(...)`.
 */
function control({ settings = {}, states = [READY], on = STARTING, off = STOPPED, snapshot = null, deferStates = false } = {}) {
  const deferred = [];
  let current = { ...DEFAULT_SETTINGS, ...settings };
  let stored = snapshot;
  const calls = [];
  const urls = [];
  const saved = [];
  const waits = [];
  const alarms = new Map();
  let clock = 1_000_000;
  const queue = [...states];

  const h = {
    calls,
    urls,
    saved,
    waits,
    alarms,
    get settings() {
      return current;
    },
    get stored() {
      return stored;
    },
    /** The control as the worker builds it, and what the switch's storage change hands back to it. */
    control: null,
  };
  h.control = createLauncherControl({
    loadSettings: async () => current,
    // As chrome.storage does: the write, then the worker's onChanged hears it and calls switched().
    setEnabled: async (enabled) => {
      calls.push(`set ${enabled}`);
      const moved = current.enabled !== enabled;
      current = { ...current, enabled };
      if (moved) await h.control.switched(enabled);
      return enabled;
    },
    snapshots: {
      load: async () => stored,
      save: async (s) => {
        stored = s;
        saved.push(s);
      },
    },
    doorman: (baseUrl) => {
      urls.push(baseUrl);
      return {
        state: async () => {
          calls.push('GET /state');
          if (deferStates) return new Promise((resolve) => deferred.push(resolve));
          return queue.length > 1 ? queue.shift() : queue[0];
        },
        on: async () => (calls.push('POST /on'), on),
        off: async () => (calls.push('POST /off'), off),
      };
    },
    wait: async (ms) => {
      waits.push(ms);
      clock += ms;
    },
    now: () => clock,
    alarms: {
      get: async (name) => alarms.get(name),
      create: (name, info) => void alarms.set(name, info),
      clear: async (name) => alarms.delete(name),
    },
  });
  /** The user moves a switch: the setting changes, and the worker hears it. */
  h.userSets = async (enabled) => {
    current = { ...current, enabled };
    await h.control.switched(enabled);
  };
  /** refresh(), then the start it follows, if any. */
  h.refresh = async (options) => {
    const snapshot = await h.control.refresh(options);
    await h.control.settled();
    return snapshot;
  };
  /** Answer the oldest deferred GET /state. */
  h.answerState = (answer) => deferred.shift()(answer);
  h.doormanCalls = () => calls.filter((c) => /^(GET|POST)/.test(c));
  return h;
}

describe('launcher control: a user switches on', () => {
  it('calls POST /on', async () => {
    const h = control();
    await h.userSets(true);
    assert.equal(h.doormanCalls()[0], 'POST /on');
  });

  it('uses the launcher URL from the settings', async () => {
    const h = control({ settings: { launcherUrl: 'http://127.0.0.1:9001' } });
    await h.userSets(true);
    assert.equal(h.urls[0], 'http://127.0.0.1:9001');
  });

  it('polls /state until ready', async () => {
    const h = control({ states: [STARTING, STARTING, READY] });
    await h.userSets(true);
    assert.deepEqual(h.doormanCalls(), ['POST /on', 'GET /state', 'GET /state', 'GET /state']);
  });

  it('stores ready at the end', async () => {
    const h = control({ states: [STARTING, READY] });
    await h.userSets(true);
    assert.equal(h.stored.ready, true);
  });

  it('stores each poll, so the page and the popup follow it', async () => {
    const h = control({ states: [STARTING, STARTING, READY] });
    await h.userSets(true);
    assert.equal(h.saved.filter(isStarting).length >= 3, true);
  });

  it('waits a second between polls at first', async () => {
    const h = control({ states: [STARTING, STARTING, READY] });
    await h.userSets(true);
    assert.deepEqual(h.waits, [1000, 1000, 1000]);
  });

  it('backs off on a long start', async () => {
    const h = control({ states: [...Array(30).fill(STARTING), READY] });
    await h.userSets(true);
    assert.equal(h.waits.at(-1), 2000);
  });

  it('gives up polling after the limit', async () => {
    const h = control({ states: [STARTING] });
    await h.userSets(true);
    assert.ok(h.waits.reduce((a, b) => a + b, 0) <= START_POLL_LIMIT_MS + 5000);
  });

  it('does not poll when /on says it is ready already', async () => {
    const h = control({ on: READY });
    await h.userSets(true);
    assert.deepEqual(h.doormanCalls(), ['POST /on']);
  });

  it('says starting before /on answers, when Doorman was reachable last time', async () => {
    const h = control({ snapshot: { reachable: true, desired: 'off', container: 'stopped', ready: false, detail: null, idleStopAt: null, error: null, at: 1 } });
    await h.userSets(true);
    assert.equal(isStarting(h.saved[0]), true);
  });

  it('does not say starting first when Doorman was unreachable last time', async () => {
    const h = control({ on: DOWN, snapshot: { reachable: false, desired: null, container: null, ready: false, detail: null, idleStopAt: null, error: 'x', at: 1 } });
    await h.userSets(true);
    assert.deepEqual(h.saved.map((s) => s.reachable), [false]);
  });

  it('stores an unreachable Doorman and stops there (the switch works as before)', async () => {
    const h = control({ on: DOWN });
    await h.userSets(true);
    assert.deepEqual([h.stored.reachable, h.doormanCalls()], [false, ['POST /on']]);
  });

  it('keeps the periodic check while on', async () => {
    const h = control({ on: READY });
    await h.userSets(true);
    assert.deepEqual(h.alarms.get(LAUNCHER_ALARM), { periodInMinutes: 1 });
  });
});

describe('launcher control: a user switches off', () => {
  it('calls POST /off', async () => {
    const h = control({ settings: { enabled: true } });
    await h.userSets(false);
    assert.deepEqual(h.doormanCalls(), ['POST /off']);
  });

  it('stores what /off answered', async () => {
    const h = control();
    await h.userSets(false);
    assert.equal(h.stored.desired, 'off');
  });

  it('stops the periodic check', async () => {
    const h = control({ on: READY });
    await h.userSets(true);
    await h.userSets(false);
    assert.equal(h.alarms.has(LAUNCHER_ALARM), false);
  });

  it('stops a poll in progress (Doorman no longer says starting)', async () => {
    const h = control({ states: [STARTING, STARTING, STOPPED] });
    await h.userSets(true);
    assert.equal(h.doormanCalls().filter((c) => c === 'GET /state').length, 3);
  });
});

describe('launcher control: launcher control turned off in the options', () => {
  it('never calls Doorman when switched on', async () => {
    const h = control({ settings: { launcherEnabled: false } });
    await h.userSets(true);
    assert.deepEqual(h.doormanCalls(), []);
  });

  it('never calls Doorman when switched off', async () => {
    const h = control({ settings: { launcherEnabled: false } });
    await h.userSets(false);
    assert.deepEqual(h.doormanCalls(), []);
  });

  it('never calls Doorman to refresh', async () => {
    const h = control({ settings: { launcherEnabled: false } });
    await h.refresh();
    assert.deepEqual(h.doormanCalls(), []);
  });

  it('refreshes to nothing', async () => {
    const h = control({ settings: { launcherEnabled: false } });
    assert.equal(await h.refresh(), null);
  });

  it('keeps no periodic check', async () => {
    const h = control({ settings: { launcherEnabled: false } });
    await h.userSets(true);
    assert.equal(h.alarms.has(LAUNCHER_ALARM), false);
  });
});

describe('launcher control: refresh (popup, alarm, a watch page)', () => {
  it('reads /state', async () => {
    const h = control();
    await h.refresh();
    assert.deepEqual(h.doormanCalls(), ['GET /state']);
  });

  it('stores it', async () => {
    const h = control();
    await h.refresh();
    assert.equal(h.stored.ready, true);
  });

  it('returns the snapshot', async () => {
    const h = control();
    assert.equal((await h.refresh()).container, 'running');
  });

  it('switches the extension off after an idle stop', async () => {
    const h = control({ states: [IDLE_STOPPED] });
    await h.refresh();
    assert.equal(h.settings.enabled, false);
  });

  it('does not call POST /off for an off it adopted (no loop)', async () => {
    const h = control({ states: [IDLE_STOPPED] });
    await h.refresh();
    assert.deepEqual(h.doormanCalls(), ['GET /state']);
  });

  it('leaves the extension on for a container started by hand', async () => {
    const h = control({ states: [BY_HAND] });
    await h.refresh();
    assert.equal(h.settings.enabled, true);
  });

  it('leaves the switch alone when Doorman is unreachable', async () => {
    const h = control({ states: [DOWN] });
    await h.refresh();
    assert.deepEqual([h.settings.enabled, h.calls.filter((c) => c.startsWith('set'))], [true, []]);
  });

  it('does not switch on for Doorman outside startup', async () => {
    const h = control({ settings: { enabled: false }, states: [READY] });
    await h.refresh();
    assert.equal(h.settings.enabled, false);
  });

  it('switches on at startup when Doorman wants on', async () => {
    const h = control({ settings: { enabled: false }, states: [READY] });
    await h.refresh({ startup: true });
    assert.equal(h.settings.enabled, true);
  });

  it('does not call POST /on for an on it adopted', async () => {
    const h = control({ settings: { enabled: false }, states: [READY] });
    await h.refresh({ startup: true });
    assert.deepEqual(h.doormanCalls(), ['GET /state']);
  });

  it('follows a start it adopted until ready', async () => {
    const h = control({ settings: { enabled: false }, states: [STARTING, STARTING, READY] });
    await h.refresh({ startup: true });
    assert.equal(h.stored.ready, true);
  });

  it('polls when it finds the service starting', async () => {
    const h = control({ states: [STARTING, READY] });
    await h.refresh();
    assert.deepEqual(h.doormanCalls(), ['GET /state', 'GET /state']);
  });

  it('does not poll while switched off, even if Doorman says starting', async () => {
    const h = control({ settings: { enabled: false }, states: [STARTING, READY] });
    await h.refresh();
    assert.deepEqual(h.doormanCalls(), ['GET /state']);
  });

  it('runs one poll at a time', async () => {
    const h = control({ states: [STARTING, STARTING, STARTING, READY] });
    await Promise.all([h.control.refresh(), h.control.refresh()]);
    await h.control.settled();
    assert.equal(h.doormanCalls().length <= 5, true);
  });

  it('sets up the periodic check while on', async () => {
    const h = control();
    await h.refresh();
    assert.equal(h.alarms.has(LAUNCHER_ALARM), true);
  });

  it('does not reset a periodic check that exists (frequent refreshes would postpone it for ever)', async () => {
    const h = control();
    h.alarms.set(LAUNCHER_ALARM, 'existing');
    await h.refresh();
    assert.equal(h.alarms.get(LAUNCHER_ALARM), 'existing');
  });

  it('drops the periodic check once off', async () => {
    const h = control({ states: [IDLE_STOPPED] });
    h.alarms.set(LAUNCHER_ALARM, 'existing');
    await h.refresh();
    assert.equal(h.alarms.has(LAUNCHER_ALARM), false);
  });
});

describe('launcher control: a user\'s move outranks a read in flight', () => {
  /** Off at first; an alarm's GET /state is in flight when the user switches on. */
  async function overtaken() {
    const h = control({ settings: { enabled: false }, on: READY, deferStates: true });
    const reading = h.control.refresh();
    await new Promise((r) => setImmediate(r));
    await h.userSets(true);
    h.answerState(IDLE_STOPPED);
    await reading;
    return h;
  }

  it('does not switch off on the stale answer', async () => {
    assert.equal((await overtaken()).settings.enabled, true);
  });

  it('does not store the stale answer over the newer one', async () => {
    assert.equal((await overtaken()).stored.ready, true);
  });
});

describe('launcher control: an echo is recognised once', () => {
  it('treats a later user off as a user\'s, after an adopted off', async () => {
    const h = control({ states: [IDLE_STOPPED] });
    await h.refresh();
    await h.userSets(true);
    await h.userSets(false);
    assert.equal(h.doormanCalls().at(-1), 'POST /off');
  });
});
