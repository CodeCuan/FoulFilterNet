// content-app.js end to end with fakes: a fake YouTube page (EventTarget
// document and window, as page.test.js), a fake <video> whose play()/pause()
// fire their events, a fake messenger standing in for the service worker and
// the service, a hand-moved clock for every timer, and a fake page audio
// whose graphs record what they are told. The real page watcher, session
// reducer, gate, gate controller and censor controller run in between.

import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { SEEK_EVENT, startContent } from '../src/content-app.js';
import { PLAYER_SELECTOR, VIDEO_SELECTOR } from '../src/page.js';
import { BELOW_SELECTOR } from '../src/player-switch.js';
import { DEFAULT_SETTINGS } from '../src/settings.js';
import { FAST_HEARTBEAT_MS, HEARTBEAT_MS, SETTLED_HEARTBEAT_MS } from '../src/session.js';

const A = 'YwARwww5aFo';
const B = 'jNQXAC9IVRw';
const url = (id) => `https://www.youtube.com/watch?v=${id}`;
const HOME = 'https://www.youtube.com/';

const flush = () => new Promise((resolve) => setImmediate(resolve));

class Tracked extends EventTarget {
  count = 0;
  addEventListener(type, listener, options) {
    this.count++;
    super.addEventListener(type, listener, options);
  }
  removeEventListener(type, listener, options) {
    this.count--;
    super.removeEventListener(type, listener, options);
  }
  fire(type) {
    this.dispatchEvent(new Event(type));
  }
}

class FakeVideo extends Tracked {
  currentTime = 0;
  playbackRate = 1;
  duration = 649;
  paused = true;
  ended = false;
  seeking = false;
  readyState = 4;
  isConnected = true;
  plays = 0;
  pauses = 0;
  /** When set, play() is refused as the autoplay policy would. */
  refusePlay = false;

  play() {
    this.plays++;
    if (this.refusePlay) return Promise.reject(Object.assign(new Error('not allowed'), { name: 'NotAllowedError' }));
    if (this.paused) {
      this.paused = false;
      this.fire('play');
      this.fire('playing');
    }
    return Promise.resolve();
  }

  pause() {
    this.pauses++;
    if (!this.paused) {
      this.paused = true;
      this.fire('pause');
    }
  }
}

class FakePlayer {
  isConnected = true;
  classes = new Set();
  classList = { contains: (name) => this.classes.has(name) };
}

class FakeDocument extends Tracked {
  elements = new Map();
  querySelector(selector) {
    const element = this.elements.get(selector);
    return element?.isConnected ? element : null;
  }
}

class FakeWindow extends Tracked {
  location = { href: HOME };
}

/** A MutationObserver double per page: `fire(target)` delivers a mutation to whoever observes it. */
function fakeObservers() {
  const all = [];
  class FakeObserver {
    targets = [];
    constructor(callback) {
      this.callback = callback;
      all.push(this);
    }
    observe(target) {
      this.targets.push(target);
    }
    disconnect() {
      this.targets = [];
    }
  }
  return {
    FakeObserver,
    fire(target) {
      for (const o of all.filter((x) => x.targets.includes(target))) o.callback([], o);
    },
  };
}

class FakeClock {
  now = 0;
  nextId = 1;
  timers = new Map();

  setTimeout = (fn, ms) => {
    const id = this.nextId++;
    this.timers.set(id, { at: this.now + Math.max(0, ms), fn });
    return id;
  };
  clearTimeout = (id) => {
    this.timers.delete(id);
  };
  setInterval = (fn, ms) => {
    const id = this.nextId++;
    this.timers.set(id, { at: this.now + ms, fn, every: ms });
    return id;
  };
  clearInterval = (id) => {
    this.timers.delete(id);
  };

  /** Move the clock on, running every timer that falls due, in order. */
  async advance(ms) {
    const end = this.now + ms;
    for (;;) {
      const due = [...this.timers.entries()].filter(([, t]) => t.at <= end).sort((a, b) => a[1].at - b[1].at)[0];
      if (!due) break;
      const [id, timer] = due;
      this.now = timer.at;
      if (timer.every) timer.at += timer.every;
      else this.timers.delete(id);
      timer.fn();
      await flush();
    }
    this.now = end;
    await flush();
  }
}

class FakeGraph {
  calls = [];
  currentTime = 100;
  state = 'suspended';
  constructor(resumeTo) {
    this.resumeTo = resumeTo;
  }
  apply(plan, method) {
    this.calls.push(['apply', plan, method]);
  }
  muteNow() {
    this.calls.push(['mute']);
  }
  openNow() {
    this.calls.push(['open']);
  }
  async resume() {
    this.calls.push(['resume']);
    this.state = this.resumeTo();
    return this.state;
  }
  get last() {
    return this.calls.filter((c) => c[0] !== 'resume').at(-1);
  }
  get lastPlan() {
    return this.calls.filter((c) => c[0] === 'apply').at(-1)?.[1];
  }
}

const HIT = Object.freeze({ start: 10, end: 11, phrase: 'x' });

/** A WatchView (camelCased) for `videoId`. */
const view = (over = {}) => ({
  key: `youtube-${over.videoId ?? A}`,
  provider: 'youtube',
  videoId: A,
  session: 's1',
  state: 'transcribing',
  reason: null,
  failureKind: null,
  title: null,
  duration: 649,
  revision: 1,
  unchanged: false,
  coverage: [[0, 46]],
  hits: [HIT],
  windowsDone: 2,
  windowsTotal: 30,
  progress: 0.07,
  realtimeFactor: 25,
  keepingUp: true,
  fromCache: false,
  ...over,
});

/**
 * Start the content script on a fake page.
 *
 * @param {object} [options]
 * @param {string} [options.href]
 * @param {(message: object) => object} [options.server]  Answers a heartbeat; default: a covered view.
 * @param {boolean} [options.manual]  Keep heartbeat replies pending until `answer(...)`.
 * @param {object} [options.settings]
 * @param {string} [options.resumeTo]  The context state resume() reaches.
 * @param {object} [options.attachError]  Make attach fail with this error.
 * @param {boolean} [options.playing]  The video is already playing at start.
 * @param {boolean} [options.settingsNeverLoad]  The settings store never answers.
 * @param {object | null} [options.launcher]  Doorman's stored snapshot (D04); none (no source, as the harness) if undefined.
 * @param {object | null} [options.launcherReply]  What the worker answers to ff/launcher.
 */
async function start({
  href = url(A),
  server = (m) => ({ ok: true, view: view({ videoId: m.videoId, key: `youtube-${m.videoId}` }) }),
  manual = false,
  settings = {},
  resumeTo = 'running',
  attachError = null,
  playing = false,
  settingsNeverLoad = false,
  launcher,
  launcherReply = null,
} = {}) {
  const clock = new FakeClock();
  const document = new FakeDocument();
  const window = new FakeWindow();
  window.location.href = href;
  const video = new FakeVideo();
  video.paused = !playing;
  const player = new FakePlayer();
  document.elements.set(VIDEO_SELECTOR, video);
  document.elements.set(PLAYER_SELECTOR, player);

  const sent = [];
  const pending = [];
  const send = (message) => {
    sent.push(message);
    if (message.type === 'ff/launcher') return Promise.resolve({ ok: true, launcher: launcherReply });
    if (message.type !== 'ff/heartbeat') return Promise.resolve({ ok: true });
    if (manual) return new Promise((resolve) => pending.push({ message, resolve }));
    return Promise.resolve(server(message));
  };

  let settingsListener = null;
  // Most scenarios are about the hold; the default (D09) has its own section.
  let currentSettings = { ...DEFAULT_SETTINGS, holdUntilReady: true, ...settings };
  const settingsSource = {
    load: () => (settingsNeverLoad ? new Promise(() => {}) : Promise.resolve(currentSettings)),
    subscribe: (listener) => {
      settingsListener = listener;
      return () => (settingsListener = null);
    },
  };

  const graphs = [];
  const attaches = [];
  const audio = {
    attach(element) {
      attaches.push(element);
      if (attachError) return { ok: false, error: attachError };
      let graph = graphs.find((g) => g.element === element);
      if (!graph) {
        graph = new FakeGraph(() => resumeTo);
        graph.element = element;
        graphs.push(graph);
      }
      return { ok: true, graph };
    },
  };

  const renders = [];
  let overlayCallbacks = null;
  const createOverlay = (options) => {
    overlayCallbacks = options;
    return {
      render: (model, where) => renders.push({ model, where }),
      destroy: () => renders.push({ destroyed: true }),
    };
  };

  const switchRenders = [];
  let switchCallbacks = null;
  const createPlayerSwitch = (options) => {
    switchCallbacks = options;
    return {
      render: (model, where) => switchRenders.push({ model, where }),
      destroy: () => switchRenders.push({ destroyed: true }),
    };
  };
  let flagOptions = null;
  const flagUpdates = [];
  const createFlagControl = (options) => {
    flagOptions = options;
    return { element: {}, update: (now) => flagUpdates.push(now), destroy: () => flagUpdates.push('destroyed') };
  };
  const below = { isConnected: true };
  document.elements.set(BELOW_SELECTOR, below);
  const saved = [];
  const setEnabled = async (enabled) => {
    saved.push(enabled);
    return enabled;
  };

  let launcherListener = null;
  const launcherSource =
    launcher === undefined
      ? undefined
      : {
          load: () => Promise.resolve(launcher),
          subscribe: (listener) => {
            launcherListener = listener;
            return () => (launcherListener = null);
          },
        };

  const observers = fakeObservers();
  const app = startContent({
    launcher: launcherSource,
    document,
    window,
    send,
    settings: settingsSource,
    audio,
    createOverlay,
    createPlayerSwitch,
    createFlagControl,
    extensionVersion: '0.1.0',
    setEnabled,
    MutationObserver: observers.FakeObserver,
    now: () => clock.now,
    setTimeout: clock.setTimeout,
    clearTimeout: clock.clearTimeout,
    setInterval: clock.setInterval,
    clearInterval: clock.clearInterval,
  });
  await flush();

  const h = {
    app,
    clock,
    document,
    window,
    video,
    player,
    sent,
    pending,
    graphs,
    attaches,
    renders,
    switchRenders,
    below,
    saved,
    get switchModel() {
      return switchRenders.filter((r) => r.model).at(-1);
    },
    /** What a click on Flag would send. */
    capture: () => flagOptions.capture(),
    flagOptions,
    flagUpdates,
    get switchCallbacks() {
      return switchCallbacks;
    },
    get graph() {
      return graphs.at(-1);
    },
    get heartbeats() {
      return sent.filter((m) => m.type === 'ff/heartbeat');
    },
    get badges() {
      return sent.filter((m) => m.type === 'ff/badge');
    },
    get badge() {
      return h.badges.at(-1);
    },
    get overlay() {
      return renders.filter((r) => r.model).at(-1)?.model;
    },
    get overlayCallbacks() {
      return overlayCallbacks;
    },
    /** Resolve the oldest pending heartbeat with `reply`. */
    async answer(reply) {
      pending.shift().resolve(reply);
      await flush();
    },
    get launcherAsks() {
      return sent.filter((m) => m.type === 'ff/launcher');
    },
    /** The worker storing a new Doorman snapshot, as chrome.storage.local reports it. */
    async setLauncher(snapshot) {
      launcherListener?.(snapshot);
      await flush();
    },
    /** Change the settings as chrome.storage would. */
    async setSettings(patch) {
      currentSettings = { ...currentSettings, ...patch };
      settingsListener?.(currentSettings);
      await flush();
    },
    /** YouTube navigating to `to`. */
    async navigate(to) {
      document.fire('yt-navigate-start');
      window.location.href = to;
      document.fire('yt-navigate-finish');
      await flush();
    },
    /** The ad class going on or off on the player, as YouTube does. */
    async setAd(on) {
      if (on) player.classes.add('ad-showing');
      else player.classes.delete('ad-showing');
      observers.fire(player);
      await flush();
    },
    /** The user presses play. */
    async play() {
      video.play();
      await flush();
    },
  };
  return h;
}

describe('content app: start', () => {
  it('follows the page watcher', async () => {
    const h = await start();
    assert.equal(h.app.state.videoId, A);
  });

  it('loads the settings', async () => {
    const h = await start();
    assert.equal(h.app.state.settingsLoaded, true);
  });

  it('holds a paused video before the first answer', async () => {
    const h = await start();
    assert.equal(h.app.gate.heldByUs, true);
  });

  it('shows the starting overlay', async () => {
    const h = await start();
    assert.equal(h.overlay.title, 'FoulFilter is starting');
  });

  it('renders the overlay into the player', async () => {
    const h = await start();
    assert.equal(h.renders.at(-1).where, h.player);
  });

  it('sends a badge for the tab', async () => {
    const h = await start();
    assert.equal(h.badge.text, '…');
  });

  it('does not repeat an unchanged badge', async () => {
    const h = await start();
    const count = h.badges.length;
    h.video.fire('timeupdate');
    assert.equal(h.badges.length, count);
  });

  it('sends no heartbeat before its timer runs', async () => {
    const h = await start();
    assert.equal(h.heartbeats.length, 0);
  });

  it('sends the first heartbeat at once', async () => {
    const h = await start();
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 1);
  });

  it('sends the video and playhead in the first heartbeat', async () => {
    const h = await start();
    h.video.currentTime = 12;
    await h.clock.advance(0);
    assert.deepEqual([h.heartbeats[0].videoId, h.heartbeats[0].position, h.heartbeats[0].since], [A, 12, null]);
  });

  it('does not attach the audio to a paused video', async () => {
    const h = await start();
    assert.equal(h.attaches.length, 0);
  });

  it('attaches the audio at once to a video already playing', async () => {
    const h = await start({ playing: true });
    assert.equal(h.attaches.length, 1);
  });

  it('pauses a video already playing until covered', async () => {
    const h = await start({ playing: true });
    assert.equal(h.video.paused, true);
  });
});

describe('content app: the heartbeat loop', () => {
  it('beats every second while transcribing', async () => {
    const h = await start();
    await h.clock.advance(3 * HEARTBEAT_MS);
    assert.equal(h.heartbeats.length, 4);
  });

  it('beats every five seconds once complete', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(10_000);
    assert.equal(h.heartbeats.length, 1 + 10_000 / SETTLED_HEARTBEAT_MS);
  });

  it('sends since and session after the first view', async () => {
    const h = await start();
    await h.clock.advance(HEARTBEAT_MS);
    assert.deepEqual([h.heartbeats[1].since, h.heartbeats[1].session], [1, 's1']);
  });

  it('sends one heartbeat at a time', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 1);
  });

  it('gives up a heartbeat with no reply and sends another', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(10_000);
    assert.equal(h.heartbeats.length, 2);
  });

  it('stops beating on a non-watch page', async () => {
    const h = await start();
    await h.clock.advance(0);
    await h.navigate(HOME);
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 1);
  });

  it('never beats when disabled', async () => {
    const h = await start({ settings: { enabled: false } });
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 0);
  });

  it('starts beating when enabled', async () => {
    const h = await start({ settings: { enabled: false } });
    await h.setSettings({ enabled: true });
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 1);
  });

  it('stops beating when disabled', async () => {
    const h = await start();
    await h.clock.advance(0);
    await h.setSettings({ enabled: false });
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 1);
  });

  it('starts at once for a new video', async () => {
    const h = await start();
    await h.clock.advance(0);
    await h.navigate(url(B));
    await h.clock.advance(0);
    assert.deepEqual(h.heartbeats.map((m) => m.videoId), [A, B]);
  });

  it('asks the new video with no since', async () => {
    const h = await start();
    await h.clock.advance(0);
    await h.navigate(url(B));
    await h.clock.advance(0);
    assert.equal(h.heartbeats[1].since, null);
  });

  it('discards a reply about the previous video', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.navigate(url(B));
    await h.answer({ ok: true, view: view({ state: 'complete' }) });
    assert.equal(h.app.state.view, null);
  });

  it('keeps holding the new video after the stale reply', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.navigate(url(B));
    await h.answer({ ok: true, view: view({ state: 'complete' }) });
    assert.equal(h.app.derived.gate.reason, 'starting');
  });
});

describe('content app: first view, from hold to release', () => {
  it('holds while the service is fetching', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'fetching', coverage: [], hits: [] }) }) });
    await h.clock.advance(0);
    await h.play();
    assert.deepEqual([h.video.paused, h.app.derived.gate.reason], [true, 'still-preparing']);
  });

  it('catches the play press and attaches the audio', async () => {
    const h = await start({ manual: true });
    await h.play();
    assert.equal(h.attaches.length, 1);
  });

  it('resumes the context from the play press', async () => {
    const h = await start({ manual: true });
    await h.play();
    assert.equal(h.graph.calls.filter((c) => c[0] === 'resume').length, 1);
  });

  it('keeps the new graph muted from the start while held', async () => {
    const h = await start({ manual: true });
    await h.play();
    assert.deepEqual(h.graph.calls[0], ['mute']);
  });

  it('records the running context', async () => {
    const h = await start({ manual: true });
    await h.play();
    assert.equal(h.app.state.audio.status, 'running');
  });

  it('mutes the graph while held', async () => {
    const h = await start({ manual: true });
    await h.play();
    assert.equal(h.app.censor.mode, 'mute');
  });

  it('plays once enough is covered, after the user pressed play', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    assert.equal(h.video.paused, false);
  });

  it('filters once released', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    assert.equal(h.app.censor.mode, 'filter');
  });

  it('gives the censor the view hits', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    assert.deepEqual(h.app.derived.hits, [HIT]);
  });

  it('schedules the hit ahead on the audio clock', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    h.video.currentTime = 9;
    await h.clock.advance(100);
    assert.deepEqual(h.graph.lastPlan.events.map((e) => e.gain), [0, 1]);
  });

  it('closes over the hit at its start', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    h.video.currentTime = 9;
    await h.clock.advance(100);
    assert.equal(h.graph.lastPlan.events[0].time, h.graph.currentTime + 1);
  });

  it('bleeps when the settings say so', async () => {
    const h = await start({ manual: true, settings: { censorMethod: 'bleep' } });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    h.video.currentTime = 9;
    await h.clock.advance(100);
    assert.equal(h.graph.calls.filter((c) => c[0] === 'apply').at(-1)[2], 'bleep');
  });

  it('hides the overlay once released', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    assert.equal(h.overlay.visible, false);
  });

  it('shows ✓ once released', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    assert.equal(h.badge.text, '✓');
  });

  it('does not start a video the user never played', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.answer({ ok: true, view: view() });
    assert.equal(h.video.paused, true);
  });

  it('keeps the hits across an unchanged reply', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    await h.clock.advance(HEARTBEAT_MS);
    await h.answer({ ok: true, view: view({ unchanged: true, hits: null, coverage: [[0, 90]] }) });
    assert.deepEqual(h.app.derived.hits, [HIT]);
  });

  it('tells the graph nothing new on a timeupdate that changes nothing', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    const before = h.app.censor.applyCount;
    h.video.fire('timeupdate');
    assert.equal(h.app.censor.applyCount, before);
  });

  it('plays a cached video straight away', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete', fromCache: true }) }) });
    await h.clock.advance(0);
    await h.play();
    assert.equal(h.video.paused, false);
  });
});

describe('content app: failures', () => {
  it('holds with the error when the service is down from the start', async () => {
    const h = await start({ server: () => ({ ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    assert.equal(h.overlay.title, 'FoulFilterNet is not reachable');
  });

  it('keeps playing through two failures while covered', async () => {
    let up = true;
    const h = await start({ server: () => (up ? { ok: true, view: view() } : { ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    await h.play();
    up = false;
    await h.clock.advance(2 * HEARTBEAT_MS);
    assert.equal(h.video.paused, false);
  });

  it('holds once the service has been down for three heartbeats', async () => {
    let up = true;
    const h = await start({ server: () => (up ? { ok: true, view: view() } : { ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    await h.play();
    up = false;
    await h.clock.advance(3 * HEARTBEAT_MS);
    assert.deepEqual([h.video.paused, h.app.derived.gate.reason], [true, 'error']);
  });

  it('mutes while holding for the error', async () => {
    let up = true;
    const h = await start({ server: () => (up ? { ok: true, view: view() } : { ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    await h.play();
    up = false;
    await h.clock.advance(3 * HEARTBEAT_MS);
    assert.equal(h.app.censor.mode, 'mute');
  });

  it('plays again when the service comes back', async () => {
    let up = true;
    const h = await start({ server: () => (up ? { ok: true, view: view() } : { ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    await h.play();
    up = false;
    await h.clock.advance(3 * HEARTBEAT_MS);
    up = true;
    await h.clock.advance(HEARTBEAT_MS);
    assert.equal(h.video.paused, false);
  });

  it('keeps playing a complete video with the service down', async () => {
    let up = true;
    const complete = view({ state: 'complete' });
    const h = await start({ server: () => (up ? { ok: true, view: complete } : { ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    await h.play();
    up = false;
    await h.clock.advance(30_000);
    assert.equal(h.video.paused, false);
  });

  it('holds with "reload the page" when the audio cannot be attached', async () => {
    const error = { kind: 'audio', reason: 'already-connected', detail: 'Reload the page to filter it.' };
    const h = await start({ attachError: error });
    await h.play();
    assert.match(h.overlay.detail, /Reload the page/);
  });

  it('keeps the video paused when the audio cannot be attached', async () => {
    const error = { kind: 'audio', reason: 'already-connected', detail: 'Reload the page to filter it.' };
    const h = await start({ attachError: error, server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    assert.equal(h.video.paused, true);
  });

  it('stops heartbeating when the audio cannot be attached', async () => {
    const error = { kind: 'audio', reason: 'already-connected', detail: 'x' };
    const h = await start({ attachError: error });
    await h.play();
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 0);
  });
});

describe('content app: a suspended context', () => {
  it('asks for a click', async () => {
    const h = await start({ resumeTo: 'suspended' });
    await h.play();
    assert.equal(h.overlay.title, 'Click to enable FoulFilter');
  });

  it('offers the Enable sound button', async () => {
    const h = await start({ resumeTo: 'suspended' });
    await h.play();
    assert.equal(h.overlay.showEnable, true);
  });

  it('holds the video', async () => {
    const h = await start({ resumeTo: 'suspended', server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    assert.equal(h.video.paused, true);
  });

  it('resumes after the click on a suspended context', async () => {
    const h = await start({ resumeTo: 'suspended', server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    h.graph.resumeTo = () => 'running';
    h.overlayCallbacks.onEnable();
    await flush();
    assert.deepEqual([h.app.state.audio.status, h.video.paused], ['running', false]);
  });

  it('hides the overlay once running', async () => {
    const h = await start({ resumeTo: 'suspended', server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    h.graph.resumeTo = () => 'running';
    h.overlayCallbacks.onEnable();
    await flush();
    assert.equal(h.overlay.visible, false);
  });
});

describe('content app: Play now', () => {
  it('keeps the graph filtering, so Hits already heard are censored', async () => {
    const h = await start({ server: () => ({ ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    await h.play();
    h.overlayCallbacks.onUnfiltered();
    await flush();
    assert.equal(h.app.censor.mode, 'filter');
  });

  it('plays the video inside the click', async () => {
    const h = await start({ server: () => ({ ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    h.overlayCallbacks.onUnfiltered();
    assert.equal(h.video.paused, false);
  });

  it('plays even a video the user had paused', async () => {
    const h = await start({ server: () => ({ ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(0);
    assert.equal(h.app.gate.userPaused, true);
    h.overlayCallbacks.onUnfiltered();
    assert.equal(h.video.paused, false);
  });

  it('keeps heartbeating, so the filter catches up', async () => {
    const h = await start();
    await h.clock.advance(0);
    h.overlayCallbacks.onUnfiltered();
    await h.clock.advance(5000);
    assert.ok(h.heartbeats.length > 1);
  });

  it('does not say OFF on the badge', async () => {
    const h = await start();
    h.overlayCallbacks.onUnfiltered();
    await flush();
    assert.notEqual(h.badge.text, 'OFF');
  });

  it('lasts only until the next video', async () => {
    const h = await start();
    h.overlayCallbacks.onUnfiltered();
    await h.navigate(url(B));
    assert.equal(h.app.state.unfiltered, false);
  });
});

describe('content app: playing while the filter gets ready, the default (D09)', () => {
  const settings = { holdUntilReady: false };

  it('never pauses a video already playing', async () => {
    const h = await start({ settings, manual: true, playing: true });
    await h.clock.advance(0);
    assert.deepEqual([h.video.paused, h.video.pauses], [false, 0]);
  });

  it('does not start a video the user has paused', async () => {
    const h = await start({ settings });
    await h.clock.advance(5000);
    assert.equal(h.video.plays, 0);
  });

  it('starts filtering by itself once the service answers', async () => {
    let up = false;
    const h = await start({
      settings,
      playing: true,
      server: () => (up ? { ok: true, view: view() } : { ok: false, error: { kind: 'unreachable' } }),
    });
    await h.clock.advance(2000);
    const before = h.badge.text;
    up = true;
    await h.clock.advance(2000);
    assert.deepEqual([before, h.badge.text, h.app.censor.mode, h.video.pauses], ['!', '✓', 'filter', 0]);
  });
});

describe('content app: settings', () => {
  it('opens the graph when disabled', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    await h.setSettings({ enabled: false });
    assert.equal(h.app.censor.mode, 'open');
  });

  it('hides the overlay when disabled', async () => {
    const h = await start();
    await h.setSettings({ enabled: false });
    assert.equal(h.overlay.visible, false);
  });

  it('lets a held video go when disabled', async () => {
    const h = await start();
    await h.setSettings({ enabled: false });
    assert.equal(h.app.gate.heldByUs, false);
  });

  it('never attaches the audio when disabled', async () => {
    const h = await start({ settings: { enabled: false } });
    await h.play();
    assert.equal(h.attaches.length, 0);
  });

  it('says OFF when disabled', async () => {
    const h = await start({ settings: { enabled: false } });
    assert.equal(h.badge.text, 'OFF');
  });

  it('switches to bleep live', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    await h.setSettings({ censorMethod: 'bleep' });
    h.video.currentTime = 9;
    await h.clock.advance(100);
    assert.equal(h.graph.calls.filter((c) => c[0] === 'apply').at(-1)[2], 'bleep');
  });

  it('applies a new offset live', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    h.video.currentTime = 9;
    await h.setSettings({ offsetMs: 200 });
    assert.ok(Math.abs(h.graph.lastPlan.events[0].time - (h.graph.currentTime + 1.2)) < 1e-9);
  });
});

describe('content app: ads', () => {
  async function playingThenAd() {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    await h.setAd(true);
    return h;
  }

  it('opens the graph during an ad', async () => {
    const h = await playingThenAd();
    assert.equal(h.app.censor.mode, 'open');
  });

  it('does not hold during an ad', async () => {
    const h = await playingThenAd();
    assert.equal(h.app.gate.heldByUs, false);
  });

  it('says AD on the badge', async () => {
    const h = await playingThenAd();
    assert.equal(h.badge.text, 'AD');
  });

  it('keeps heartbeating during an ad, with the playhead from before it', async () => {
    const h = await start({ server: () => ({ ok: true, view: view() }) });
    h.video.currentTime = 30;
    await h.clock.advance(0);
    await h.setAd(true);
    h.video.currentTime = 2;
    await h.clock.advance(HEARTBEAT_MS);
    assert.equal(h.heartbeats.at(-1).position, 30);
  });

  it('filters again after the ad', async () => {
    const h = await playingThenAd();
    await h.setAd(false);
    assert.equal(h.app.censor.mode, 'filter');
  });
});

describe('content app: navigating away (the whole scenario)', () => {
  /** Watch A, get past the hold, play, then go to the home page with the miniplayer playing. */
  async function watchThenLeave() {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    await h.play();
    await h.answer({ ok: true, view: view() });
    h.document.fire('yt-navigate-start');
    await flush();
    return h;
  }

  it('mutes at navigate-start', async () => {
    const h = await watchThenLeave();
    assert.equal(h.app.censor.mode, 'mute');
  });

  it('drops the view at navigate-start', async () => {
    const h = await watchThenLeave();
    assert.equal(h.app.state.view, null);
  });

  it('drops the hits at navigate-start', async () => {
    const h = await watchThenLeave();
    assert.deepEqual(h.app.derived.hits, []);
  });

  it('lets go of the video at navigate-start (no hold)', async () => {
    const h = await watchThenLeave();
    assert.equal(h.app.gate.heldByUs, false);
  });

  it('keeps the miniplayer muted on the home page', async () => {
    const h = await watchThenLeave();
    h.window.location.href = HOME;
    h.document.fire('yt-navigate-finish');
    await flush();
    assert.deepEqual([h.app.state.page.phase, h.video.paused, h.app.censor.mode], ['idle', false, 'mute']);
  });

  it('says the miniplayer is muted', async () => {
    const h = await watchThenLeave();
    h.window.location.href = HOME;
    h.document.fire('yt-navigate-finish');
    await flush();
    assert.equal(h.badge.text, 'MUTE');
  });

  it('shows the miniplayer note', async () => {
    const h = await watchThenLeave();
    h.window.location.href = HOME;
    h.document.fire('yt-navigate-finish');
    await flush();
    assert.equal(h.overlay.title, 'FoulFilter muted the miniplayer');
  });

  it('stops heartbeating on the home page', async () => {
    const h = await watchThenLeave();
    h.window.location.href = HOME;
    h.document.fire('yt-navigate-finish');
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 1);
  });

  it('holds the next video until it is covered', async () => {
    const h = await watchThenLeave();
    h.window.location.href = url(B);
    h.document.fire('yt-navigate-finish');
    await flush();
    assert.equal(h.app.derived.gate.reason, 'starting');
  });

  it('keeps the same graph for the next video (the element is reused)', async () => {
    const h = await watchThenLeave();
    h.window.location.href = url(B);
    h.document.fire('yt-navigate-finish');
    await flush();
    await h.play();
    assert.equal(h.graphs.length, 1);
  });
});

describe('content app: a replaced element', () => {
  async function replaced() {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    const old = h.video;
    old.isConnected = false;
    const next = new FakeVideo();
    h.document.elements.set(VIDEO_SELECTOR, next);
    h.document.fire('yt-navigate-finish');
    await flush();
    return { h, old, next };
  }

  it('mutes the old element', async () => {
    const { h } = await replaced();
    assert.deepEqual(h.graphs[0].last, ['mute']);
  });

  it('stops listening to the old element', async () => {
    const { old } = await replaced();
    assert.equal(old.count, 0);
  });

  it('puts the audio back to detached', async () => {
    const { h } = await replaced();
    assert.equal(h.app.state.audio.status, 'detached');
  });

  it('attaches the new element on its first play', async () => {
    const { h, next } = await replaced();
    next.play();
    await flush();
    assert.equal(h.attaches.at(-1), next);
  });
});

describe('content app: stop', () => {
  it('stops listening to the element', async () => {
    const h = await start();
    h.app.stop();
    assert.equal(h.video.count, 0);
  });

  it('stops the page watcher', async () => {
    const h = await start();
    h.app.stop();
    assert.equal(h.document.count, 0);
  });

  it('cancels the heartbeat timer', async () => {
    const h = await start();
    h.app.stop();
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 0);
  });

  it('destroys the overlay', async () => {
    const h = await start();
    h.app.stop();
    assert.equal(h.renders.at(-1).destroyed, true);
  });

  it('is idempotent', async () => {
    const h = await start();
    h.app.stop();
    assert.doesNotThrow(() => h.app.stop());
  });

  it('ignores a reply that arrives afterwards', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    h.app.stop();
    await h.answer({ ok: true, view: view() });
    assert.equal(h.app.state.view, null);
  });
});

describe('content app: a seek (W17)', () => {
  it('listens for seeking', () => {
    assert.equal(SEEK_EVENT, 'seeking');
  });

  it('sends a heartbeat at once rather than at the next second', async () => {
    const h = await start();
    await h.clock.advance(0);
    await h.clock.advance(100);
    h.video.currentTime = 300;
    h.video.fire(SEEK_EVENT);
    await h.clock.advance(0);
    assert.deepEqual(
      h.heartbeats.map((m) => m.position),
      [0, 300],
    );
  });

  it('then keeps the cadence from the seek', async () => {
    const h = await start();
    await h.clock.advance(0);
    await h.clock.advance(100);
    h.video.fire(SEEK_EVENT);
    await h.clock.advance(0);
    await h.clock.advance(HEARTBEAT_MS - 1);
    assert.equal(h.heartbeats.length, 2);
  });

  it('waits for a heartbeat in flight', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    h.video.currentTime = 300;
    h.video.fire(SEEK_EVENT);
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 1);
  });

  it('sends the seek as soon as the heartbeat in flight is answered', async () => {
    const h = await start({ manual: true });
    await h.clock.advance(0);
    h.video.currentTime = 300;
    h.video.fire(SEEK_EVENT);
    await h.answer({ ok: true, view: view() });
    await h.clock.advance(0);
    assert.deepEqual(
      h.heartbeats.map((m) => m.position),
      [0, 300],
    );
  });

  it('sends nothing for a seek when disabled', async () => {
    const h = await start({ settings: { enabled: false } });
    h.video.fire(SEEK_EVENT);
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 0);
  });

  it('stops listening for seeks once stopped', async () => {
    const h = await start();
    await h.clock.advance(0);
    h.app.stop();
    h.video.fire(SEEK_EVENT);
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 1);
  });
});

describe('content app: fast heartbeats while starting up (W17)', () => {
  it('polls every 250 ms while the service is fetching', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'fetching', coverage: [], hits: [] }) }) });
    await h.clock.advance(1000);
    assert.equal(h.heartbeats.length, 1 + 1000 / FAST_HEARTBEAT_MS);
  });

  it('polls every 250 ms while too little is covered', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ coverage: [[0, 24]] }) }) });
    await h.clock.advance(1000);
    assert.equal(h.heartbeats.length, 5);
  });

  it('slows to 1 s once enough is covered', async () => {
    let covered = [[0, 24]];
    const h = await start({ server: () => ({ ok: true, view: view({ coverage: covered }) }) });
    await h.clock.advance(250);
    covered = [[0, 46]];
    await h.clock.advance(250);
    const at = h.heartbeats.length;
    await h.clock.advance(HEARTBEAT_MS - 1);
    assert.equal(h.heartbeats.length, at);
  });

  it('releases a held play within one fast poll of the coverage arriving', async () => {
    let covered = [];
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'transcribing', coverage: covered }) }) });
    await h.clock.advance(0);
    await h.play();
    const heldAtFirst = h.video.paused;
    covered = [[0, 46]];
    await h.clock.advance(FAST_HEARTBEAT_MS);
    assert.deepEqual([heldAtFirst, h.video.paused], [true, false]);
  });

  it('releases a cached video on its first answer', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete', fromCache: true }) }) });
    await h.play();
    await h.clock.advance(0);
    assert.equal(h.video.paused, false);
  });

  it('asks a queued video again after 250 ms', async () => {
    let state = 'queued';
    const h = await start({ server: () => ({ ok: true, view: view({ state, coverage: [] }) }) });
    await h.clock.advance(0);
    state = 'complete';
    await h.clock.advance(FAST_HEARTBEAT_MS);
    assert.equal(h.app.state.view.state, 'complete');
  });

  it('does not poll fast while the server is down', async () => {
    const h = await start({ server: () => ({ ok: false, error: { kind: 'unreachable' } }) });
    await h.clock.advance(1000);
    assert.equal(h.heartbeats.length, 2);
  });
});

describe('content app: the on/off toggle (D01)', () => {
  const down = () => ({ ok: false, error: { kind: 'unreachable' } });
  const others = (h) => h.sent.filter((m) => m.type !== 'ff/badge');

  it('shows the switch under the player', async () => {
    const h = await start();
    assert.equal(h.switchModel.where, h.below);
  });

  it('shows the switch on', async () => {
    const h = await start();
    assert.deepEqual([h.switchModel.model.visible, h.switchModel.model.enabled], [true, true]);
  });

  it('hands the switch its status', async () => {
    const h = await start();
    assert.equal(typeof h.switchModel.model.status, 'string');
  });

  it('hands the switch the swear count (D08)', async () => {
    const h = await start();
    await h.clock.advance(HEARTBEAT_MS);
    assert.equal(h.switchModel.model.count.found, 1);
  });

  it('shows the switch off when disabled', async () => {
    const h = await start({ settings: { enabled: false } });
    assert.equal(h.switchModel.model.enabled, false);
  });

  it('follows a change made in the popup', async () => {
    const h = await start();
    await h.setSettings({ enabled: false });
    assert.equal(h.switchModel.model.enabled, false);
  });

  it('saves the switch\'s click', async () => {
    const h = await start();
    h.switchCallbacks.onToggle(false);
    await flush();
    assert.deepEqual(h.saved, [false]);
  });

  it('takes the switch out when stopped', async () => {
    const h = await start();
    h.app.stop();
    assert.deepEqual(h.switchRenders.at(-1), { destroyed: true });
  });

  it('sends the service nothing while off', async () => {
    const h = await start({ settings: { enabled: false }, playing: true });
    h.video.fire(SEEK_EVENT);
    await h.clock.advance(60_000);
    assert.deepEqual(others(h), []);
  });

  it('stops calling the service when turned off', async () => {
    const h = await start({ server: down });
    await h.clock.advance(2000);
    await h.setSettings({ enabled: false });
    const at = h.heartbeats.length;
    await h.clock.advance(60_000);
    assert.equal(h.heartbeats.length, at);
  });

  it('drops a failure overlay when turned off with the service down', async () => {
    const h = await start({ server: down });
    await h.clock.advance(5000);
    const wasShown = h.overlay.visible;
    await h.setSettings({ enabled: false });
    assert.deepEqual([wasShown, h.overlay.visible], [true, false]);
  });

  it('plays on when turned off with the service down', async () => {
    const h = await start({ server: down, playing: true });
    await h.clock.advance(5000);
    await h.setSettings({ enabled: false });
    assert.equal(h.video.paused, false);
  });

  it('never pauses a playing video when starting off', async () => {
    const h = await start({ settings: { enabled: false }, playing: true });
    await h.clock.advance(1000);
    assert.equal(h.video.pauses, 0);
  });

  it('opens the sound when turned off mid-video', async () => {
    const h = await start({ server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.clock.advance(0);
    await h.play();
    await h.setSettings({ enabled: false });
    assert.deepEqual(h.graph.last, ['open']);
  });

  it('heartbeats again at once when turned back on', async () => {
    const h = await start({ settings: { enabled: false } });
    await h.setSettings({ enabled: true });
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 1);
  });

  it('attaches the audio of a playing video when turned on', async () => {
    const h = await start({ settings: { enabled: false }, playing: true });
    await h.setSettings({ enabled: true });
    assert.equal(h.attaches.length, 1);
  });

  it('filters the current video when turned back on', async () => {
    const h = await start({ settings: { enabled: false }, server: () => ({ ok: true, view: view({ state: 'complete' }) }) });
    await h.play();
    await h.setSettings({ enabled: true });
    await h.clock.advance(100);
    assert.equal(h.app.censor.mode, 'filter');
  });

  it('says OFF on the badge when turned off', async () => {
    const h = await start();
    await h.setSettings({ enabled: false });
    assert.equal(h.badge.text, 'OFF');
  });
});

describe('content app: before the settings are loaded', () => {
  it('sends no heartbeat', async () => {
    const h = await start({ settingsNeverLoad: true });
    await h.clock.advance(5000);
    assert.equal(h.heartbeats.length, 0);
  });

  it('does not pause a playing video', async () => {
    const h = await start({ settingsNeverLoad: true, playing: true });
    assert.equal(h.video.pauses, 0);
  });

  it('does not attach the audio', async () => {
    const h = await start({ settingsNeverLoad: true, playing: true });
    await h.play();
    assert.equal(h.attaches.length, 0);
  });

  it('shows no overlay', async () => {
    const h = await start({ settingsNeverLoad: true, playing: true });
    assert.equal(h.overlay.visible, false);
  });

  it('does not show the switch', async () => {
    const h = await start({ settingsNeverLoad: true });
    assert.equal(h.switchModel.model.visible, false);
  });
});

describe('content app: waiting for Doorman to start the service (D04)', () => {
  const snapshot = (over = {}) => ({
    reachable: true,
    desired: 'on',
    container: 'running',
    ready: true,
    detail: null,
    idleStopAt: null,
    error: null,
    at: 1,
    ...over,
  });
  const STARTING = snapshot({ container: 'starting', ready: false });
  const READY = snapshot();
  const down = () => ({ ok: false, error: { kind: 'unreachable' } });
  const complete = () => ({ ok: true, view: view({ state: 'complete' }) });

  it('sends no heartbeat while the service starts', async () => {
    const h = await start({ launcher: STARTING });
    await h.clock.advance(10_000);
    assert.equal(h.heartbeats.length, 0);
  });

  it('holds the video meanwhile', async () => {
    const h = await start({ launcher: STARTING, playing: true });
    assert.deepEqual([h.app.gate.heldByUs, h.video.paused], [true, true]);
  });

  it('says the service is starting', async () => {
    const h = await start({ launcher: STARTING });
    assert.equal(h.overlay.title, 'FoulFilterNet is starting');
  });

  it('never turns that into a failure, however long the start', async () => {
    const h = await start({ launcher: STARTING, server: down });
    await h.clock.advance(60_000);
    assert.equal(h.overlay.title, 'FoulFilterNet is starting');
  });

  it('shows the waiting badge', async () => {
    const h = await start({ launcher: STARTING });
    assert.equal(h.badge.text, '…');
  });

  it('heartbeats at once when the service is ready, without a reload', async () => {
    const h = await start({ launcher: STARTING });
    await h.setLauncher(READY);
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 1);
  });

  it('plays the held video once ready and covered', async () => {
    const h = await start({ launcher: STARTING, playing: true, server: complete });
    await h.setLauncher(READY);
    await h.clock.advance(0);
    assert.equal(h.video.paused, false);
  });

  it('filters it then', async () => {
    const h = await start({ launcher: STARTING, playing: true, server: complete });
    await h.setLauncher(READY);
    await h.clock.advance(100);
    assert.equal(h.app.censor.mode, 'filter');
  });

  it('drops a failure shown before the start began (switched on with the service down)', async () => {
    const h = await start({ launcher: null, server: down });
    await h.clock.advance(5000);
    const before = h.overlay.title;
    await h.setLauncher(STARTING);
    assert.deepEqual([before, h.overlay.title], ['FoulFilterNet is not reachable', 'FoulFilterNet is starting']);
  });

  it('asks the worker to read Doorman when a watch page opens', async () => {
    const h = await start({ launcher: READY });
    assert.equal(h.launcherAsks.length, 1);
  });

  it('asks again for the next video', async () => {
    const h = await start({ launcher: READY });
    await h.navigate(url(B));
    assert.equal(h.launcherAsks.length, 2);
  });

  it('does not ask again within one video', async () => {
    const h = await start({ launcher: READY });
    await h.clock.advance(30_000);
    assert.equal(h.launcherAsks.length, 1);
  });

  it('asks nothing on a page that is not a watch page', async () => {
    const h = await start({ launcher: READY, href: HOME });
    assert.equal(h.launcherAsks.length, 0);
  });

  it('nudges the worker every 5 s while waiting (it may have been stopped mid-start)', async () => {
    const h = await start({ launcher: STARTING });
    await h.clock.advance(10_000);
    assert.equal(h.launcherAsks.length, 3);
  });

  it('stops nudging once ready', async () => {
    const h = await start({ launcher: STARTING });
    await h.setLauncher(READY);
    await h.clock.advance(20_000);
    assert.equal(h.launcherAsks.length, 1);
  });

  it('follows the snapshot in the worker\'s answer', async () => {
    const h = await start({ launcher: READY, launcherReply: STARTING });
    await h.clock.advance(5000);
    assert.equal(h.overlay.title, 'FoulFilterNet is starting');
  });

  it('keeps what it knows when the answer has no snapshot', async () => {
    const h = await start({ launcher: STARTING, launcherReply: null });
    await h.clock.advance(5000);
    assert.equal(h.app.state.launcher.container, 'starting');
  });

  it('asks nothing of Doorman while switched off', async () => {
    const h = await start({ launcher: READY, settings: { enabled: false } });
    await h.clock.advance(10_000);
    assert.equal(h.launcherAsks.length, 0);
  });

  it('asks nothing of Doorman with launcher control off', async () => {
    const h = await start({ launcher: STARTING, settings: { launcherEnabled: false } });
    await h.clock.advance(10_000);
    assert.equal(h.launcherAsks.length, 0);
  });

  it('heartbeats as before with launcher control off', async () => {
    const h = await start({ launcher: STARTING, settings: { launcherEnabled: false } });
    await h.clock.advance(0);
    assert.equal(h.heartbeats.length, 1);
  });

  it('asks nothing without a launcher source (the harness)', async () => {
    const h = await start();
    assert.equal(h.launcherAsks.length, 0);
  });

  it('stops nudging once stopped', async () => {
    const h = await start({ launcher: STARTING });
    h.app.stop();
    await h.clock.advance(20_000);
    assert.equal(h.launcherAsks.length, 1);
  });
});

describe('content app: the Flag button (F04)', () => {
  /** Let the video run to `position`, as timeupdate tells it. */
  const playTo = (h, position) => {
    for (let p = h.video.currentTime; p < position; p += 0.25) {
      h.video.currentTime = p;
      h.video.fire('timeupdate');
    }
    h.video.currentTime = position;
    h.video.fire('timeupdate');
  };
  /** Jump, as the element does it. */
  const seek = (h, position) => {
    h.video.currentTime = position;
    h.video.fire('seeking');
  };

  /** Started, with the first heartbeat sent. */
  const begin = async (options) => {
    const h = await start(options);
    await h.clock.advance(0);
    return h;
  };

  it('puts the flag control into the switch row', async () => {
    const h = await begin();
    assert.ok(h.switchCallbacks.trailing);
  });

  it('captures the exact playhead, the video and the cuts together', async () => {
    const h = await begin();
    await h.play();
    playTo(h, 12.3456);
    const { provider, videoId, position, cuts, session, revision } = h.capture();
    assert.deepEqual(
      { provider, videoId, position, cuts, session, revision },
      { provider: 'youtube', videoId: A, position: 12.3456, cuts: [HIT], session: 's1', revision: 1 },
    );
  });

  it('captures what the player is doing', async () => {
    const h = await begin({ settings: { offsetMs: 40, censorMethod: 'bleep' } });
    await h.play();
    assert.deepEqual(h.capture().player, {
      method: 'bleep',
      offsetMs: 40,
      playbackRate: 1,
      mode: 'filter',
      gateAction: h.app.derived.gate.action,
      gateReason: h.app.derived.gate.reason,
      status: 'filtering',
      extensionVersion: '0.1.0',
    });
  });

  it('does not know the cuts before the first answer', async () => {
    const h = await begin({ manual: true });
    const { cuts, session, revision } = h.capture();
    assert.deepEqual([cuts, session, revision], [null, null, null]);
  });

  it('knows there were none when the answer has none', async () => {
    const h = await begin({ server: () => ({ ok: true, view: view({ hits: [] }) }) });
    assert.deepEqual(h.capture().cuts, []);
  });

  it('keeps the Hits of an unchanged answer', async () => {
    let first = true;
    const h = await begin({
      server: () => {
        const answer = first ? view() : view({ unchanged: true, hits: null });
        first = false;
        return { ok: true, view: answer };
      },
    });
    await h.clock.advance(HEARTBEAT_MS * 2);
    assert.deepEqual(h.capture().cuts, [HIT]);
  });

  it('never sends the previous video\'s cuts with the next one', async () => {
    const h = await begin({ manual: true });
    await h.answer({ ok: true, view: view() });
    await h.navigate(url(B));
    const { videoId, cuts } = h.capture();
    assert.deepEqual([videoId, cuts], [B, null]);
  });

  it('does not say a swear was cut that "Play now" let through before it was heard', async () => {
    const h = await begin({ manual: true });
    h.overlayCallbacks.onUnfiltered();
    await flush();
    playTo(h, 12);
    await h.answer({ ok: true, view: view() });
    assert.deepEqual(h.capture().cuts, []);
  });

  it('says it was cut when it is played again', async () => {
    const h = await begin({ manual: true });
    h.overlayCallbacks.onUnfiltered();
    await flush();
    playTo(h, 12);
    await h.answer({ ok: true, view: view() });
    seek(h, 9);
    playTo(h, 12);
    assert.deepEqual(h.capture().cuts, [HIT]);
  });

  it('says nothing was cut when the audio could not be routed', async () => {
    const h = await begin({ attachError: { kind: 'audio', detail: 'x' } });
    h.overlayCallbacks.onUnfiltered();
    await flush();
    assert.equal(h.app.state.hits.length, 1);
    assert.deepEqual(h.capture().cuts, []);
  });

  it('has nothing to flag during an ad', async () => {
    const h = await begin();
    await h.setAd(true);
    assert.equal(h.capture(), null);
    assert.equal(h.flagUpdates.at(-1).ad, true);
  });

  it('has nothing to flag while leaving, and tells the row', async () => {
    const h = await begin();
    h.document.fire('yt-navigate-start');
    assert.equal(h.capture(), null);
    assert.equal(h.flagUpdates.at(-1).page, null);
  });

  it('gives each watching period its own row', async () => {
    const h = await begin();
    const before = h.flagUpdates.at(-1).page;
    await h.navigate(url(B));
    assert.notEqual(h.flagUpdates.at(-1).page, before);
  });

  it('hides with the switch', async () => {
    const h = await begin({ settings: { enabled: false } });
    assert.equal(h.flagUpdates.at(-1).on, false);
  });

  it('links to the saved server', async () => {
    const h = await begin({ settings: { serverUrl: 'http://127.0.0.1:9000' } });
    assert.equal(h.flagOptions.serverUrl(), 'http://127.0.0.1:9000');
  });

  it('renders the row again at once when the page takes it out, then at most every 250 ms', async () => {
    const h = await begin({ manual: true });
    const before = h.switchRenders.length;
    h.switchCallbacks.onRemoved();
    h.switchCallbacks.onRemoved();
    assert.equal(h.switchRenders.length, before + 1);
    await h.clock.advance(249);
    const quiet = h.switchRenders.length;
    await h.clock.advance(1);
    assert.equal(h.switchRenders.length, quiet + 1);
  });

  it('is stopped with the rest', async () => {
    const h = await begin();
    h.app.stop();
    assert.equal(h.flagUpdates.at(-1), 'destroyed');
  });
});
