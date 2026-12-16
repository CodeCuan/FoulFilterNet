// The service worker (an ES module). A thin adapter: it relays content-script
// and options-page messages to the local service and replies with the result.
// It also sets the toolbar badge a content script asks for (`ff/badge`) on
// that script's tab. All the logic is in relay.js; nothing is kept between
// messages, because MV3 stops an idle worker.
//
// D01: whichever switch moves (popup or under the player), the worker hears
// it through chrome.storage and hands it to toggle.js's applyToggle, the one
// place the worker reacts to on/off. It also applies the stored state when the
// browser starts or the extension is (re)loaded, because Chrome forgets a
// global badge at restart.
//
// D04: applyToggle hands a move to launcher-control.js, which switches the
// service on or off through Doorman and follows a start; Doorman's own state
// is read at startup (adopting it, on or off), every minute while on (an
// alarm), and when the popup or a watch page asks (`ff/launcher`).

import { LAUNCHER_ALARM, createLauncherControl } from './launcher-control.js';
import { createLauncherStore } from './launcher.js';
import { isFromExtension, isProtocolMessage } from './protocol.js';
import { createRelay } from './relay.js';
import { createSettingsStore } from './settings.js';
import { applyToggle, createToggle } from './toggle.js';

const store = createSettingsStore({ area: chrome.storage.sync, onChanged: chrome.storage.onChanged });
const toggle = createToggle({ store });

// Wrapped so fetch is always called with the global as `this`.
/** @type {(input: string, init?: RequestInit) => Promise<Response>} */
const fetchFromWorker = (input, init) => fetch(input, init);

const launcher = createLauncherControl({
  loadSettings: store.load,
  setEnabled: toggle.set,
  snapshots: createLauncherStore({ area: chrome.storage.local, onChanged: chrome.storage.onChanged }),
  fetch: fetchFromWorker,
  alarms: chrome.alarms,
});

const relay = createRelay({
  loadSettings: store.load,
  fetch: fetchFromWorker,
  action: chrome.action,
  refreshLauncher: () => launcher.refresh(),
});

// Registered synchronously at the top level, as MV3 requires, so a message
// that wakes the worker is not missed.
chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (!isProtocolMessage(message) || !isFromExtension(sender, chrome.runtime.id)) {
    return false;
  }
  relay.handle(message, sender).then(sendResponse);
  return true; // the reply is sent asynchronously
});

// Top level for the same reason: a storage change wakes the worker.
toggle.subscribe((enabled) => applyToggle({ enabled, action: chrome.action, launcher }));

// And an alarm wakes it: the periodic check that sees an idle stop.
chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === LAUNCHER_ALARM) launcher.refresh();
});

// The stored switch, without the launcher (reading it is not moving it), then
// Doorman's state, adopted either way: the browser was closed meanwhile.
const applyStored = () =>
  toggle
    .load()
    .then((enabled) => applyToggle({ enabled, action: chrome.action }))
    .then(() => launcher.refresh({ startup: true }));
chrome.runtime.onStartup.addListener(applyStored);
chrome.runtime.onInstalled.addListener(applyStored);
