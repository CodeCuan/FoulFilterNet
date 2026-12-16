// launcher.js: what Doorman's state means to the extension (D04). The
// snapshot the worker keeps in chrome.storage.local, "starting", when to
// adopt Doorman's state, the poll's back-off and the popup's lines.

import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { DEFAULT_SETTINGS } from '../src/settings.js';
import {
  LAUNCHER_KEY,
  START_POLL_LIMIT_MS,
  adoption,
  createLauncherStore,
  isStarting,
  launcherHolds,
  launcherLines,
  optimisticStart,
  pollDelay,
  snapshotOf,
} from '../src/launcher.js';

const state = (over = {}) => ({
  desired: 'on',
  container: 'running',
  ready: true,
  detail: null,
  idleStopAt: null,
  ...over,
});

/** A snapshot of a reachable Doorman. */
const snap = (over = {}) => snapshotOf({ ok: true, state: state(over) }, 1000);

const UNREACHABLE = snapshotOf({ ok: false, error: { kind: 'unreachable', detail: 'Doorman is not reachable at http://localhost:8001 (Failed to fetch).' } }, 1000);
const STARTING = snap({ container: 'starting', ready: false, detail: 'Waiting for FoulFilterNet to answer.' });
const IDLE_STOPPED = snap({ desired: 'off', container: 'stopped', ready: false, detail: 'Stopped at 10:53 UTC after 01:00:00 idle.' });
const BY_HAND = snap({ desired: 'off', container: 'running', ready: true, detail: 'Started outside Doorman.' });
const CRASHED = snap({ desired: 'on', container: 'stopped', ready: false, detail: 'FoulFilterNet exited with code 139.' });
const MISSING = snap({ desired: 'off', container: 'missing', ready: false, detail: 'Create the container once with docker compose up.' });

const on = { ...DEFAULT_SETTINGS };

describe('launcher: snapshotOf', () => {
  it('keeps the state of a good answer', () => {
    assert.deepEqual(
      [snap().desired, snap().container, snap().ready, snap().detail, snap().idleStopAt],
      ['on', 'running', true, null, null],
    );
  });

  it('is reachable for a good answer', () => {
    assert.equal(snap().reachable, true);
  });

  it('has no error for a good answer', () => {
    assert.equal(snap().error, null);
  });

  it('stamps when it was read', () => {
    assert.equal(snap().at, 1000);
  });

  it('is unreachable for a failure', () => {
    assert.equal(UNREACHABLE.reachable, false);
  });

  it('keeps the failure\'s sentence', () => {
    assert.match(UNREACHABLE.error, /not reachable/);
  });

  it('says nothing of the container when unreachable', () => {
    assert.deepEqual([UNREACHABLE.desired, UNREACHABLE.container, UNREACHABLE.ready], [null, null, false]);
  });

  it('is frozen', () => {
    assert.ok(Object.isFrozen(snap()));
  });
});

describe('launcher: isStarting', () => {
  it('is starting while the container starts', () => {
    assert.equal(isStarting(STARTING), true);
  });

  it('is starting while running but not answering yet', () => {
    assert.equal(isStarting(snap({ container: 'running', ready: false })), true);
  });

  it('is not starting once ready', () => {
    assert.equal(isStarting(snap()), false);
  });

  it('is not starting when Doorman wants it off', () => {
    assert.equal(isStarting(snap({ desired: 'off', container: 'starting', ready: false })), false);
  });

  it('is not starting after a crash (stopped, though on is desired)', () => {
    assert.equal(isStarting(CRASHED), false);
  });

  it('is not starting when Doorman is unreachable', () => {
    assert.equal(isStarting(UNREACHABLE), false);
  });

  it('is not starting with no snapshot', () => {
    assert.equal(isStarting(null), false);
  });

  it('is not starting for an error', () => {
    assert.equal(isStarting(snap({ container: 'error', ready: false })), false);
  });
});

describe('launcher: launcherHolds (the content script waits for it)', () => {
  it('holds while on and starting', () => {
    assert.equal(launcherHolds(on, STARTING), true);
  });

  it('does not hold when switched off', () => {
    assert.equal(launcherHolds({ ...on, enabled: false }, STARTING), false);
  });

  it('does not hold when launcher control is off', () => {
    assert.equal(launcherHolds({ ...on, launcherEnabled: false }, STARTING), false);
  });

  it('does not hold once ready', () => {
    assert.equal(launcherHolds(on, snap()), false);
  });

  it('does not hold without settings', () => {
    assert.equal(launcherHolds(null, STARTING), false);
  });
});

describe('launcher: adoption (Doorman\'s truth into the switch)', () => {
  it('switches the extension off after an idle stop', () => {
    assert.equal(adoption({ snapshot: IDLE_STOPPED, enabled: true, startup: false }), false);
  });

  it('switches it off after an idle stop at startup too', () => {
    assert.equal(adoption({ snapshot: IDLE_STOPPED, enabled: true, startup: true }), false);
  });

  it('leaves it on for a container started by hand (desired off but running)', () => {
    assert.equal(adoption({ snapshot: BY_HAND, enabled: true, startup: false }), null);
  });

  it('leaves it on while a stop is still under way (desired off, starting)', () => {
    assert.equal(adoption({ snapshot: snap({ desired: 'off', container: 'starting', ready: false }), enabled: true, startup: false }), null);
  });

  it('leaves it on when the container is missing (someone running it natively)', () => {
    assert.equal(adoption({ snapshot: MISSING, enabled: true, startup: false }), null);
  });

  it('leaves it on when Docker is in error', () => {
    assert.equal(adoption({ snapshot: snap({ desired: 'off', container: 'error', ready: false }), enabled: true, startup: false }), null);
  });

  it('leaves it alone when Doorman is unreachable', () => {
    assert.equal(adoption({ snapshot: UNREACHABLE, enabled: true, startup: false }), null);
  });

  it('changes nothing when already off', () => {
    assert.equal(adoption({ snapshot: IDLE_STOPPED, enabled: false, startup: false }), null);
  });

  it('switches it on at startup when Doorman wants it on', () => {
    assert.equal(adoption({ snapshot: STARTING, enabled: false, startup: true }), true);
  });

  it('leaves it off otherwise when Doorman wants it on (the extension wins but only by a user\'s move)', () => {
    assert.equal(adoption({ snapshot: snap(), enabled: false, startup: false }), null);
  });

  it('changes nothing when both say on', () => {
    assert.equal(adoption({ snapshot: snap(), enabled: true, startup: true }), null);
  });

  it('changes nothing with no snapshot', () => {
    assert.equal(adoption({ snapshot: null, enabled: true, startup: true }), null);
  });
});

describe('launcher: optimisticStart', () => {
  it('says starting at once after a switch on, when Doorman was last reachable', () => {
    assert.equal(isStarting(optimisticStart(IDLE_STOPPED, 2000)), true);
  });

  it('stamps the time', () => {
    assert.equal(optimisticStart(IDLE_STOPPED, 2000).at, 2000);
  });

  it('assumes nothing when Doorman was last unreachable (a native set-up loses no time)', () => {
    assert.equal(optimisticStart(UNREACHABLE, 2000), null);
  });

  it('assumes nothing before Doorman was ever read', () => {
    assert.equal(optimisticStart(null, 2000), null);
  });

  it('assumes nothing when the container is missing', () => {
    assert.equal(optimisticStart(MISSING, 2000), null);
  });

  it('keeps a ready service ready (switching on again changes nothing)', () => {
    assert.equal(optimisticStart(snap(), 2000), null);
  });
});

describe('launcher: pollDelay', () => {
  it('polls every second at first (the model loads in 10-20 s)', () => {
    assert.equal(pollDelay(0), 1000);
  });

  it('still polls every second after ten seconds', () => {
    assert.equal(pollDelay(9), 1000);
  });

  it('backs off to two seconds after twenty polls', () => {
    assert.equal(pollDelay(20), 2000);
  });

  it('backs off to five seconds in the end', () => {
    assert.equal(pollDelay(60), 5000);
  });

  it('never goes faster as it goes on', () => {
    for (let i = 1; i < 100; i++) assert.ok(pollDelay(i) >= pollDelay(i - 1));
  });

  it('gives up within a few minutes', () => {
    assert.ok(START_POLL_LIMIT_MS >= 60_000 && START_POLL_LIMIT_MS <= 600_000);
  });
});

describe('launcher: launcherLines (the popup)', () => {
  const lines = (over) => launcherLines({ enabled: true, launcherEnabled: true, snapshot: snap(), formatTime: () => '11:53', ...over });

  it('says nothing when launcher control is off', () => {
    assert.deepEqual(lines({ launcherEnabled: false, snapshot: STARTING }), { status: null, launcher: null, note: null });
  });

  it('says nothing before Doorman was read', () => {
    assert.deepEqual(lines({ snapshot: null }), { status: null, launcher: null, note: null });
  });

  it('says Starting while it starts', () => {
    assert.equal(lines({ snapshot: STARTING }).status, 'Starting FoulFilter…');
  });

  it('has no note while starting', () => {
    assert.equal(lines({ snapshot: STARTING }).note, null);
  });

  it('leaves the status to the tab once ready', () => {
    assert.equal(lines().status, null);
  });

  it('says ready', () => {
    assert.match(lines().launcher, /ready/i);
  });

  it('says when the idle stop is due', () => {
    assert.match(lines({ snapshot: snap({ idleStopAt: '2026-12-16T10:53:07Z' }) }).launcher, /Will stop after 1 h idle at 11:53/);
  });

  it('formats the idle stop from the instant Doorman gave', () => {
    let seen;
    lines({ snapshot: snap({ idleStopAt: '2026-12-16T10:53:07Z' }), formatTime: (d) => ((seen = d), 'x') });
    assert.equal(seen.toISOString(), '2026-12-16T10:53:07.000Z');
  });

  it('formats local hours and minutes by default', () => {
    const at = new Date('2026-12-16T10:53:07Z');
    const hhmm = `${String(at.getHours()).padStart(2, '0')}:${String(at.getMinutes()).padStart(2, '0')}`;
    const result = launcherLines({ enabled: true, launcherEnabled: true, snapshot: snap({ idleStopAt: at.toISOString() }) });
    assert.match(result.launcher, new RegExp(hhmm));
  });

  it('notes an unreachable Doorman in one line, with its detail', () => {
    assert.match(lines({ snapshot: UNREACHABLE }).note, /^Doorman is not reachable.*directly/);
  });

  it('has no Doorman line when unreachable', () => {
    assert.equal(lines({ snapshot: UNREACHABLE }).launcher, null);
  });

  it('notes a missing container with Doorman\'s own words', () => {
    assert.match(lines({ snapshot: MISSING }).note, /docker compose up/);
  });

  it('notes a Docker error', () => {
    assert.match(lines({ snapshot: snap({ container: 'error', ready: false, detail: 'Docker is not reachable: x' }) }).note, /Docker is not reachable/);
  });

  it('notes a crash with its exit code', () => {
    assert.match(lines({ snapshot: CRASHED }).note, /exited with code 139/);
  });

  it('notes a container started by hand', () => {
    assert.match(lines({ snapshot: BY_HAND }).note, /Started outside Doorman/);
  });

  it('says it is still running when switched off but Doorman keeps it on', () => {
    assert.match(lines({ enabled: false, snapshot: snap() }).note, /still running/);
  });

  it('says nothing more when off and stopped', () => {
    assert.deepEqual(lines({ enabled: false, snapshot: IDLE_STOPPED }), { status: null, launcher: null, note: null });
  });

  it('never overrides the Off status', () => {
    assert.equal(lines({ enabled: false, snapshot: STARTING }).status, null);
  });

  it('keeps every line to one line', () => {
    for (const snapshot of [snap(), STARTING, UNREACHABLE, MISSING, CRASHED, BY_HAND, IDLE_STOPPED]) {
      for (const enabled of [true, false]) {
        for (const line of Object.values(lines({ enabled, snapshot }))) {
          if (line !== null) assert.doesNotMatch(line, /\n/);
        }
      }
    }
  });
});

/** A fake chrome.storage.local plus onChanged. */
function fakeLocal() {
  const items = {};
  const listeners = new Set();
  return {
    items,
    area: {
      async get(key) {
        return key in items ? { [key]: structuredClone(items[key]) } : {};
      },
      async set(values) {
        const changes = {};
        for (const [k, v] of Object.entries(values)) {
          changes[k] = { oldValue: items[k], newValue: structuredClone(v) };
          items[k] = structuredClone(v);
        }
        for (const l of listeners) l(changes, 'local');
      },
    },
    onChanged: { addListener: (l) => listeners.add(l), removeListener: (l) => listeners.delete(l) },
    fire: (changes, area) => [...listeners].forEach((l) => l(changes, area)),
  };
}

describe('launcher: createLauncherStore', () => {
  it('reads null before anything is saved', async () => {
    assert.equal(await createLauncherStore(fakeLocal()).load(), null);
  });

  it('saves under its own key', async () => {
    const local = fakeLocal();
    await createLauncherStore(local).save(snap());
    assert.equal(local.items[LAUNCHER_KEY].container, 'running');
  });

  it('reads back what it saved', async () => {
    const store = createLauncherStore(fakeLocal());
    await store.save(STARTING);
    assert.equal(isStarting(await store.load()), true);
  });

  it('reads a malformed value as null', async () => {
    const local = fakeLocal();
    local.items[LAUNCHER_KEY] = 'x';
    assert.equal(await createLauncherStore(local).load(), null);
  });

  it('reads null when storage refuses', async () => {
    const store = createLauncherStore({ area: { get: async () => Promise.reject(new Error('x')) } });
    assert.equal(await store.load(), null);
  });

  it('tells a subscriber of a new snapshot', async () => {
    const store = createLauncherStore(fakeLocal());
    const seen = [];
    store.subscribe((s) => seen.push(s.container));
    await store.save(STARTING);
    assert.deepEqual(seen, ['starting']);
  });

  it('ignores the sync area', () => {
    const local = fakeLocal();
    const seen = [];
    createLauncherStore(local).subscribe((s) => seen.push(s));
    local.fire({ [LAUNCHER_KEY]: { newValue: STARTING } }, 'sync');
    assert.deepEqual(seen, []);
  });

  it('ignores other keys', () => {
    const local = fakeLocal();
    const seen = [];
    createLauncherStore(local).subscribe((s) => seen.push(s));
    local.fire({ settings: { newValue: {} } }, 'local');
    assert.deepEqual(seen, []);
  });

  it('stops telling once unsubscribed', async () => {
    const store = createLauncherStore(fakeLocal());
    const seen = [];
    store.subscribe((s) => seen.push(s))();
    await store.save(STARTING);
    assert.deepEqual(seen, []);
  });
});
