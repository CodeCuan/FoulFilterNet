// toggle.js: the on/off switch's one home (D01). What the popup and the
// under-player switch say, the store they write through, and what the
// service worker does when the switch moves (D04 adds Doorman there).

import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { DEFAULT_SETTINGS, STORAGE_KEY, createSettingsStore } from '../src/settings.js';
import {
  OFF_COLOR,
  applyToggle,
  countView,
  createToggle,
  globalBadge,
  popupStatus,
  statusView,
  switchView,
} from '../src/toggle.js';

/** A fake chrome.storage.sync plus chrome.storage.onChanged, as settings.test.js. */
function fakeStorage(initial = {}) {
  const items = { ...initial };
  const listeners = new Set();
  return {
    items,
    area: {
      async get(keys) {
        const wanted = Array.isArray(keys) ? keys : [keys];
        return Object.fromEntries(wanted.filter((k) => k in items).map((k) => [k, structuredClone(items[k])]));
      },
      async set(values) {
        const changes = {};
        for (const [k, v] of Object.entries(values)) {
          changes[k] = { oldValue: items[k], newValue: structuredClone(v) };
          items[k] = structuredClone(v);
        }
        for (const listener of listeners) listener(changes, 'sync');
      },
    },
    onChanged: {
      addListener: (l) => listeners.add(l),
      removeListener: (l) => listeners.delete(l),
    },
  };
}

function toggleOver(initial = {}) {
  const storage = fakeStorage(initial);
  const store = createSettingsStore(storage);
  return { storage, store, toggle: createToggle({ store }) };
}

/** A fake chrome.action recording every call. */
function fakeAction() {
  const calls = [];
  return {
    calls,
    setBadgeText: async (d) => calls.push(['text', d]),
    setBadgeBackgroundColor: async (d) => calls.push(['color', d]),
    setTitle: async (d) => calls.push(['title', d]),
  };
}

describe('toggle: globalBadge', () => {
  it('says OFF when off', () => {
    assert.equal(globalBadge(false).text, 'OFF');
  });

  it('says nothing when on (each YouTube tab sets its own)', () => {
    assert.equal(globalBadge(true).text, '');
  });

  it('is grey when off', () => {
    assert.equal(globalBadge(false).color, OFF_COLOR);
  });

  it('is a #rrggbb colour either way', () => {
    assert.match(globalBadge(true).color, /^#[0-9a-f]{6}$/);
  });

  it('fits the badge when off', () => {
    assert.ok(globalBadge(false).text.length <= 4);
  });

  it('names the switch in the off title', () => {
    assert.match(globalBadge(false).title, /switch/i);
  });

  it('is just the name when on', () => {
    assert.equal(globalBadge(true).title, 'FoulFilter');
  });
});

describe('toggle: switchView', () => {
  it('is checked when on', () => {
    assert.equal(switchView(true).checked, true);
  });

  it('is unchecked when off', () => {
    assert.equal(switchView(false).checked, false);
  });

  it('says On when on', () => {
    assert.equal(switchView(true).state, 'On');
  });

  it('says Off when off', () => {
    assert.equal(switchView(false).state, 'Off');
  });

  it('offers to turn it off when on', () => {
    assert.match(switchView(true).title, /turn .*off/i);
  });

  it('offers to turn it on when off', () => {
    assert.match(switchView(false).title, /turn .*on/i);
  });

  it('is labelled FoulFilter', () => {
    assert.equal(switchView(true).label, 'FoulFilter');
  });
});

describe('toggle: statusView (D07)', () => {
  const ALL = ['off', 'idle', 'preparing', 'problem', 'filtering', 'catching-up'];

  it('gives every status a colour', () => {
    assert.ok(ALL.every((s) => /^#[0-9a-f]{6}$/i.test(statusView(s).color)));
  });

  it('gives every status a tooltip', () => {
    assert.ok(ALL.every((s) => statusView(s).title.length > 0));
  });

  it('is green while filtering', () => {
    assert.equal(statusView('filtering').color, '#188038');
  });

  it('is amber while catching up', () => {
    assert.equal(statusView('catching-up').color, '#e37400');
  });

  it('is red for a problem', () => {
    assert.equal(statusView('problem').color, '#d93025');
  });

  it('says catching up plays unfiltered until heard', () => {
    assert.match(statusView('catching-up').title, /catching up/i);
  });

  it('pulses only while something is on its way', () => {
    assert.deepEqual(ALL.filter((s) => statusView(s).pulse), ['preparing', 'catching-up']);
  });

  it('treats an unknown status as idle', () => {
    assert.deepEqual(statusView('nonsense'), statusView('idle'));
  });
});

describe('toggle: countView (D08)', () => {
  const count = (found, played = 0, complete = false) => countView({ found, played, complete });

  it('shows the number found', () => {
    assert.equal(count(12).text, '12');
  });

  it('shows zero rather than nothing', () => {
    assert.equal(count(0).text, '0');
  });

  it('caps a long number so the pill stays small', () => {
    assert.equal(count(1234).text, '999+');
  });

  it('says how many have been found so far while still hearing', () => {
    assert.match(count(12).title, /12 swears found so far/);
  });

  it('says more may come while still hearing', () => {
    assert.match(count(12).title, /more/i);
  });

  it('says the count is for the whole video once complete', () => {
    assert.match(count(12, 0, true).title, /12 swears in this video/);
  });

  it('says how many have already been censored', () => {
    assert.match(count(12, 3).title, /3 already censored/);
  });

  it('says one swear in the singular', () => {
    assert.match(count(1).title, /1 swear found/);
  });

  it('says when nothing has been found', () => {
    assert.match(count(0).title, /no swearing found so far/i);
  });

  it('says when a complete video has none', () => {
    assert.match(count(0, 0, true).title, /no swearing in this video/i);
  });

  it('says the same to assistive technology', () => {
    assert.equal(count(12, 3).label, count(12, 3).title);
  });
});

describe('toggle: popupStatus', () => {
  it('says the service is left alone when off', () => {
    assert.match(popupStatus({ enabled: false, tabTitle: 'FoulFilter is filtering this video.' }), /not contact/i);
  });

  it('ignores the tab when off (its badge may not have caught up)', () => {
    assert.doesNotMatch(popupStatus({ enabled: false, tabTitle: 'FoulFilter is filtering this video.' }), /filtering/);
  });

  it('repeats what the tab says when on', () => {
    assert.equal(
      popupStatus({ enabled: true, tabTitle: 'FoulFilter is filtering this video (7% prepared).' }),
      'FoulFilter is filtering this video (7% prepared).',
    );
  });

  it('points at YouTube when the tab says nothing', () => {
    assert.match(popupStatus({ enabled: true, tabTitle: 'FoulFilter' }), /YouTube video/);
  });

  it('points at YouTube when there is no tab title', () => {
    assert.match(popupStatus({ enabled: true, tabTitle: null }), /YouTube video/);
  });

  it('ignores a stale off title once on', () => {
    assert.match(popupStatus({ enabled: true, tabTitle: globalBadge(false).title }), /YouTube video/);
  });

  it('is one line', () => {
    for (const enabled of [true, false]) assert.doesNotMatch(popupStatus({ enabled, tabTitle: null }), /\n/);
  });
});

describe('toggle: createToggle', () => {
  it('reads on by default', async () => {
    assert.equal(await toggleOver().toggle.load(), true);
  });

  it('reads what is stored', async () => {
    const { toggle } = toggleOver({ [STORAGE_KEY]: { ...DEFAULT_SETTINGS, enabled: false } });
    assert.equal(await toggle.load(), false);
  });

  it('saves off', async () => {
    const { toggle, storage } = toggleOver();
    await toggle.set(false);
    assert.equal(storage.items[STORAGE_KEY].enabled, false);
  });

  it('returns what it saved', async () => {
    assert.equal(await toggleOver().toggle.set(false), false);
  });

  it('keeps the other settings', async () => {
    const { toggle, storage } = toggleOver({ [STORAGE_KEY]: { ...DEFAULT_SETTINGS, censorMethod: 'bleep' } });
    await toggle.set(false);
    assert.equal(storage.items[STORAGE_KEY].censorMethod, 'bleep');
  });

  it('refuses anything but a boolean', async () => {
    const { toggle, storage } = toggleOver();
    await toggle.set('off');
    assert.equal(STORAGE_KEY in storage.items, false);
  });

  it('tells a subscriber when the switch moves', async () => {
    const { toggle } = toggleOver();
    const seen = [];
    toggle.subscribe((enabled) => seen.push(enabled));
    await toggle.set(false);
    assert.deepEqual(seen, [false]);
  });

  it('does not tell a subscriber about other settings', async () => {
    const { toggle, store } = toggleOver();
    const seen = [];
    toggle.subscribe((enabled) => seen.push(enabled));
    await store.save({ censorMethod: 'bleep' });
    assert.deepEqual(seen, []);
  });

  it('stops telling once unsubscribed', async () => {
    const { toggle } = toggleOver();
    const seen = [];
    toggle.subscribe((enabled) => seen.push(enabled))();
    await toggle.set(false);
    assert.deepEqual(seen, []);
  });
});

describe('toggle: applyToggle (the service worker side)', () => {
  it('sets OFF on every tab without a badge of its own when off', async () => {
    const action = fakeAction();
    await applyToggle({ enabled: false, action });
    assert.deepEqual(
      action.calls.find((c) => c[0] === 'text'),
      ['text', { text: 'OFF' }],
    );
  });

  it('clears the global badge when on', async () => {
    const action = fakeAction();
    await applyToggle({ enabled: true, action });
    assert.deepEqual(
      action.calls.find((c) => c[0] === 'text'),
      ['text', { text: '' }],
    );
  });

  it('sets the colour and title globally, never for one tab', async () => {
    const action = fakeAction();
    await applyToggle({ enabled: false, action });
    assert.ok(action.calls.every(([, d]) => !('tabId' in d)));
  });

  it('sets text, colour and title', async () => {
    const action = fakeAction();
    await applyToggle({ enabled: false, action });
    assert.deepEqual(action.calls.map((c) => c[0]).sort(), ['color', 'text', 'title']);
  });

  it('does nothing without a toolbar button', async () => {
    await assert.doesNotReject(applyToggle({ enabled: false, action: undefined }));
  });

  it('never rejects when the toolbar refuses', async () => {
    const refuse = async () => {
      throw new Error('no');
    };
    const action = { setBadgeText: refuse, setBadgeBackgroundColor: refuse, setTitle: refuse };
    await assert.doesNotReject(applyToggle({ enabled: false, action }));
  });

  it('hands the move to the launcher (D04: Doorman)', async () => {
    const seen = [];
    await applyToggle({ enabled: true, action: fakeAction(), launcher: { switched: async (e) => seen.push(e) } });
    assert.deepEqual(seen, [true]);
  });

  it('hands it over with no toolbar button too', async () => {
    const seen = [];
    await applyToggle({ enabled: false, action: undefined, launcher: { switched: async (e) => seen.push(e) } });
    assert.deepEqual(seen, [false]);
  });

  it('never rejects when the launcher fails', async () => {
    const launcher = { switched: async () => Promise.reject(new Error('no')) };
    await assert.doesNotReject(applyToggle({ enabled: true, action: fakeAction(), launcher }));
  });
});
