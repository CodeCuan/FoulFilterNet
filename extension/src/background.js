// The service worker (an ES module). A thin adapter: it relays content-script
// and options-page messages to the local service and replies with the result.
// It also sets the toolbar badge a content script asks for (`ff/badge`) on
// that script's tab. All the logic is in relay.js; nothing is kept between
// messages, because MV3 stops an idle worker.
//
// D01: whichever switch moves (popup or under the player), the worker hears
// it through chrome.storage and hands it to toggle.js's applyToggle, the one
// place the worker reacts to on/off (D04 adds Doorman there). It also applies
// the stored state when the browser starts or the extension is (re)loaded,
// because Chrome forgets a global badge at restart.

import { isFromExtension, isProtocolMessage } from './protocol.js';
import { createRelay } from './relay.js';
import { createSettingsStore } from './settings.js';
import { applyToggle, createToggle } from './toggle.js';

const store = createSettingsStore({ area: chrome.storage.sync, onChanged: chrome.storage.onChanged });
const toggle = createToggle({ store });

const relay = createRelay({
  loadSettings: store.load,
  // Wrapped so fetch is always called with the global as `this`.
  fetch: (input, init) => fetch(input, init),
  action: chrome.action,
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
toggle.subscribe((enabled) => applyToggle({ enabled, action: chrome.action }));

const applyStored = () => toggle.load().then((enabled) => applyToggle({ enabled, action: chrome.action }));
chrome.runtime.onStartup.addListener(applyStored);
chrome.runtime.onInstalled.addListener(applyStored);
