# 09 — Flag and review (F01–F04)

[10](10-real-clips-plan.md) (R01) adds swears taken from a video, and other ways of cutting
a clip, to what is described here.

## Why

Every timing number in this repository was measured on synthetic speech. On
2026-12-25 a waveform edge finder was tried against the fixtures and rejected:
it leaked, and the fixtures could not say how it would do on real audio, because
their swears are spliced in with up to 40 ms of silence at each join. The user
hears the real failures while watching. This captures them, with the audio,
and lets the user mark exactly where the swear is, giving a private test set the
evaluator can read.

The same trial suggests F-words are cut about half a second too wide in clear
speech, but the obvious fix (trust DTW when the word has a sane length) dropped
crosstalk coverage from 27/29 to 18/29. Settling that needs this data.

## What the user does

1. **On YouTube**, a `Flag` button sits in the row under the player, after the
   swear count. Clicking it notes the playhead *at that moment* and opens two
   choices in the same row: **Missed a swear** and **Bad cut**. One more click
   saves. The row then says "Saved", with a small note box and a **Review** link.
   The video never pauses.
2. **In the review window** (`/review` on the local service) the flags are
   listed, unreviewed first. Opening one shows the clip's waveform with today's
   cuts drawn on it, and plays it three ways: **original**, **as cut today**, **as
   marked**. The user judges each cut and draws the true swears.
3. **Saving** the review writes ground truth. Reviewed flags are the test set.

### Judging a cut

The page asks about one stretch of the clip, the **scored region** (default: 5 s
before the flag to 2 s after, grown to hold any cut it touches whole; draggable. The
user chose 5 s on 2026-12-25; the plan first said 15).
Only cuts in it need a verdict, and saving means "every swear in this stretch is
marked". Outside it nothing is claimed, so an unnoticed swear elsewhere cannot be
scored later as a false positive.

| Verdict | Button | Truth it creates |
|---|---|---|
| `good` | Fine | the marked span |
| `timing` | Right swear, cut too long or short | the marked span; this is the "swear, then a long needless silence" case |
| `not_a_swear` | Not a swear | none |

A swear with no cut over it is a miss; the user draws a span for it. So the truth
is one thing - **the list of real swears in the region, each with a word, a start
and an end** - and missed / wrong / too long all follow from comparing it with the
cuts.

**Stayed silent, but no cut here** is a flag-level outcome (`silent_no_cut`): the
gate or the gain stuck, not detection. It is kept for debugging, with the recorded
player state, and left out of the manifest.

A mark prefilled from a cut starts **unconfirmed** on both edges, and saving needs
each edge moved or accepted: prefilled times are the very thing being measured, so
an untouched one is not evidence.

## Data

Under the data root, `flags/`, never in the repository (it is other people's
audio, and says what the user watches). Kept until the user deletes it.

```
flags/<id>.json      the flag: what was sent, what the server knew, the review
flags/<id>.flac      the clip, once captured
flags/manifest.json  every reviewed flag, in the evaluator's manifest format
flags/clips.json     every captured clip, no hits and no scored region (10)
flags/variants/      evaluator reports of clips.json, read and never written (10)
```

`<id>` is `yyyyMMdd-HHmmss-` plus 8 random hex digits. Flat, because the evaluator
names its scratch and output after the file name.

**Clip:** exactly the two transcription windows around the playhead, so the
evaluator hears what Watch heard. Windows lie on a 22 s grid from the start of the
file, so a clip cut anywhere else is windowed differently. With `m` the window of
`TranscriptionWindows.Plan(duration)` whose share holds the playhead, the clip is
`[plan[m-1].Start, plan[m].End]` (a sample's holds the end of its region instead; `m = 0`: windows 0 and 1; one window: all of it) -
50 s in the middle of a video, with at least 25 s before the playhead. `Plan` of
the clip's own length then gives the same windows; a test asserts it. It is cut
with an output `atrim`, never an input seek, which is 8 ms late on opus
([08](08-long-media-plan.md)). The outer 3 s belonged to neighbouring windows, so
the scored region stays out of them, except at the video's own start or end. Source
channels and sample rate, FLAC, so edges can be heard.

**The record:** schema version, id, request id, created time, kind, position, note;
the video (provider, id, watch URL, URL at the clip's start, title, channel,
duration); the clip (start, end, status, error, codec, format id); the **player's
own cuts** around the position with the session and revision it held; the server's
analysis (state, from-cache, Coverage; Hits, unpadded Words and Segments over the
clip), taken at once and filled in again when the capture runs, from the session or
else the saved Transcript; the configuration (model, priority pass and its five
numbers, the padding, service version); the player (method, offset, playback rate,
mode, gate action and reason, status, extension version); the review.

The cuts to judge are the player's up to the position - what was actually heard,
even if the session has since expired - and the server's after it. Parts of the clip
outside Coverage are shaded as not yet heard by the filter.

Every title, channel and note is untrusted text: length-capped by the server and
only ever written with `textContent`.

## Server (F01)

`src/FoulFilterNet.Web/Flags/`: `FlagRecord` and friends, `FlagStore` (atomic JSON
writes, list, delete, manifest), `FlagCapture` (a hosted worker).

| Route | Does |
|---|---|
| `POST /flags` | `{request_id, provider, video_id, position, kind, title?, channel?, cuts?, session?, revision?, player?}` → 201 with the flag; the same `request_id` again → 200 with the same flag |
| `GET /flags` | Summaries, newest first |
| `GET /flags/{id}` | The whole record, and `judge`: the cuts, default region, limits, words and Coverage the page works on, clip-relative (exact contract: [STATUS.md](STATUS.md), F01); and `variants` (10) |
| `PATCH /flags/{id}` | `{note}` |
| `PUT /flags/{id}/review` | `{outcome, region: [from, to], cuts: [{start, end, verdict}], swears: [{phrase, start, end}]}`, clip-relative seconds; `outcome` is `marked` or `silent_no_cut` |
| `POST /flags/{id}/capture` | Try the audio again |
| `POST /flags/samples` | Swears from a video, as flags of kind `sample`, which `POST /flags` refuses (10) |
| `GET /flags/{id}/clip` | The FLAC, with range support |
| `DELETE /flags/{id}` | Record and clip |
| `GET /review` | The page |

- **Saved first, captured second.** The record is on disk before the 201, status
  `pending`. A flag is never lost to a failed download.
- **Audio:** the kept download while the session is unfinished, copied under the
  cache's own lock by a new `WatchAudioCache.TryCopyTo` that neither touches nor
  deletes the entry (`TryOpen` rewrites it, and deletes it on a sharing violation).
  Otherwise fetched again through `IWebAudioSource`: Watch outruns the viewer and
  deletes its download on completion, so this is the usual case. The fetched file
  stays in `scratch/flags/` for an hour after that video's last flag, so several
  flags in one viewing cost one download; startup empties scratch.
- One capture at a time; `pending` flags are picked up again at startup, after
  `StorageHousekeeping`, which also creates `flags/`; a failure is recorded with its
  reason and can be retried from the page.
- A pending capture counts as busy in `/activity`, so Doorman does not stop it.
- **Ids:** `{id}` must match `^\d{8}-\d{6}-[0-9a-f]{8}$` before any path is built;
  listing uses the same pattern, which is what keeps `manifest.json` and `clips.json`
  out of it.
- A JSON content type is demanded on every write, the body-less ones included, and
  there is no CORS policy, so another web page can neither create nor read flags.
  Bodies are capped at 64 KB and `player` has a fixed schema.
- **Words:** pairing needs the list's own phrase, so `phrase` is resolved against
  the Bad Words List to the longest entry it matches and the record says which.
  One that is not on the list is kept as `on_list: false` and left out of the
  manifest. A merged cut (`a+b`) prefills one mark per phrase.
- A review must judge every cut touching the region, and every swear must have a
  word and lie inside the region with `start < end`.

## Evaluator (F02)

A fixture may carry an optional `"scored": [from, to]`. Absent, nothing changes: both
checked-in manifests must score exactly as before. With it:

- A report whose midpoint is outside (the edges count as inside) is ignored, neither
  found nor false positive, **unless it is paired with a marked swear its cut
  overlaps**. The merger can fuse a marked swear's cut with an unjudged one beyond the
  edge, which moves the midpoint out; that swear was still cut. "Its cut" is the report
  with the padding still to come, so raw words and final hits are judged alike.
- Overlap, not the usual 1 s match window: an unjudged swear just past the edge must
  not stand in for a missed one just inside it.
- Censored time is whatever falls inside the region, an ignored report's tail included.
- A region that is not two finite numbers with `from < to`, `null` included, or a hit
  not inside it, is an `InvalidDataException` naming the file. Scoring the whole clip
  instead would count every unjudged swear as a false positive.
- The JSON report adds `scored` and `ignored` to such a fixture, and to no other.

**Reading the scores.** Flagged clips are mostly failures, by selection. Compare runs
on this set with each other; never compare its rates with the crosstalk or original
ones. A `good` verdict on a neighbouring cut is the only ordinary case it holds.

## Review page (F03)

`wwwroot/review.html`, `review.css`, `review.js`, `review-player.js` (Web Audio), and
`review-model.js` (pure: selection, dragging, snapping, validation, time mapping). Tested
with Node's runner in `tests/review-page`. No dependencies.
Mockup: [mockups/09-review.html](mockups/09-review.html).

- Web Audio decodes the clip once; the waveform is drawn from the samples.
  "As cut" and "as marked" are gain automation over the same buffer.
- Zoom to 5 ms per pixel or finer; drag edges, or type times, or nudge 10 ms with
  the arrow keys. "Play edge" plays 300 ms either side of an edge, which is how an
  edge is judged by ear.
- The words Whisper heard are printed under the waveform at their times.
- Keys: space plays, `[` and `]` set the edge at the playhead, delete removes - none
  of them while a text field has focus. Each edge is a focusable `role="slider"`.
- The region splits no cut and holds every marked swear: an edge dropped inside a cut goes
  to the cut's nearer side.
- Mouse wheel zooms around the pointer; the buttons do the same for the keyboard.

## YouTube button (F04)

`flag-control.js` (adapter) in the existing switch's row, `flag-model.js` (pure),
`ff/flag` and `ff/flag-note` in `protocol.js`, `relay.js` and `api-client.js`.

- Shown while the switch is on; disabled during an ad, whose `currentTime` is not the
  video's.
- The first click takes the video id, title, channel, position and the cuts being
  applied, together; the choice only sends them.
- A failed save says "Not saved" with **Retry**, which sends the same capture and the
  same `request_id`, so a timeout that did save cannot make a second flag.
- The note belongs to the flag's id. Moving to another video resets the row.
- Key events from the whole row stop there: YouTube's shortcuts (`k`, `m`, `f`,
  space) would otherwise fire, since the closed shadow root hides the input from it.
- "Saved" and "Not saved" are announced (`role="status"`).
- Review opens the saved server URL's `/review#<id>` in a new tab.
- The cuts sent are those the viewer *heard*: after "Play now" a Hit can arrive once its
  stretch has already played, and is then left out (`flag-cuts.js`).
- What was not saved when the row moves on is tried again in the background, never on
  another video's row; an unsent note is sent.

## Using it

```bash
dotnet run -c Release --project src/FoulFilterNet.Evaluation -- \
  --manifest "$LOCALAPPDATA/FoulFilterNet/flags/manifest.json" \
  --bad-words <a copy of the list> --innocent none.mp3 --work <scratch>/flags
```

A flag with no swears is a fixture with no hits, so any cut in its region is a false
positive.

## Not in this version

File jobs from the upload page (the user has the file; the flow differs), sending
flags anywhere, and changing any cut timing.

## Independent review (2026-12-25)

An agent that had not seen the design's reasoning reviewed it against the code before
anything was built. What it changed: the scored region, list-resolved words, the
player's own cuts, window-aligned clips, the non-destructive cache copy, retry with a
request id, ads and navigation, the id check, `silent_no_cut`, key handling and
unconfirmed edges. Not taken as proposed: fetching once per batch of pending flags -
flags arrive minutes apart, so the fetched file is kept for an hour instead.
