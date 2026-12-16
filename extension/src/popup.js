// The toolbar popup (D01): the On/Off switch and one line of status. A thin
// adapter over toggle.js; it never talks to the service, so opening it costs
// nothing when FoulFilterNet is down or switched off.

import { createSettingsStore } from './settings.js';
import { createToggle, popupStatus, switchView } from './toggle.js';

/** How long a YouTube tab takes to restate its badge after the switch moves, ms. */
const TAB_CATCH_UP_MS = 300;

const toggle = createToggle({
  store: createSettingsStore({ area: chrome.storage.sync, onChanged: chrome.storage.onChanged }),
});

const button = /** @type {HTMLButtonElement} */ (document.getElementById('switch'));
const stateText = /** @type {HTMLElement} */ (document.getElementById('state'));
const status = /** @type {HTMLElement} */ (document.getElementById('status'));
const optionsLink = /** @type {HTMLAnchorElement} */ (document.getElementById('options'));

let enabled = true;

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
  status.textContent = popupStatus({ enabled: on, tabTitle: await tabTitle() });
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

toggle.load().then(show);
