# 07 — Signed-in fetches from a dedicated Firefox profile (W21)

## Why

On 2026-12-18 YouTube began answering every signed-out request from this
network with "Sign in to confirm you're not a bot" (W20). On 2026-12-19 it was
still there, and two cheaper ways out were measured and failed:

- **A newer yt-dlp.** The container's 2026.12.12 failed the same way as the
  host's 2026.08.19.
- **A PO-token provider** (`bgutil-ytdlp-pot-provider` 2.0.2, the HTTP server in
  Docker plus its yt-dlp plugin). yt-dlp loaded the plugin
  (`bgutil:http-2.0.2 (external)`), but no `Generating a … PO Token` line ever
  appeared: the player request was refused before a token was asked for. The
  plugin's own README says a token does not lift an IP-level sign-in demand.

A real browser that is signed out gets the same wall. The built-in browser on
this machine showed "Sign in to confirm that you're not a bot" on
`jNQXAC9IVRw`, and the player response's `playabilityStatus` was
`LOGIN_REQUIRED`. Only signed-in Chrome plays. So from this network, any fetch
needs a signed-in Google session (or a different egress IP address). Capturing
the audio in the extension would only borrow the user's own signed-in Chrome
session, and it would cost a redesign of ADR-0007. This plan borrows a session
from a **throwaway** account instead, and changes nothing about the two
streams.

## Decision

yt-dlp reads cookies at fetch time from a **dedicated Firefox profile** that the
user signs in to a throwaway Google account once:
`--cookies-from-browser firefox:<profile path>`. This reverses W20's
never-pass-cookies decision, and it is opt-in: with the setting blank, every
command line is byte-for-byte what it is today.

Why a live profile rather than an exported `cookies.txt`:

- **There is nothing to re-export.** Each fetch reads the profile's current
  `cookies.sqlite`. When Google rotates a cookie, the user opens the profile,
  loads YouTube and closes it again, and the next fetch has the fresh cookie.
- **Nothing is written back.** `--cookies FILE` makes yt-dlp save its jar to
  that file on exit; `--cookies-from-browser` alone does not. yt-dlp copies the
  database to a temporary directory before reading it, so a read-only mount and
  an open browser are both fine.
- **Firefox, not Chrome.** Chrome on Windows encrypts its cookies with
  app-bound encryption, which yt-dlp mostly cannot read. Firefox stores them in
  plain SQLite on Windows and Linux alike, so a Linux container can read a
  Windows profile directly.

Why the profile lives in the data directory
(`%LOCALAPPDATA%\FoulFilterNet\firefox-profile`): compose already mounts that
directory at `/data`, so the container needs no new volume, and
`StorageHousekeeping` only ever empties `uploads/` and `scratch/`. The setting
names the path, so any other location works natively; in the container it has
to be under `/data` unless the user adds a mount.

## The setting

`Sources:CookiesFromBrowser` (string, default blank = off). The value is
yt-dlp's own `BROWSER[+KEYRING][:PROFILE][::CONTAINER]` spec, passed through
unchanged as the single argument after `--cookies-from-browser`. Passing the
spec straight through keeps the code browser-agnostic. Documented examples:

- native: `firefox:C:\Users\<you>\AppData\Local\FoulFilterNet\firefox-profile`
- container: `firefox:/data/firefox-profile`, set via compose's
  `Sources__CookiesFromBrowser: ${FOULFILTER_COOKIES_FROM_BROWSER:-}`, with a
  commented line in `.env.example`.

The value comes only from configuration, never from the browser. It is one
argv element placed before `--`, and optparse binds the next element as the
option's value even if it starts with `-`, so it cannot become a separate
option. There is no shell string to escape.

## Changes

### Sources

- `SourcesOptions.CookiesFromBrowser` (`string?`), with an XML doc carrying the
  reasoning above in short.
- `YtDlpArguments.ForFetch(video, directory, denoPath, cookiesFromBrowser)`:
  when the value is non-blank, append `--cookies-from-browser <value>` after the
  `--js-runtimes` pair and before `--format`. When blank, the list is unchanged.
  Never add `--cookies`.
- `WebAudioFailure.CookiesInvalid`, appended last so the existing values keep
  their numbers. It means the configured cookies could not be read, or YouTube
  no longer accepts them, and the fix is the user's: sign the profile in again,
  or use a new account. `YtDlpDiagnostics.Classify` gains rules, checked
  **before** the bot-check rule:
  - the warning that the provided YouTube account cookies are no longer valid
    (yt-dlp: "The provided YouTube account cookies are no longer valid"). Match
    it in **any** line, not only errors, because it is a warning that precedes
    the bot-check error. It is the one exception to "warnings are read only when
    there is no error line"; say so in the remarks.
  - yt-dlp failing to load the cookies at all, for example "could not find
    firefox cookies database" or "failed to load cookies". Take the exact
    phrases from yt-dlp's `yt_dlp/cookies.py` and `extractor/youtube/` at the
    installed version, and capture real output where you can (see Testing).
- `YtDlpAudioSource.Interpret`: when cookies are configured and the kind comes
  out `BotCheck`, report `CookiesInvalid`. With a signed-in session, a bot check
  means this account is not good enough, which is the same user action as
  expired cookies. Signed-out runs keep `BotCheck`.
- `Advice(CookiesInvalid)`: "Open the Firefox profile named by
  Sources:CookiesFromBrowser, check it is still signed in to YouTube, then
  close it; if YouTube has blocked the account, sign the profile in with
  another one."
- `YtDlpDiagnostics.CookieAdvice`: the cut stays, because yt-dlp's
  `--cookies` wiki links are still noise, but the comment's "this tool never
  passes cookies" becomes true only when the setting is blank. Reword it. The
  same goes for `WebAudioFailure.SignInRequired`'s "never passes cookies".
- **Never log or surface cookie values.** yt-dlp does not print them without
  `-v`, and we never pass `-v`. Logging the profile path is fine.

### Web

- `WatchView` failure wire name: `CookiesInvalid => "cookies_invalid"`.
- At startup, log once at Information whether signed-in fetches are on
  ("yt-dlp reads cookies from <spec>" / nothing when off). `GET /config` is
  **unchanged**: no contract change.

### Extension

- `FAILURE_ADVICE.cookies_invalid`: "FoulFilterNet's YouTube sign-in has
  expired or been blocked. Open its Firefox profile, check it is signed in, and
  close it; if the account was blocked, sign in with another one."
- Add `cookies_invalid` to the list in `api-client.js`'s `failureKind` doc
  comment. An older extension shows the generic advice for the unknown kind,
  as W20 already relies on.
- Rework `bot_check`'s advice. It claims the block "usually clears by itself
  within hours", which W20 measured to be false here (it has lasted two days).
  New text: "YouTube is refusing signed-out requests from this network.
  FoulFilterNet can fetch signed in: see 'Signed-in fetches' in its README."

### Compose and docs

- `docker-compose.yml`: add the `Sources__CookiesFromBrowser` environment
  line above, with a comment. No new volume.
- `.env.example`: commented `FOULFILTER_COOKIES_FROM_BROWSER=firefox:/data/firefox-profile`.
- README: add the configuration key row, and a **"Signed-in fetches"**
  subsection under Watching web video covering:
  1. Why: the bot check, and that signed-out yt-dlp, a newer yt-dlp and a PO
     token all failed.
  2. **Use a throwaway Google account, never your own.** YouTube can ban
     accounts used this way, and the profile's cookies are a live session for
     that account.
  3. Setup, in PowerShell:
     `& "C:\Program Files\Mozilla Firefox\firefox.exe" -CreateProfile "foulfilter $env:LOCALAPPDATA\FoulFilterNet\firefox-profile"`,
     then `firefox.exe -P foulfilter -no-remote`. Sign in to youtube.com, play
     any video for a few seconds, and **close Firefox**. Firefox writes recent
     changes to `cookies.sqlite-wal`, and yt-dlp copies only `cookies.sqlite`,
     so a running Firefox may hide the newest cookies.
  4. Set the key (natively, or `.env` for the container), and restart.
  5. When the overlay says the sign-in has expired: open the profile, load
     YouTube, close it. If the account is blocked, delete the profile's
     contents, sign in with a new account, and change nothing else.
  6. Terms: downloading with an account is still against YouTube's Terms
     (see the existing ToS paragraph). This is the user's choice to make.
- `docs/STATUS.md`: a W21 row (Why / Built / Measured / Not done), and amend
  W20's "Rejected for now: passing cookies" to point at W21. Record the
  PO-token experiment as a measured, rejected option.
- This file.

## Testing

TDD, dense, fact-per-test, in the existing `Sources.Tests`, `Web.Tests` and
extension test styles:

- `YtDlpArguments`: blank, whitespace and null leave the list exactly as it is
  today (assert the whole list against the current expectation); a value adds
  the pair at the stated position, before `--`; a value starting with `-` is
  still one element right after the flag; `--cookies` never appears.
- `YtDlpDiagnostics.Classify`: the no-longer-valid warning plus the bot-check
  error gives `CookiesInvalid`; each load-failure phrase gives
  `CookiesInvalid`; the plain bot-check sample still gives `BotCheck`; and
  every existing sample keeps its kind.
- `YtDlpAudioSource`: with cookies configured, the bot-check stderr gives
  `CookiesInvalid` with the cookie advice; without cookies, it gives `BotCheck`;
  the configured spec reaches the runner's argument list.
- `WatchView.Of(CookiesInvalid)` gives `cookies_invalid`, and every enum value
  has a wire name (there may already be a test that walks the enum).
- Extension: the advice exists for `cookies_invalid`, and the new `bot_check`
  text renders.

Samples: add the real lines to `YtDlpSamples` when they can be captured.
Pointing yt-dlp at an empty directory
(`--cookies-from-browser firefox:<empty scratch dir> --simulate <url>`) fails
while loading the cookies, before any YouTube request, so the load-failure line
can be captured locally. If running yt-dlp is not permitted in the session,
take the phrase from yt-dlp's source at the installed version, say so in the
sample's comment and the STATUS row, and leave capturing the real line to the
live check.

**Not in this task:** the live check against YouTube with a signed-in
profile. The user will supply the profile later. Record it as *Not done* in
STATUS, together with the follow-up below.

## Review (2026-12-19, against yt-dlp 2026.08.19's source)

These claims were checked in `yt_dlp/cookies.py`, `YoutubeDL.py` and
`extractor/youtube/_base.py` at the tag:

- **Nothing is written back:** confirmed. `save_cookies` saves only a jar that
  has a filename, which comes from `--cookies` alone.
- **Firefox runs during a fetch:** `_open_database_copy` does
  `shutil.copy(cookies.sqlite)` and nothing else, so `-wal` is ignored. Firefox
  checkpoints the WAL into the main file when it closes, which is why the
  README says to close Firefox; that step is required, not just advice.
- **A path as the profile:** `_is_path` checks for the platform's separator,
  and `_firefox_cookie_dbs` globs `<root>/cookies.sqlite` first, so both
  `firefox:/data/firefox-profile` (Linux) and `firefox:C:\…\firefox-profile`
  (Windows) name the profile folder directly.
- **The expiry warning text:** confirmed verbatim, in `_base.py`: "The provided
  YouTube account cookies are no longer valid." It appears only when cookies
  were passed but held no auth cookies.
- **The load failure:** every browser-read exception is re-raised as
  `CookieLoadError('failed to load cookies')`, and the cause is "could not
  find firefox cookies database in …". This line has **no
  `[youtube] id:` prefix**, because it happens before extraction. Add a test that
  `YtDlpDiagnostics.Reason` returns it whole, and fix `StripPrefix` if it
  mangles a prefix-less line.

Two design changes came out of the review:

- **Bot check while signed in → `CookiesInvalid`** is right most of the time,
  but if YouTube bot-checks a perfectly good account, the advice to change
  accounts would cause churn. Keep the mapping: the reason line still shows
  yt-dlp's own sentence, and with an account, changing account is the only
  action the user has. Note this in the STATUS row.
- **The container's yt-dlp needs sqlite3.** The standalone `yt_dlp_linux`
  bundles it, but if the image is built and runnable, check it with
  `docker run --rm --entrypoint /usr/local/bin/yt-dlp foulfilternet:latest --ignore-config --cookies-from-browser firefox:/nonexistent --simulate https://www.youtube.com/watch?v=jNQXAC9IVRw`.
  The expected answer is the could-not-find error, not a sqlite3 warning. It
  fails on loading the cookies, before any request to YouTube. Optional: if
  the session cannot run it, list it under *Not done*.

## Risks and follow-ups

- **Signed-in web clients may need a PO token for media requests.** yt-dlp's
  PO-token guide says some clients do. If a signed-in fetch passes extraction
  but the download gets a 403, the bgutil provider measured above becomes
  relevant again: as a sidecar container with the plugin baked into the image.
  Do not build it unless the live check shows the 403.
- **Account bans.** The setup is built for this: swapping the account changes
  no configuration.
- **Session lifetime is unknown.** Google may expire a profile's session that is
  never opened. The `cookies_invalid` advice covers it; measure it in use.
