# FoulFilter extension

The Chrome (Manifest V3) half of web video filtering: it censors a YouTube
video's own audio as it plays, using Hits served by the local FoulFilterNet
service. The design is in
[docs/04-web-video-plan.md](../docs/04-web-video-plan.md) and
[ADR-0007](../docs/adr/0007-web-video-two-streams.md); what the feature does,
what it needs installed and how it behaves is in
[README.md](../README.md#watching-web-video).

## Rules

- **Plain JavaScript ES modules.** No TypeScript, no bundler, no build step:
  the files in `src/` are what Chrome loads.
- **No npm dependencies.** `package.json` exists only to declare
  `"type": "module"` and the test script. Do not add `dependencies` or
  `devDependencies`.
- **Pure modules in `src/`, tested densely.** Anything that is a decision
  (video IDs, coverage, the Playback Gate, gain scheduling) is a pure module
  with no DOM or `chrome.*` access, and gets thorough tests in `test/` with
  `node:test` and `node:assert/strict`.
- **Adapters stay thin.** Code that touches the DOM, Web Audio or `chrome.*`
  only translates between the browser and the pure modules; it holds no logic
  worth testing on its own and is verified by hand.

## Installing (load unpacked)

1. Start FoulFilterNet (by default it listens on `http://localhost:8000`).
2. Open `chrome://extensions` and turn on **Developer mode** (top right).
3. Click **Load unpacked** and select this `extension/` folder.
4. Open the extension's **Details → Extension options** and click **Test
   connection**. It should say web video is ready; if not, it says what is
   missing (yt-dlp or Deno on the server's `PATH`).

### The on/off switch

Two switches move the one `enabled` setting: **FoulFilter On/Off** at the
bottom right under the YouTube player, and the same switch in the popup the
toolbar button opens (with one line saying what the current tab is doing). Both
write through `chrome.storage`, so each follows the other at once, in every tab.

Off means quiet: the content script sends the service nothing (no heartbeats,
no config calls), shows no overlay, never holds or pauses the video, and opens
the audio graph to unmodified sound if it was filtering. The video's Watch
Session is not cancelled — that would be a call to the service — but left to
the server's idle timeout (2 min while working, 30 min once complete, which
makes switching back on instant). The badge says `OFF` on every tab. On again
starts the current video afresh, without a reload.

The logic lives in `src/toggle.js`. The service worker's reaction to a change,
whichever switch made it, is `applyToggle` there, which hands the move to the
launcher (below).

### The launcher: Doorman (D04)

Doorman (its own repository; `docs/06-doorman-plan.md`) is an always-on
service on `http://localhost:8001` that starts and stops the `foulfilternet`
container. With **Switch FoulFilterNet on and off with Doorman** on (the
default), the switch drives it:

- **A person's move.** On → the worker calls `POST /on`, then polls
  `GET /state` (every second for 20 s, then every 2 s, then every 5 s; for at
  most 3 min) until `ready`. Off → `POST /off` (it returns once Docker has
  stopped the container; the timeout is 20 s). Only the worker calls Doorman:
  Doorman refuses a POST from a web page's origin and allows
  `chrome-extension://`.
- **Starting…** The worker keeps what Doorman last said as a snapshot in
  `chrome.storage.local` (`launcher`). While on and Doorman says the container
  is starting (or running but not answering `/health` yet), a YouTube tab does
  not heartbeat. By default the video plays meanwhile, unfiltered (D09); with
  `holdUntilReady` on, the tab holds the video with the gate's existing `starting` hold (as
  before a Watch Session's first answer) and its overlay says *FoulFilterNet is
  starting*, never an error; the popup says *Starting FoulFilter…*. Once ready
  the tab heartbeats at once and filters, without a reload. The overlay, not
  the under-player switch, carries this: the hold shows it already, where the
  paused video is, and the switch stays a plain On/Off.
- **Doorman's truth.** The worker reads `/state` when the browser starts or
  the extension is (re)loaded, every minute while on (a `chrome.alarms` alarm:
  only an alarm wakes a stopped MV3 worker), when the popup opens, and when a
  watch page opens (`ff/launcher`; a tab also sends it every 5 s while
  waiting, which wakes a worker stopped mid-start). `desired: off` with the
  container stopped (an idle stop, or Off on Doorman's page) switches the
  extension off. That change is marked as adopted, so it never calls
  `POST /off` back; a read that a person's move overtook is dropped.
  `desired: off` with the container running was started by hand and is left
  alone (the popup notes it). `desired: on` while the extension is off is
  adopted only at startup; otherwise the extension's Off stands until someone
  moves a switch, and the popup says the service is still running (Doorman's
  idle stop takes it down within the hour).
- **No Doorman.** Unreachable, `missing` or `error`: nothing changes — the
  switch works as D01, the tab talks to FoulFilterNet directly (which may be
  running natively), and the popup shows one line with Doorman's detail. No
  page overlay is ever about Doorman. A crash (`desired: on`, stopped, "exited
  with code N") is not *starting*: the tab heartbeats and meets the usual
  failure overlay, and the popup notes the exit code.

The popup's lines: the status (Off, *Starting FoulFilter…*, or what the tab is
doing), *FoulFilterNet is ready. Will stop after 1 h idle at HH:MM* (from
`idleStopAt`, in local time; 1 h is Doorman's default idle timeout), and one
note about Doorman when there is something to say.

After editing any file, click the reload arrow on the extension's card, then
**reload any open YouTube tabs**: Chrome does not re-inject content scripts
into pages that were already open, and the old ones lose their connection to
the extension.

### Options

All eight live under one `chrome.storage.sync` key, `settings`
(`src/settings.js` owns their defaults and validation):

| Option | Default | Notes |
|---|---|---|
| **Filter YouTube videos** (`enabled`) | on | The on/off switch (above). Off means no heartbeats, no overlay, no hold, and the audio graph is never attached (or is opened, if it was) |
| **Hold each video until it can be filtered** (`holdUntilReady`) | off | Off, a video plays at once and filtering starts when the service is ready and has heard that part; what plays before then is not censored. On, the Playback Gate holds it until enough is covered. A suspended AudioContext holds either way, as the video would be silent |
| **FoulFilterNet server** (`serverUrl`) | `http://localhost:8000` | Any http(s) URL, trimmed, no credentials, query or fragment; another host is a warning, and another origin is requested as a permission when saved (below) |
| **Censor method** (`censorMethod`) | `silence` | `silence` or `bleep`; `remove` is not available live and is saved as `silence` with a warning (ADR-0004) |
| **When a video being held cannot be filtered** (`failPolicy`) | `closed` | Only with the hold on. V1's only answer: hold it, say why, and offer **Play now** |
| **Timing offset** (`offsetMs`) | `0` | Shifts every Hit, positive being later; a whole number of milliseconds, clamped to ±500. The padding is already 150 ms before and 250 ms after, so this is an escape hatch for an unusual output latency |
| **Switch FoulFilterNet on and off with Doorman** (`launcherEnabled`) | on | The switch also starts and stops the container through Doorman (above). Off for a native run, or a container you start yourself: Doorman is then never called |
| **Launcher (Doorman) URL** (`launcherUrl`) | `http://localhost:8001` | Same rules as the server URL; another origin is requested as a permission when saved, together with the server's |

The toolbar badge shows what the extension is doing in that tab: `✓` filtering,
`…` preparing, `»` playing a part not heard yet, `AD` standing aside for an ad, `MUTE` the miniplayer muted,
`OFF` switched off (on every tab), `!` something is
wrong. The overlay in the player appears only while playback is held.

### A server somewhere other than `localhost:8000`

The manifest grants `http://localhost:8000/*` and Doorman's
`http://localhost:8001/*` at install. Any other origin is
in `optional_host_permissions` (`http://*/*`, `https://*/*`) and is requested
at run time: saving (or testing) another server URL in the options page asks
Chrome for that one origin, e.g. `http://127.0.0.1:9000/*`. Refuse and the URL
is not saved. The options page accepts any http(s) URL but warns about hosts
other than `localhost`, `127.0.0.1` and `[::1]`, because the service's
`AllowedHosts` turns every other `Host` header away with a 400. Permissions
granted for an old URL are not revoked when you change it; remove them on the
extension's Details page if you care.

## Layout

| File | Kind | Does |
|---|---|---|
| `manifest.json` | | MV3 manifest; `test/manifest.test.js` checks every file it names exists |
| `src/settings.js` | pure + store | Settings schema, defaults, validation, `chrome.storage.sync` store with change subscription |
| `src/api-client.js` | pure (injected `fetch`, timers) | The W10 HTTP contract: `heartbeat`, `get`, `cancel`, `config`; results as values, never throws |
| `src/protocol.js` | pure | Messages between pages and the service worker, their validators, and `createMessenger` |
| `src/relay.js` | pure (injected) | What the service worker does with one message |
| `src/connection.js` | pure | Sentences for the user about the connection |
| `src/background.js` | adapter | Service worker: `runtime.onMessage` → relay (including `ff/badge`, applied to the sender's tab through `chrome.action`, and `ff/launcher`); the switch's changes → `applyToggle` with the launcher; the stored state at startup → the badge, then Doorman's state adopted; the one-minute alarm → a Doorman read |
| `src/toggle.js` | pure + store | The on/off switch: `createToggle({store})` (`load`, `set`, `subscribe` to moves only), what a switch and the popup say (`switchView`, `popupStatus`), the global `OFF` badge, and `applyToggle`, the worker's one reaction (badge, then the launcher) |
| `src/doorman.js` | pure (injected `fetch`, timers) | Doorman's HTTP client: `state`, `on`, `off` → `{ok, state}` / `{ok: false, error}`, never throws; `parseDoormanState` |
| `src/launcher.js` | pure + store | What Doorman's state means: the stored snapshot (`snapshotOf`, `createLauncherStore` over `chrome.storage.local`), `isStarting`, `launcherHolds`, `adoption`, `optimisticStart`, `pollDelay`, the popup's `launcherLines` |
| `src/launcher-control.js` | pure (injected) | The worker's Doorman logic: `switched` (a move: `POST /on`/`/off`, follow a start), `refresh` (read, store, adopt, follow), the adopted-change mark, the alarm |
| `popup.html`, `src/popup.js` | adapter | Toolbar popup: the switch, one line of status (the active tab's toolbar title when on, *Starting FoulFilter…* while Doorman starts it), Doorman's ready/idle-stop line and note, a link to the options; asks the worker to read Doorman when opened |
| `src/player-switch.js` | adapter (injected document) | The switch under the player: first child of `ytd-watch-flexy #below`, a row of its own in the normal flow at the left above the title (so YouTube's reflows carry it at every width), closed shadow root; carries the Flag button after the count, keeps every key pressed in the row from YouTube, and gives the focus back after YouTube moves it; put back on each sync if YouTube removed it; removes a stale copy left by an earlier content script |
| `options.html`, `src/options.js` | adapter | Options page and "Test connection" |
| `src/content-loader.js` | adapter (classic) | Content script: loads `src/content.js` as a module |
| `src/content.js` | adapter (module) | Content script entry point: hands the real browser to `content-app.js`; `localStorage.ffDebug = '1'` on YouTube logs every session event |
| `src/flag-model.js` | pure | The Flag button (F04) as a reducer: the choice, saving, *Not saved* and Retry, the note, what goes on in the background after the row moves on; `flagView` says what the row shows and `whyNotSaved` why |
| `src/flag-control.js` | adapter (injected document) | Draws `flagView`, sends the model's effects, moves the focus for a keyboard only |
| `src/flag-cuts.js` | pure | The cuts a flag sends: follows the playhead, so that a Hit which arrived after its stretch had played (**Play now**) is not reported as cut |
| `src/page-info.js` | adapter (injected document) | The title and channel YouTube shows; null while the page is still about the previous video |
| `src/row-style.js` | constants | YouTube's colours (new names, old names, light values), CSSOM styles, the focus ring |
| `src/content-app.js` | adapter (injected everything) | The wiring (W15): page watcher → session reducer → gate controller, censor controller, overlay, the under-player switch, badge and the heartbeat timer; one gate + censor controller per `<video>`; attaches the audio graph on the first `play` |
| `src/session.js` | pure | The content script's reducer: page, heartbeat replies (generation- and sequence-tagged), settings, "Play now", audio attach → state; derives the heartbeat cadence and request, the W13 gate input, censor mode, overlay and badge. Holds the failure policy (error tolerance, miniplayer mute), and the wait while Doorman starts the service |
| `src/video-id.js` | pure | `https://www.youtube.com/watch?v=<id>` → the 11-character ID, anything else → null; `isVideoId` |
| `src/page-state.js` | pure | Page events → `{phase: idle/leaving/watching, videoId, adShowing, hasVideoElement, generation}`; `shouldMute`, `isFilterable` |
| `src/page.js` | adapter (injected DOM) | `watchPage({document, window, onChange})`: YouTube's navigation events, the `<video>`, `#movie_player.ad-showing`, pagehide → page-state events |
| `src/coverage.js` | pure | Coverage intervals: `normaliseCoverage` (sort, merge touching), `coveredAhead`, `coveredRunEnd`, `contains` |
| `src/gate.js` | pure | The Playback Gate: `decideGate(input)` → `{action: hold/release/none, reason, heldByUs, resume}` and `gateOverlay(input)` → what the overlay says |
| `src/gate-controller.js` | adapter (injected video, clock) | Applies gate decisions to the `<video>`: pauses for a hold, plays only its own holds, tells the user's pauses and play presses from its own |
| `src/overlay.js` | adapter (injected document) | The overlay in `#movie_player` (closed shadow root) with the "Play now" button, and "Enable sound" for a suspended AudioContext |
| `src/schedule.js` | pure | Live Censoring's plan: Hits + playhead + rate + audio clock → `{closedNow, events: [{time, gain}]}` on the AudioContext clock for the next 2 s; `isInsideHit`, `samePlan` |
| `src/audio-graph.js` | adapter (injected AudioContext factory) | One AudioContext per page, never closed; one `MediaElementSource` per `<video>` (WeakMap); programme gain and a 1 kHz bleep gain; `InvalidStateError` → `{kind: 'audio'}` |
| `src/censor-controller.js` | adapter (injected video, graph, timers) | Re-plans every 100 ms and on media events while really playing (ADR-0007); modes `filter`/`mute`/`open`; skips unchanged plans |

### The end-to-end harness (`harness/`, development only)

Not part of the extension: nothing in `manifest.json` or `src/` refers to it
(`test/harness-integrity.test.js` checks). The service serves it at
`/dev/harness/` only when `Watch:DevFileProvider:Enabled` is on, with
`src/*.js` at `/dev/src/`, and it runs `content-app.js` unchanged on a local
`<video>` against fixture media, with Chrome's glue replaced. How to run it and
its recorded results: [docs/web-video-checklist.md](../docs/web-video-checklist.md).

| File | Kind | Does |
|---|---|---|
| `harness/index.html`, `harness/harness.css`, `harness/harness.js` | adapter | The page: `#movie_player` + `video.html5-main-video`, the wiring, the sampling loop, the report and `window.__ffHarnessResult` |
| `harness/file-bridge.js` | pure (injected fetch) | The fetch the relay uses: fake YouTube ID `ffHarness01` ⇄ dev file; the fake `window`, memory settings store and badge recorder |
| `harness/tap.js` | adapter (injected AudioContext) | The context `audio-graph.js` is given: its destination is a tap with raw / out / notched / band-passed analysers |
| `harness/self-check.js` | pure | Samples + manifest spans → PASS / FAIL / NOT PLAYED per span, extra silence as warnings |
| `harness/timeline.js` | pure | What happened in a run: holds, releases, the wait before playing, states, badges |

### Talking to the service

Only the service worker fetches. A content script's requests carry
`youtube.com` as their origin and the service has no CORS policy (on purpose,
W10), so a page cannot reach it; the worker can, through `host_permissions`.
Content scripts and the options page send a message and get the api-client's
result back:

| Message (`protocol.js` constructor) | Service call | Reply |
|---|---|---|
| `heartbeatMessage({provider, videoId, position, since?, session?})` → `ff/heartbeat` | `POST /watch` | `{ok: true, view}` |
| `getMessage({provider, videoId, since?, session?})` → `ff/get` | `GET /watch/{provider}/{id}` | `{ok: true, view}`; no session is `http` 404 |
| `cancelMessage({provider, videoId})` → `ff/cancel` | `DELETE /watch/{provider}/{id}` | `{ok: true, cancelled}` (404 → `cancelled: false`) |
| `configMessage({serverUrl?})` → `ff/config` | `GET /config` (at `serverUrl` if given, else the saved one) | `{ok: true, config}` |
| `badgeMessage({text, color, title})` → `ff/badge` | none: `chrome.action` badge text (≤ 4 characters), `#rrggbb` colour and tooltip on the sender's tab | `{ok: true}`; from a page with no tab, `invalid_request` |
| `flagMessage({requestId, provider, videoId, position, kind, title, channel, cuts, session, revision, player})` → `ff/flag` | `POST /flags` (F01) | `{ok: true, flag: {id}}`; the same `requestId` again gives the same flag. `cuts: null` is "not known" and is left out; `[]` is "cutting nothing" and is believed |
| `flagNoteMessage({id, note})` → `ff/flag-note` | `PATCH /flags/{id}` | `{ok: true, flag: {id}}` |
| `launcherMessage()` → `ff/launcher` | Doorman's `GET /state` (at the saved launcher URL), stored and adopted | `{ok: true, launcher: snapshot}`; `launcher: null` with launcher control off |

Every failure is `{ok: false, error: {kind, status?, detail?}}` with `kind`
one of `unreachable`, `timeout` (3 s; 10 s for a flag or its note, which the service flushes to disk first), `http`, `bad_response`,
`invalid_request`, or `extension` (the page could not reach the worker; from
`createMessenger`). Send with `createMessenger((m) => chrome.runtime.sendMessage(m))`,
which never rejects. `since` and `session` go on the query only when both are
known; keep both from each view and send them back.

## Module loading (rule for every task)

- **Service worker and extension pages** are ES modules
  (`"type": "module"`, `<script type="module">`) and `import` normally.
- **Content scripts** declared in the manifest are classic scripts and cannot
  `import`. The only manifest content script is `src/content-loader.js`, which
  does `import(chrome.runtime.getURL('src/content.js'))`. `src/content.js` and
  everything it imports are ordinary ES modules.
- A module loaded into the page that way must be **web accessible**: the
  manifest lists `src/*.js` for `https://www.youtube.com/*` only. Keep content
  script modules directly in `src/` (the pattern does not promise
  subdirectories), and `test/manifest.test.js` fails if the content script can
  reach a module that is not covered. Web accessible files can be fetched by
  YouTube's pages, so never put anything secret in `src/`.
- No inline scripts or event handler attributes in HTML (MV3's CSP).

## Testing

Node 22 or later:

```bash
cd extension
npm test
```

The script runs `node --test "test/**/*.test.js"`. Name test files
`*.test.js`. A bare directory argument (`node --test test/`) is not used: on
Windows, Node 22 treats it as a module path and fails.
