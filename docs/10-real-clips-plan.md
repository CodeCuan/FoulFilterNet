# 10 — Real clips to tune against (R01)

## Why

X07 (a spike, on its own branch) narrows a cut when a word profile and Whisper's timing
agree. On synthetic speech it saved 8-32% of the censored time and leaked nothing. On the
two reviewed flags it never triggered, so nothing is known about real speech. The user wants
real swears, marked by ear, and to *see and hear* how each way of cutting does on them.

Flags cannot supply this alone: they are made one at a time, while watching, and only where
something went wrong. This adds ordinary swears, taken in order from a video.

## Decision: extend `/review`, do not build a second page

The flag store, capture, waveform, players, marks, confirmed-edge rule, manifest and
`scored` region (09) are all needed unchanged. Three things are missing:

1. **Samples**: flags the user did not click, made from the first N swears of a video.
2. **Variants**: other cuts of the same clip, to look at and listen to beside today's.
3. **A comparison**: how each kind of cut does against the marks.

## What the user does

1. On `/review`, opens **Add swears from a video**, pastes a YouTube link, says how many,
   and presses **Add**. The row counts up ("heard 4 of 10") until the clips are listed.
2. Opens each one, listens (**Original**, **As cut today**, **As marked**), marks where the
   swear is, saves. Same controls as a flag.
3. Only then sees how each way of cutting did on that clip, and can listen to it
   (**Baseline**, **Word profiles**).
4. With no clip open, reads the totals over the reviewed ones.

## Samples

A sample is a `FlagRecord` with a third stored `kind`, `sample`. Capture, review, delete
and manifest treat it as a flag. `POST /flags` still accepts only `missed` and `bad_cut`:
stored kinds and requestable kinds are separate checks.

`POST /flags/samples` `{request_id, provider, video_id, count}`; `count` 1-50.

- **Source:** the Watch Session's snapshot, else the saved Transcript. The endpoint starts
  nothing. A cut counts only when its end + 2 s lies in the Coverage interval that begins
  at 0, or everything has been heard; "the first 10" must not depend on which window
  finished first, and a swear just past the frontier may belong to the same sample.
- **Answers:** still being heard and too few: **202** `{heard, wanted, ids: []}`, nothing
  saved. Enough, or all heard: **201** `{heard, wanted, ids}`, where `heard` may fall
  short. Failed session: **409** with its reason (YouTube's sign-in demand is one). No
  session and no Transcript: **409**, "start it first".
- **`count` is new swears.** One already inside the region of *any* record for that video,
  flags included, is passed over and not counted, so asking for 5 more gives the next 5
  and no swear is ever in two fixtures.
- **A merged cut `a+b` is two swears.** The cut that reaches `count` is taken whole, so 10
  can give 11.
- **Region:** the cut plus 1 s either side. Cuts whose regions touch share a sample, up to a
  10 s region; past that it splits at the midpoint between two cuts, never through one. (A
  single cut longer than that stands alone.)
- **The clip is planned from the end of the region**, held to the audio's length, not from
  `position`. A region may not pass the last 3 s of a clip, which is exactly where its
  window's share ends, so a cut straddling a share's end would otherwise be unmarkable
  (about one sample in ten).
- **Record:** nullable, not required, `sample: {from, to}` in video seconds; `schema_version`
  stays 1, so the flags already on disk load as they are. `position` is the first cut's
  start, for display. `FlagJudgement` uses `sample`, converted and held to the limits, in
  place of 5 s before to 2 s after.
- **Idempotent:** `request_id` is `<request_id>:<first cut's start in ms>`; only the base id
  is validated as a client's.
- **List order:** samples made together sort by position.

**The page** first asks `GET /watch/{provider}/{id}`. If a session it did not start is working
it only polls, because a heartbeat moves the one playhead and someone may be watching; it
says so, and takes over once that session is gone. Otherwise it sends `POST /watch` at 0, at
once and then every 45 s (the idle timeout is 2 min), and asks for samples every 3 s. It
stops both on 201, on any refusal and on leaving the page, so a refused fetch is not tried
over and over. Someone who opens the video later can still be pulled back to 0, once per beat.

## Variants

`flags/variants/<name>.json`, each **an evaluator report as it stands**; name
`[a-z0-9-]{1,40}`. `GET /flags/{id}` gains `variants: [{name, run, cuts}]`, clip-relative.

- Cuts are `finalHits.fixtures[]` with `file` = `<id>.flac`: **`reported` and `ignored`
  together**, sorted, since a report made with `scored` sets some aside.
- A clip listed with no cuts means "cuts nothing". A clip not listed has no such variant.
- `run` carries the report's model, padding and start time, shown beside the name.
- A report that cannot be read is logged and skipped; it never breaks the page.

The store also writes `flags/clips.json`: every captured clip, no hits, no `scored`.

**The comparison is between two reports made alike**, never against what the player cut:
that came from another transcription, and any difference in word times would be credited to
the setting under test. `baseline` has it off, `profiles` on; same build, clips and list,
and a shared `--transcripts` folder so the words are identical:

```
foulfilter-eval --manifest flags/clips.json --bad-words <list> --innocent none \
  --work <private>/baseline --transcripts <private>/transcripts --json flags/variants/baseline.json
Transcription__WordProfiles=true foulfilter-eval ... --work <private>/profiles \
  --transcripts <private>/transcripts --json flags/variants/profiles.json
```

`--work` matters: without it transcripts of what was watched stay in the system temp folder.
Nothing here knows about X07; any setting can be compared this way.

## Comparison

Pure, in `review-model.js`, from marks and cuts, within the region:

- **Covered**: one cut holds the whole mark. **Leak**: seconds of a mark left audible; the
  total and the **worst single one**, since one 0.12 s leak is not twelve of 0.01 s.
- **Extra**: seconds cut and not marked. **Not swears**: cuts touching no mark, counted.

Per clip under the marks, and in total, baseline against one chosen variant at a time. The
total says "n of m reviewed clips" (those both reports have), and is **separate for samples
and flags**: flags are mostly failures by selection. The sample total carries the line
"Swears today's filter found. This says nothing about ones it missed." Left out: swears on
no list and `silent_no_cut` reviews. The page fetches the reviewed records by id for this.
The evaluator stays the authority; this is for looking.

## Marking without seeing the answer

- Variants, their play modes and the table appear only once the clip has a saved review.
- A sample's mark is prefilled from the **cut's** edges, not Whisper's word times. Those
  times feed the profiles, and accepting them would favour whatever trusts them; the cut's
  edges are visibly too wide, so they get moved.
- A prefilled edge is still not evidence until moved or accepted (09).

Clips and marks are private: under the data root, never in the repository. Do not run two
builds on one flags folder at once: an older one skips samples and rewrites `manifest.json`
without them (the records survive).

## Not in this

Fetching when YouTube asks for a sign-in it was not given; running the evaluator from the
page; changes to Domain, Transcription or Pipeline.

## Independent review (2026-12-30)

Verdict "build with changes"; twelve findings, all taken. It caught, in the first draft:
clips planned from the cut's start (unmarkable swears near a share's end), variants compared
with the player's own cuts, flags and samples pooled, the answer shown while marking, groups
without a limit, repeats returning nothing, and heartbeats at 0 disturbing a real viewing.
It could not check X07, which was not committed.

The code had its own review: merge after fixes, eleven findings, ten acted on (the eleventh,
the missing STATUS row, was already under way). The worst: Stop then Add let the session expire.

Mockup: [mockups/10-real-clips.html](mockups/10-real-clips.html), drawn after a save.
