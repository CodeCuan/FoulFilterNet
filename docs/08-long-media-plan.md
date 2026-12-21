# 08 — Long media (L01–L03)

## Why

On 2026-12-21 a 7 h 5 min YouTube video (`1FnyNfSdzEE`), opened at 27:38,
showed nothing for "a minute or two". There were two causes.

1. **yt-dlp on the host was 2026.08.19** and failed this video's n-challenge
   with "The page needs to be reloaded". Updating it to 2026.12.12 fixed that.
   The container already had 2026.12.12. No code is needed.
2. **A viewer who starts past the head waits for the whole file** (W17). The
   head only covers the first `Watch:HeadSeconds` (120 s). Past it, nothing is
   heard until the whole analysis WAV has been written.

Measured on this machine, same video, signed in:

| Step | Time |
|---|---|
| yt-dlp download, `bestaudio` (format 251, opus, 400,643,460 bytes) | 29 s |
| `PadStartAsync` conversion of all 25,513 s to the 16 kHz WAV (816 MB) | 68 s (~9.6 s per hour of audio) |
| First window at 27:38 heard | after ~97 s plus that window's inference |

The file job path has two more problems with long media, which nothing has hit
yet but which grow with length:

- **No resume.** `MediaPipeline` saves a transcript only once the whole file is
  done. On a long file, with the Priority Word Pass costing about 4×
  transcription time, a cancel, crash or reboot at 90% loses all of it. Its
  progress also jumps from 5% to 40% with nothing in between, so it looks hung.
- **The filtergraph goes on the command line.** `MediaEditor` passes it as one
  `-filter_complex` argument, and Windows refuses a command line over 32,767
  characters. Mute costs about 55 characters a Hit, so about 590 Hits is the
  limit; bleep is about 135, so about 240. The mute graph also has one
  `volume` filter per Hit, and each one runs over the whole file.

## What was measured before choosing L01's design

Every candidate render below was compared sample for sample against the whole
`PadStartAsync` WAV (scratch scripts, not checked in).

| Render of the span at the playhead | Time | Samples |
|---|---|---|
| Output seek: whole command plus `-ss 1630 -t 60` after `-i` | 3.6 s | identical, but **112 samples early**: an output `-ss` snaps to a packet |
| Output trim: `adelay=0\|0,aresample=16000,aformat=sample_fmts=s16:channel_layouts=mono,atrim=start_sample=…:end_sample=…` | 3.8 s | **identical, at the right place** |
| Input seek: `-ss <t−30>` before `-i`, then the same `atrim` | 0.29 s | identical, but **128 samples (8 ms) late**, the same at 1,630 s, 10,000 s, 20,000 s and 25,000 s |

The input seek is fastest, but its shift depends on the codec (here, opus
decoder delay). It would break W17's rule that a window heard early uses
exactly the samples the whole file gives. **The user chose exactness:** read
the one whole conversion as it is written.

## L01 — Hear the playhead from the analysis WAV as it is written

A Watch Session stops waiting for the whole WAV. While `PadStartAsync` is still
writing it, every window that is both:

- **fully written**: its last sample is on disk, judged by the bytes the
  file holds past the data chunk's start, not by the header (FFmpeg fills the
  RIFF sizes in only on close), and
- **fixed**: `TranscriptionWindows.FixedPrefixCount(written seconds)` covers
  it, so no later sample can move it

can be heard, scheduled against the playhead exactly as it is once the file is
whole. This generalises the head: the head was one fixed prefix, taken once.
Now the fixed prefix grows as the conversion goes. The provisional plan from
yt-dlp's duration, and the swap to the real plan when the WAV is complete
(`WatchProgress.WithPlan`), work as they do for the head today.

Requirements:

- **Exact samples.** A window read from the growing WAV must be byte-identical
  to the same window read from the finished one. Include a test that proves it
  on real FFmpeg output; a generated tone of a few minutes is enough.
- **Windows file sharing.** Check that FFmpeg's output file can be opened for
  reading while it is being written (`FileShare.ReadWrite`). If it can't,
  stop and report rather than working around it.
- **The head.** If the growing WAV makes the separate head conversion
  redundant, remove it and its `HeadSeconds` path, or keep it, whichever the
  measurements support. Record which, and why, in `STATUS.md`.
- **Engine contract.** `IWhisperEngine.OpenAsync` reads a finished WAV. An
  additive way to open a WAV that is still growing, with a written-so-far
  length, is approved for this task. Record it under the ledger row as a
  contract change.
- **Cancellation and cleanup** behave as they do today: the conversion is
  cancelled, and the WAV and scratch directory are deleted, on every outcome.
- **Measure** the same 7 h video from cold, opened at 27:38: time from
  `POST /watch` to the playhead window's Hits. Record before and after in the
  row. (The downloaded audio is at the session scratch path the brief gives,
  for an offline timing through `DevFileAudioSource`.)

Out of scope: streaming the yt-dlp download into the conversion. That would
cut most of the remaining 29 s, but it is a separate task once L01's numbers
are in.

## L02 — A long file job resumes and reports per window

- **Per-window results are saved as each one finishes**, next to the
  transcript cache in `TranscriptStore`'s directory. They are keyed by the
  content hash, `Transcript.CurrentVersion`, the window plan and anything else
  that changes what a window hears (model, Priority Word Pass on or off and its
  tuning, Rescan offset). A rerun of the same file resumes from the first
  missing window. The saved windows are deleted once the whole transcript has
  been saved. Writes are atomic, like the transcript's own `.writing` rename.
- **Progress per window.** The transcribing stage reports after every window,
  between 5% and 40%, with "window i of n" and an estimate of time left from
  the average window time so far. The Web UI and CLI show it through the
  existing `JobProgress` events.
- **Score.** Detection does not change, so the crosstalk and original
  evaluations must give the same scores as `AGENTS.md` records. Run both.
- **Test** that a transcription cancelled mid-file resumes, hears only the
  missing windows, and gives a transcript equal to an uninterrupted run.

## L03 — The filtergraph as a script, and one mute filter

- **`MediaEditor` writes the graph to a file** in the job's temporary
  directory and passes `-filter_complex_script <path>` (or whichever spelling
  the FFmpeg on this machine and in the container accepts without a
  deprecation warning; check both). It deletes the file on every outcome.
- **Mute becomes one filter:**
  `volume='if(between(t,a,b)+between(t,c,d)+…,0,1)':eval=frame`, built with the
  same `Times.ToRepr` timestamps. **The user said yes on 2026-12-21.** It
  breaks the character-for-character Python parity for mute only; bleep and
  remove keep their Python graphs. So update the parity tests, and replace them
  with a test that renders a real file and checks that exactly the Hit spans
  are silent, to the sample, and that nothing outside them has changed.
  (Done in L03, with one correction found on the way: FFmpeg mutes whole
  decoded frames, both graphs alike, so "exactly the Hit spans" is exactly the
  frames that start inside a Hit. See L03's row in STATUS.md.)
  - Check that `eval=frame` mutes the same samples as the per-Hit chain did.
    The old graph's `enable` is evaluated per frame too, so compare the two
    renders.
- **Regression test:** 2,000 Hits, in all three methods, on a short generated
  file. The render must succeed.
- **Measure** a censor render of a long file (the 7 h audio, mute, a few
  hundred synthetic Hits) before and after, and record both.
