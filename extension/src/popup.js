// The toolbar popup (D01): the On/Off switch and one line of status. A thin
// adapter over toggle.js; it never talks to the service, so opening it costs
// nothing when FoulFilterNet is down or switched off.
//
// D04: opening it asks the worker to read Doorman (`ff/launcher`; only the
// worker talks to Doorman, as only it talks to the service), and it follows
// the snapshot the worker keeps in chrome.storage.local, so Starting… turns
// into ready while it is open. launcher.js decides the lines.

import { createLauncherStore, launcherLines } from './launcher.js';
import { createMessenger, launcherMessage } from './protocol.js';
import { createSettingsStore } from './settings.js';
import { createToggle, popupStatus, switchView } from './toggle.js';

/** How long a YouTube tab takes to restate its badge after the switch moves, ms. */
const TAB_CATCH_UP_MS = 300;

const settingsStore = createSettingsStore({ area: chrome.storage.sync, onChanged: chrome.storage.onChanged });
const toggle = createToggle({ store: settingsStore });
const snapshots = createLauncherStore({ area: chrome.storage.local, onChanged: chrome.storage.onChanged });
const send = createMessenger((message) => chrome.runtime.sendMessage(message));

const button = /** @type {HTMLButtonElement} */ (document.getElementById('switch'));
const stateText = /** @type {HTMLElement} */ (document.getElementById('state'));
const status = /** @type {HTMLElement} */ (document.getElementById('status'));
const optionsLink = /** @type {HTMLAnchorElement} */ (document.getElementById('options'));
const launcherLine = /** @type {HTMLElement} */ (document.getElementById('launcher'));
const noteLine = /** @type {HTMLElement} */ (document.getElementById('note'));

let enabled = true;
let launcherEnabled = true;
/** @type {import('./launcher.js').LauncherSnapshot | null} */
let snapshot = null;

/**
 * @param {HTMLElement} element
 * @param {string | null} text
 */
function line(element, text) {
  element.textContent = text ?? '';
  element.hidden = text === null;
}

/** The active tab's toolbar title, which each YouTube tab keeps current; null if unreadable. */
async function tabTitle() {
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    return typeof tab?.id === 'number' ? await chrome.action.getTitle({ tabId: tab.id }) : null;
  } catch {
    return null;
  }
}

/** @param {boolean} on */
async function show(on) {
  enabled = on;
  const view = switchView(on);
  button.setAttribute('aria-checked', String(view.checked));
  button.title = view.title;
  stateText.textContent = view.state;
  button.disabled = false;
  const lines = launcherLines({ enabled: on, launcherEnabled, snapshot });
  status.textContent = lines.status ?? popupStatus({ enabled: on, tabTitle: await tabTitle() });
  line(launcherLine, lines.launcher);
  line(noteLine, lines.note);
}

button.addEventListener('click', async () => {
  button.disabled = true;
  await show(await toggle.set(!enabled));
});

optionsLink.addEventListener('click', (event) => {
  event.preventDefault();
  chrome.runtime.openOptionsPage();
});

// The under-player switch, or another window, moved it.
toggle.subscribe((on) => {
  show(on);
  // The tab restates its badge a moment later; read it again for the status line.
  setTimeout(() => show(enabled), TAB_CATCH_UP_MS);
});

// The worker's snapshot changed: a start progressing, or the read below answering.
snapshots.subscribe((next) => {
  snapshot = next;
  show(enabled);
});

// Another window changed launcher control in the options.
settingsStore.subscribe((next) => {
  launcherEnabled = next.launcherEnabled;
});

settingsStore.load().then(async (settings) => {
  launcherEnabled = settings.launcherEnabled;
  snapshot = await snapshots.load();
  await show(settings.enabled);
  // Doorman's state now (an idle stop since the last check shows as Off at once).
  const reply = await send(launcherMessage());
  if (reply.ok) {
    snapshot = /** @type {any} */ (reply).launcher ?? snapshot;
    show(enabled);
  }
});
