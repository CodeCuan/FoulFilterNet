# STATUS — Port Progress

**Single source of truth for where the port is.** Every agent updates this file
as part of the task it completes, in the same commit as the work. If you are
resuming this project cold, read this file first and trust it over memory.

Last updated: 2026-12-22

---

## Current state

| | |
|---|---|
| Phase | **All 34 tasks merged** — runs natively; the container was dropped. Web video (W00–W23): W00–W15 and W17–W23 merged (W19 changed only the Claude skill, which lives outside the repo; W21's live check with a signed-in profile is still to run), W16 ⚠️ (its stock-Chrome checklist still needs a person). Crosstalk (X01–X05): X01–X04 are on `main`; **X05 (the pass's tuning as configuration) is merged too**. See below |
| Branch | `main` |
| Solution | `FoulFilterNet.slnx`, 11 production + 11 test projects, builds clean (plus the `extension/` Node tests) |
| Tests | **4191 passing, 43 skipped** (4 opt-in live-LLM + 28 opt-in GPU + 11 opt-in web) on `main` after W23 — 4094 after W22, 4044 after L04, 4040 after L03, 3992 after L02, 3893 after L01, 3844 after W21, 3701 after X05, 3629 after X04; all 28 GPU tests pass with `RUN_GPU_TESTS=1` (point `FOULFILTER_MODEL_DIR` at the weights when running from a worktree). Extension: 2843 passing after D09 (2640 after D08; 2602 after D07; 2576 after W21; 2344 before D04's Doorman, 2224 before D01's toggle) |

## Conventions for agents

- **One task, one commit, one branch.** Branch name `task/T<nn>-<slug>`, e.g.
  `task/T03-tokenizer`. Branch from the latest `main`.
- **TDD.** The first commit-worthy artifact is a failing test. Do not write
  production code ahead of a test that demands it.
- **Test style.** SUT constructed in the test class constructor along with the
  asserts every fact in that class shares; each `[Fact]` then asserts one thing.
  See [00-porting-plan.md](00-porting-plan.md#test-style).
- **Do not edit shared files.** `FoulFilterNet.slnx`, `Directory.Build.props`
  and `Directory.Packages.props` are owned by T01 and pre-populated. If you need
  a package that is not declared, say so in your report — do not add it
  yourself, or six branches will conflict on the same file.
- **Do not change interfaces.** Contracts are frozen at the end of Wave 0. If
  one is wrong, report it; a contract change is its own task.
- **Update this file in your task's commit** — fill in your row, note anything
  the next person needs to know.
- **Never push to `upstream`** (its push URL is deliberately disabled). Push to
  `origin`.

## Execution policy: one subagent at a time

**Each remaining task goes to its own subagent, and only one runs at a time.**

The two constraints behind this pull in different directions and this is what
satisfies both. Concurrent agents exhausted the session token budget twice
(2026-09-16), so fanning out is off. But driving every task from the main
session burns its context on build output and test logs, which is both
expensive and self-limiting. A subagent per task keeps that noise out of the
integrator's context while still only ever running one at a time.

The integrator's job is therefore: brief one agent, verify what it returns,
merge, update this ledger, brief the next.

Consequences for whoever picks this up:

- One task, one agent, one commit, one merge - then the next.
- Keep committing per task. That discipline is what made the interruptions cost
  one task instead of seven.
- The dependency graph in
  [03-parallelisation-review.md](03-parallelisation-review.md) still decides
  *order*; it no longer decides *batching*.

## Task ledger

Status: `—` not started · `WIP` in progress · `✅` merged to main · `⚠️` blocked

| Task | Description | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| T01 | Solution skeleton + all 16 projects | ✅ | `main` | `a03fdd8` | Owns shared files; scaffolds everything |
| T02 | Domain artifacts **+ hoisted contracts** | ✅ | `main` | `3e17d99` | Interfaces FROZEN - see Contracts below |
| T03 | Tokenizer + Bad Words List | ✅ | `task/T03-tokenizer` | `42a51b8` | `Tokenizer`, `BadWordsList` |
| T04 | Phrase matching | ✅ | `task/T04-phrase-matching` | `eedacee` | `PhraseMatcher` |
| T05 | Hit padding + merging | ✅ | `task/T05-hit-merging` | `5c3f4fc` | `HitMerger`, `HitPadding` |
| T06 | Smart Cut index mapping | ✅ | `task/T06-smartcut-mapping` | `6299a12` | `SmartCutMapper`; T16 depends on this |
| T07 | Filtergraph builders | ✅ | `task/T07-filtergraphs` | `136165d` | `FilterGraph`; float formatting verified against the Python strings |
| T08 | FFmpeg process adapter | ✅ | `task/T08-ffmpeg-runner` | `d29fa68` | `FFmpegRunner`, `FFmpegProcess` |
| T09 | Media probing (FFprobe) | ✅ | `task/T09-media-probing` | `d72fa0e` | `FFprobeMediaProber` |
| T10 | Audio preparation | ✅ | `task/T10-audio-prep` | `fe52974` | `FFmpegAudioPreparer`; T13 depends on this |
| T11 | Media editor | ✅ | `task/T11-media-editor` | `c8abea0` | `MediaEditor`; branched from T10 |
| T12 | ASR contracts + rescan shifting | ✅ | `task/T12-transcription-contracts` | `a089442` | `ModelNames`, `TranscriptionOptions`, `RescanPass` |
| T13 | Whisper.net transcriber (CUDA) | ✅ | `task/T13-whisper-transcriber` | `47230c2` | `WhisperTranscriber`, `WhisperNetEngine`, `WhisperWords`; DTW boundaries measured (ADR-0006); `PendingTranscriber` deleted; see output below |
| T14 | Aligner seam | ✅ | `task/T14-aligner-seam` | `ffe8d32` | `PassThroughAligner`; branched from T12 |
| T15 | Smart Cut prompt | ✅ | `task/T15-smartcut-prompt` | `b9ef3fa` | `SmartCutPrompt`; template ported verbatim |
| T16 | Smart Cut response parsing | ✅ | `task/T16-response-parsing` | `779024c` | `SmartCutResponseParser`, `SmartCutResponses` |
| T17 | LLM transports | ✅ | `task/T17-llm-transports` | `2f28211` | `ISmartCutTransport`, `GeminiTransport`, `OpenAiCompatibleTransport` |
| T18 | Smart Cut advisor (flag, default off) | ✅ | `task/T18-smartcut-advisor` | `f052d4f` | `LlmSmartCutAdvisor`, `NoOpSmartCutAdvisor`, `AddSmartCut`; see notes below |
| T19 | Transcript store | ✅ | `task/T19-transcript-store` | `050a56e` | `TranscriptStore`; a version mismatch is a miss (finding 4) |
| T20 | Candidate/Hit reconciliation | ✅ | `task/T20-hit-reconciliation` | `ba9a797` | `HitReconciler`; by time proximity, fixes finding 2; branched from T19 |
| T21 | Pipeline orchestrator | ✅ | `task/T21-pipeline-orchestrator` | `71e4ce5` | `MediaPipeline`; real `IMediaPipeline` registered, closes finding 1; see notes below |
| T22 | Model release policy | ✅ | `task/T22-model-release` | `ac0e442` | `ReleasePolicyTranscriber`; the pipeline releases in a `finally`, the flag is honoured by the decorator; see notes below |
| T23 | Job queue + worker | ✅ | `task/T23-job-queue` | `85e4dbb` | `JobManager`, `JobWorker`; channel + per-job CTS |
| T24 | Job event fan-out | ✅ | `task/T24-job-events` | `06261d5` | Slow subscriber cannot stall the worker |
| T25 | Upload handling | ✅ | `task/T25-uploads` | `753bd51` | `UploadFileName`, `UploadStorage`, `UploadRequestReader` |
| T26 | HTTP endpoints | ✅ | `task/T26-endpoints` | `2f6e641` | `PendingMediaPipeline` is gone; T21 registers the real pipeline |
| T27 | Server-sent events | ✅ | `task/T27-sse` | `b44b777` | `EventEndpoints`; snapshot on connect, unnamed events, ends on shutdown |
| T28 | Zip download | ✅ | `task/T28-zip-download` | `6e6985c` | Streamed, not temp-filed; entry names fix finding 3 |
| T29 | Front end + Smart Cut wiring | ✅ | `task/T29-front-end` | `74044d5` | UI ported unchanged; advisor wiring closed by T21 |
| T30 | Startup housekeeping | ✅ | `task/T30-startup-housekeeping` | `9d3388c` | `StorageHousekeeping`; first hosted service, wipes uploads+scratch only |
| T31 | CLI | ✅ | `task/T31-cli` | `4203dc7` | `FoulFilterCommandLine`, `CensorMethodResolution`, `JobRunner`; salvaged after an interruption; see output below |
| T32 | Container + configuration | ✅ | `task/T32-container-config` | `7f04e44` | `LegacyEnvironmentVariables`, `DataLocations`, `ConfigurationKeys`; native run verified; container files later dropped; see output below |
| T33 | Documentation + ASR ADR | ✅ | `task/T33-documentation` | `59aabe2` | Root `README.md` and `CONTEXT.md`, docs index; the ADR was T13's (ADR-0006); doc/code discrepancies fixed in docs, see output below |
| T34 | Evaluation harness | ✅ | `task/T34-evaluation-harness` | `1b12965` | `foulfilter-eval` (`FoulFilterNet.Evaluation`): `BoundaryScorer`, `ScoreCard`, `FixtureEvaluator`; reproduces ADR-0006 exactly on the CPU, one word 20 ms apart on CUDA; see output below |

## Web video tasks (docs/04-web-video-plan.md)

Same status key and conventions as the port ledger; branches are `task/W<nn>-<slug>`.

| Task | Description | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| W00 | Land windowed transcription | ✅ | `task/W00-windowed-transcription` | `ae10529` | `TranscriptionWindows` (28 s windows, 6 s overlap, each word/segment kept by the one window whose share holds its midpoint); `WhisperNetEngine` reads the WAV per window because DTW silently stopped at 30 s. Edge-case `Plan`/`Stitch` tests (empty, exact multiple, just over one window, share-boundary word, every instant owned once) added in the W00 ledger commit. `RUN_GPU_TESTS=1`: all 10 `LiveWhisperTranscriberTests` pass on an RTX 3080 Ti, including `HearsTheProfanityPastTheFirstThirtySeconds` |
| W01 | Spike: prove the two load-bearing assumptions *(throwaway)* | ✅ | `task/W01-spike` | `efc395a`, `eaa000c` | ADR-0007 accepted. Web Audio on YouTube works (±5 ms); ~0.7 s/window; first play 11–24 s as planned → W17 required, no `--download-sections`. Autoplay, background tab and ads untested → W16 in stock Chrome |
| W02 | ADR-0007, vocabulary and scaffolding | ✅ | `task/W02-scaffolding` | `ab27f20` | ADR-0007 was already written and accepted in W01. Vocabulary moved to CONTEXT.md (`### Web video`). `FoulFilterNet.Sources` (Domain, Media) and `FoulFilterNet.Watch` (Domain, Pipeline, Transcription, Sources) + test projects, each with a skipped `Scaffolding.cs` placeholder as in T01 - delete it with the first real test. Web does not reference them yet (W10). `extension/`: MV3 manifest with no scripts, `npm test` = `node --test "test/**/*.test.js"` with no dependencies; one smoke test. A bare `node --test test/` fails on Node 22.16 on Windows (treated as a module path), hence the glob. CI runs it on Node 22 |
| W03 | VideoRef | ✅ | `task/W03-videoref` | `698b64f` | `VideoRef` (sealed record, private ctor, get-only props so `with` cannot bypass validation): `TryCreate(provider, id, out)` for network input (never throws), `Create` for trusted code (`ArgumentException` naming `provider`/`id`), `Key` = `youtube-<id>`, `WatchUrl` = `https://www.youtube.com/watch?v=<id>`, `TryParseKey`/`ParseKey`, `ToString()` = `Key`, consts `YouTubeProvider`, `YouTubeIdLength`. Provider matched `OrdinalIgnoreCase` and stored lower case, but **not trimmed**; ID is exactly 11 of ASCII `[A-Za-z0-9_-]`, case-sensitive. Key parsing is strict: canonical lower-case provider only, split at the first dash (`youtube--abcdefghij` is id `-abcdefghij`), so every parsed key round-trips byte-for-byte. **W08: an ID can start with `-`; pass `WatchUrl`, never `Id`, to yt-dlp.** 170 tests; Sources.Tests placeholder deleted |
| W04 | Coverage | ✅ | `task/W04-coverage` | `92c55de` | `Coverage` (sealed, immutable) + `CoverageInterval(From, To)` record struct (closed, `Length`). `Coverage.From(plan, duration, finished, guard = DefaultGuardSeconds)` and `Coverage.ForDuration(duration, finished, guard)` (plans with `TranscriptionWindows.Plan`); `Intervals`, `DurationSeconds`, `IsComplete` (every window finished → exactly `[0, d]`, even for d = 0), `IsEmpty`, static `Empty`, `Contains(from, to)` (inside one closed interval), `CoveredAheadOf(position)`. Runs merge by window **index**, not time, so no float tolerance; `From` checks the plan tiles exactly (first KeepFrom ≤ 0, last KeepTo ≥ d, `KeepFrom[i] == KeepTo[i-1]`) and throws `ArgumentException` otherwise. Guard applied at an edge next to an unfinished window unless clamping put that edge at 0 or d; runs left with no length (≤ 2 guards) are dropped. Throws `ArgumentOutOfRangeException` for indices outside the plan and negative/NaN/infinite duration or guard; `ArgumentException` for NaN positions or `to < from`. Duplicate indices ignored. Intervals are a linear scan (≈ 150 windows for an hour). 125 tests; Watch.Tests placeholder deleted |
| W05 | Window scheduler | ✅ | `task/W05-window-scheduler` | `d22c825` | Static `WindowScheduler.Next(plan, finished, playheadSeconds)` → `int?` (null when all done) and `Order(...)` → `IReadOnlyList<int>` (the whole remaining order; both come from one private iterator, so `Next == Order[0]`). Rule: start at the window whose **share** holds the playhead (`KeepFrom <= p < KeepTo`, so a boundary goes to the later window, an overlap by share not audio range), take unfinished windows upwards to the end, then wrap **backwards from the playhead, nearest first** (not lowest index: short rewinds are the likeliest backward seek, and this grows the run the playhead is in; a jump to 0 moves the playhead anyway, so costs one window). Deviation from the plan text ("share starts at or after the playhead"): the holding window comes first. Playhead clamped to the plan (negative/-inf → first, past the end/+inf → last); **NaN throws** `ArgumentException` (`playheadSeconds`), like Coverage. Plan checked: non-empty, each share has length and starts exactly where the previous ends (`ArgumentException`); finished indices outside the plan → `ArgumentOutOfRangeException` (`finished`), repeats ignored, set read once. No in-flight notion: **W09 must add the in-flight window to `finished` (or skip it) before calling `Next`**, and call it after each window with the latest playhead. 113 tests incl. a 1000-state seeded property check |
| W06 | Partial Hit snapshot | ✅ | `task/W06-partial-hit-snapshot` | `433f35b` | `WatchProgress` (sealed, immutable accumulator): `Start(duration, badWords)` / `Start(plan, duration, badWords)` (plan checked via `Coverage.From`), `With(index, TranscriptionResult heard)` (heard on the **window-local** timeline, as the engine returns it), `WithBadWords(list)`, `IsFinished(i)`, `Plan`, `DurationSeconds`, `BadWords`, `Revision` (long), `FinishedWindows` (ascending), `Coverage`, and `Snapshot` (lazy, built once per instance). `HitSnapshot` record: `Revision`, `Coverage`, `Hits`, `Transcript` (`TranscriptionResult`, stitched, file timeline), `FinishedWindowCount`, `TotalWindows`, `IsComplete`. **Revision is owned by the accumulator**: 0 at start, +1 per `With`, +1 per `WithBadWords` that changes the phrases (same phrases → same instance, no bump), so the Bad Words List is modelled and a reread list only counts if it changed. **A second result for a finished window throws `InvalidOperationException`** (finished shares are final; the viewer may have heard them). Rules reused, not copied: `PhraseMatcher.FindCandidates` → `HitReconciler` → `HitMerger`, both on `HitPadding.Default`; **no Pipeline change was needed** (MediaPipeline's private `Reconcile` only adds logging). **Deviation/finding**: the rules run **per run of consecutive finished windows** and the runs' Hits are merged together - stitching windows 0 and 2 without 1 would let a phrase match across the unheard gap. `WordIndex` is shifted to index the whole snapshot transcript. Complete → one run → exactly the batch result; any completion order gives the same snapshot. Cross-share phrase falls out naturally for Words; but a *Segment* kept by window A that contains a word of window B's share gives a segment-estimate (fallback) Hit as soon as A is done, replaced by the Words' Hit once B is done (over-censors briefly; tested). **All** Hits are sent, not only those inside Coverage (the gate guards uncovered audio). No aligner, Smart Cut or Rescan. **W09**: keep one `WatchProgress` per session, swap in `With(...)` after each window, serve `Snapshot`; `FinishedWindows` feeds `WindowScheduler.Next`; `Snapshot.Transcript` is the Transcript to save when `IsComplete`. 108 tests |
| W07 | Windowed engine contract and priority lane | ✅ | `task/W07-windowed-engine-lane` | `019778c` | `IWhisperEngine` is now `OpenAsync(wavPath, InferencePriority priority = Normal, ct)` → `IAnalysisAudio` (`DurationSeconds`, `Windows`, `TranscribeWindowAsync(index, ct)` → result on the **window-local** timeline; `IAsyncDisposable`) plus `ReleaseAsync`. **Priority is chosen at open, not per call** (it belongs to who is listening): W09 opens at `High`, batch at `Normal`. `TranscribeWavAsync` survives as the extension `WhisperEngineExtensions.TranscribeWavAsync` (open at Normal, windows 0..n-1, `Stitch`, audio closed before return/throw so the WAV can be deleted); `WhisperTranscriber` calls it, no other caller or composition root changed. New public pieces: `InferencePriority`, `InferenceLane` (`EnterAsync(priority, ct)` → `Lease : IDisposable`; High waiters before Normal, FIFO within; a waiter cancelled while queued leaves at once with OCE and is never admitted; a holder's lease stays good until disposed; double dispose is a no-op; `IsHeld`, `Waiting`), `AnalysisWav` (the old inline WAV code moved out unchanged: `WaveParser` header, frames = header data size / frame bytes, rounding, channel averaging, short reads; positionless `RandomAccess` reads so windows read concurrently; file held open `FileShare.Read` until disposed), `IWindowListener` + `WindowedAudio` (lane per window at the audio's priority, samples read outside the lane, one listener built lazily on the first window and reused, disposal waits for a window in flight). `WhisperNetEngine` owns one lane (it is a singleton everywhere, so Jobs and Watch Sessions share it); model load happens in `OpenAsync`, outside the lane. **whisper.cpp**: each Whisper.net processor has its own state and a per-processor semaphore, so concurrent `ProcessAsync` on different processors of one factory is allowed, but the lane makes inference strictly one at a time anyway; on cancellation mid-window the processor is `DisposeAsync`ed (which waits for the native abort) **before** the lane is released, and the next window builds a fresh one. **Deviation/addition**: `ReleaseAsync` with audio still open is **deferred** until the last audio closes (disposing the factory under a live processor would crash) - W09's session holds the model even if a Job with `UnloadAfterJob` ends. Each open audio that has transcribed holds one whisper state in VRAM. Log change: the per-transcription "Transcribed N segment(s)…" line became "Opened … s of analysis audio in N window(s) at P priority". Tests: 47 lane (incl. a 400-request seeded stress), 34 `AnalysisWav`, 43 `WindowedAudio`, 24 batch path, transcriber and engine tests rewritten/extended. `RUN_GPU_TESTS=1`: all 13 Transcription live tests pass (incl. `HearsTheProfanityPastTheFirstThirtySeconds` and 3 new: windows heard backwards stitch to exactly the batch words, a High watch and a Normal job run concurrently with identical words, a release while open is deferred), and all 10 Evaluation `TheRealPipelineAgainstTheFixtures` facts pass (batch output unchanged) |
| W08 | yt-dlp audio source | ✅ | `task/W08-ytdlp-audio-source` | `0f3c301` | **Contract collapsed per ADR-0007**: `IWebAudioSource.FetchAudioAsync(VideoRef, directory, ct)` → `WebAudio(Video, Title, DurationSeconds?, AudioPath, Extension, FormatId?, Codec?, JsRuntimeMissing)` in **one** yt-dlp call, plus `CheckAvailabilityAsync(ct)` → `WebVideoAvailability(YtDlpVersion?, DenoVersion?)` (`YtDlpFound`, `JsRuntimeFound`, `IsAvailable`, `Problem`) for W10's `/config`; it only runs `--version` checks (20 s timeout each → counts as missing; the caller's cancellation propagates). Impl `YtDlpAudioSource(IProcessRunner, SourcesOptions[, probeTimeout])`; `SourcesOptions` (`SectionName = "Sources"`, `YtDlpPath = "yt-dlp"`, `DenoPath` null → yt-dlp's own PATH search, else passed as `--js-runtimes deno:<path>` and probed there), not wired into Web. Args (`YtDlpArguments.ForFetch`): `--ignore-config --no-playlist [--js-runtimes deno:P] --format bestaudio --match-filters !is_live --no-progress --no-simulate --color never --paths <dir> --output audio.%(ext)s --print "pre_process:FFN-INFO %(.{id,title,duration,live_status})j" --print "after_move:FFN-FILE %(.{filepath,ext,format_id,acodec})j" -- <WatchUrl>`. Verified on the real binary: `--` ends options (`yt-dlp -- --version` → "not a valid URL"); `pre_process` prints **before** the match filter, so a skipped live stream exits 0 with an info line and no file line (→ Unsupported); `j` output is ASCII-escaped, plain `--print` gave mojibake through the Windows code page; the dir goes in `--paths` because `--output` is a template. **Failures are one `WebAudioException`** with `Kind` (`WebAudioFailure`: Failed, NotInstalled, JsRuntimeMissing, Unavailable, SignInRequired, Unsupported, Network), `Reason` (yt-dlp's ERROR line minus `ERROR: [youtube] <id>:`), `ExitCode`, `StandardError`, `Video`, `IsUnsupported`; **cancellation is a plain OCE**. Mapping is by phrase on the ERROR lines (warnings only if no ERROR line) in `YtDlpDiagnostics`, order Unavailable → Unsupported → SignInRequired → Network → Failed; a Failed run that also warned "No supported JavaScript runtime" becomes JsRuntimeMissing; a *successful* run with that warning succeeds with `JsRuntimeMissing = true`. Exit 0 is trusted only with both lines, the file directly inside the dir, and on disk. Every failure and cancellation deletes `audio.*` in the directory (retrying locks), and earlier `audio.*` is deleted before starting; other files are never touched. Fixtures in `YtDlpSamples` are real captures (success, Unicode, live-skipped, no-Deno warning, nonexistent, gone live recording, upcoming, age-restricted, connection refused, DNS failure, no format, usage error, truncated id); private/bot-check/removed/geo/members/premiere/mid-download timeout are hand-written in yt-dlp's format (none reproducible on demand). **Media change**: new `IProcessRunner`/`ProcessRunner`/`ProcessResult`/`ProcessNotStartedException` (never judges exit codes; kills the tree on cancel and waits ≤ 5 s for it to die); `FFmpegRunner` now sits on it (new ctor `(FFmpegOptions, IProcessRunner)`), messages and existing tests unchanged. `RUN_WEB_TESTS=1` (with `FOULFILTER_YTDLP`/`FOULFILTER_DENO` when not on PATH): all 11 live facts pass against YouTube (19 s "Me at the zoo": title, duration 19, one `audio.webm`, no runtime warning; `aaaaaaaaaaa` → Unavailable; the 60-min W01 video cancelled at 5 s leaves the dir empty). **W09**: give each session its own directory; `DurationSeconds` is informational, plan from the WAV; map `IsUnsupported` → Unsupported, else Failed with `Reason`. 386 new tests |
| W09 | Watch Session and manager | ✅ | `task/W09-watch-session` | `f76ade4` | `WatchSession(VideoRef, WatchSessionServices)` (`Start`, `Cancel`, `RecordHeartbeat(pos)`, `Snapshot()`, `IsExpired(now, options)`, `State`, `PlayheadSeconds`, `LastHeartbeatAt`, `EndedAt`, `Completion` - never faults). `WatchState`: Queued → Fetching → Preparing → Transcribing → Complete, or Failed / Unsupported / **Cancelled** (added: cancel and idle expiry end there; `IsTerminal()`, `IsFailure()`). **Deviation**: the plan's Resolving + Downloading are one `Fetching`, since W08 made it one yt-dlp call. Cache hit: Queued → Complete via new `WatchProgress.FromTranscript(transcript, badWords)` (one window with an unbounded share, revision 1, 1 of 1 windows, so the SAME rules and `WithBadWords` apply; duration = last Segment/Word end, since a Transcript records no length). The store matches digests ignoring case but YouTube IDs are case-sensitive, so a cached `FileHash` must equal `VideoRef.Key` ordinally or it is a miss. Run: cache lookup → `FetchAudioAsync` into `<scratch>/<key>-<guid>` → `PadStartAsync(path, 0)` → `OpenAsync(wav, High)` → `WindowScheduler.Next(plan, finished, latest playhead)` one window at a time (so nothing is in flight when the next is chosen; no window is ever redone) → save the stitched Transcript once under `youtube-<id>` (base name = title, else key; a failed save is logged, not fatal) → Complete. Audio disposed, WAV and scratch dir deleted on every outcome. `WebAudioException`: `IsUnsupported` → Unsupported, else Failed, with `Reason` (fallback `Message`, cut to 500 chars) and its `Kind` as `FailureKind`; any other exception → Failed with its message. `WatchSnapshot` (immutable record): `Video`, `Key`, `State`, `Reason`, `FailureKind`, `Title`, `DurationSeconds` (yt-dlp's while preparing, then the WAV's), `Analysis` (`HitSnapshot` or null before the plan), `Revision`, `Coverage`, `WindowsDone`/`WindowsTotal`, `Progress` (0–1, 1 when Complete), `RealtimeFactor` (share seconds / window wall time over the last 3 windows, including GPU queueing), `IsKeepingUp` (false only while Transcribing with factor < 1), `FromCache`. **Bad Words List**: `IBadWordsSource.GetCurrent()` is asked on every `Snapshot()`; a change → `WithBadWords` (new revision, no re-transcription), complete and cached sessions included; an unreadable list mid-session keeps the one in use (at start it fails the session). `FileBadWordsSource(path)` re-reads only when last-write time or length changes, and keeps the last good list over a bad edit. `WatchSessionManager` (`Heartbeat(video, pos)` → snapshot, creating/starting under one lock so racing heartbeats share one session and one fetch; `Find` (no side effects); `Cancel` (drops); `SweepExpired()`; `Count`; `Dispose`/`DisposeAsync` cancel all, async waits for cleanup). Expiry, applied by heartbeats and `Find` as well as sweeps: working with no heartbeat for `IdleTimeout` (2 min, cancels); Complete `CompletedRetention` (30 min) after the later of completion and last heartbeat; Failed/Unsupported `FailedRetention` (1 min) after ending, **not** extended by heartbeats, then the next heartbeat makes a new session (the retry, revision starts again). Position must be finite and ≥ 0 (`ArgumentOutOfRangeException` → W10's 400). `WatchOptions` (`Watch` section: the three spans, `SweepInterval` 15 s, `ScratchDirectory` = `<data>/scratch/watch`, `TranscriptDirectory`, `BadWordsPath` from `DataLocations`; `Validate()`). `WatchSessionSweeper` (`BackgroundService`, `PeriodicTimer` on the injected `TimeProvider`; note .NET 10 runs `ExecuteAsync` on the thread pool, so its timer can start after `StartAsync` returns). `AddWatch(configuration)` / `AddWatch(Action<WatchOptions>)` / `AddWatch()`: TryAdd `TimeProvider.System`, `FileBadWordsSource`, the manager (store from the host's `TranscriptStoreFactory` if registered, else `TranscriptStore`), the sweeper once. **Packages**: `Microsoft.Extensions.TimeProvider.Testing` 10.10.0 added to `Directory.Packages.props` (tests); Watch now references Hosting.Abstractions, Logging.Abstractions and Options.ConfigurationExtensions. **W10**: register `IWebAudioSource` (`YtDlpAudioSource` + `SourcesOptions`), point `WatchOptions` paths at `StorageOptions` (same transcript dir and Bad Words file as Jobs), keep the one `IWhisperEngine` singleton, call `AddWatch`; serialise `WatchSnapshot` (enum states lower-case snake, `Analysis.Hits`/`Coverage.Intervals`; the stitched `Transcript` is probably too big to send each second). Sessions for different videos run concurrently and take turns on the lane. 411 new tests (fakes only, `FakeTimeProvider`), 6 consecutive green runs |
| W10 | Watch endpoints and host hardening | ✅ | `task/W10-watch-endpoints` | `a59192d` | **HTTP contract** (snake_case; errors are `{"detail": "..."}` like the batch API): `POST /watch` body `{"provider":"youtube","video_id":"<11>","position":<seconds>}` → 200 `WatchView` (starts the session if none, records heartbeat + playhead); `GET /watch/{provider}/{id}` → 200 view or 404, **no side effects** (does not start or heartbeat); `DELETE /watch/{provider}/{id}` → 204 / 404. Refusals: non-JSON content type (or none) → **415**; malformed JSON, `null`, non-object, wrong types → 400; provider/id not accepted by `VideoRef.TryCreate` → 400 (same on GET/DELETE routes; provider any case, id case-sensitive, **leading `-` valid**); `position` **required** (decided: a missing playhead is a client bug, not 0), finite and ≥ 0 (`1e400` reads as infinity → 400; `"NaN"` → 400; numeric strings like `"12.5"` are accepted by the Web JSON defaults). Manager disposed (shutdown) → 503. `WatchView` fields, in order: `key`, `provider`, `video_id`, `session`, `state` (queued/fetching/preparing/transcribing/complete/failed/unsupported/cancelled via `WireNames.Of(WatchState)`), `reason`, `failure_kind` (failed/not_installed/js_runtime_missing/unavailable/sign_in_required/unsupported/network, only for fetch failures), `title`, `duration`, `revision`, `unchanged`, `coverage` (`[[from,to],...]`), `hits` (`[{start,end,phrase}]`, all Hits incl. outside coverage), `windows_done`, `windows_total`, `progress` (0–1), `realtime_factor` (null until measured), `keeping_up`, `from_cache`. No transcript. Nulls are written, not omitted. **Cheap polling**: `?since=<revision>&session=<session>` on POST and GET: when **both** equal the session's current ones → `unchanged: true`, `hits: null`, every other field still current (state/progress move between revisions). Equality, not ≥; `since` without `session` is ignored (full answer); `since` must be plain digits fitting a long, else 400. **Watch change (added)**: revisions restart in a replacement session (retry after failure, cancel, idle expiry), so a bare revision is ambiguous; `WatchSession.Id` (GUID "N") and `WatchSnapshot.SessionId` (init-only, `""` for hand-built snapshots) were added. `/config` gains `web_video: {available, yt_dlp_version, deno_version, problem}`, appended after the four existing fields (unchanged). `WebVideoAvailabilityCache` (singleton + hosted service): probe started at host start, shared by concurrent callers, runs on its own shutdown token (a caller hanging up does not cancel it; host stop kills it), kept 5 min when available and 30 s when not (age from completion), a throwing probe reads as unavailable. Composition: `IProcessRunner`→`ProcessRunner`, `SourcesOptions` from `Sources`, `IWebAudioSource`→`YtDlpAudioSource`, `AddWatch(configuration)` for the timings; `WatchOptions` paths are **PostConfigured from `StorageOptions`** (scratch = `<data>/scratch/watch`, same transcript dir and Bad Words file as Jobs; a `Watch:ScratchDirectory` setting is overridden deliberately); `StorageHousekeeping` already empties `scratch/` recursively, so no change. The one `IWhisperEngine` singleton is shared. appsettings: `Sources` (`YtDlpPath`, `DenoPath`) and `Watch` (4 timings) sections. **Hardening**: `AllowedHosts` = `localhost;127.0.0.1;[::1]` (HostFiltering ignores ports when the entry has none; IPv6 needs the brackets): foreign hosts, `localhost.evil.example`, LAN IPs and `0.0.0.0` → 400 on every endpoint; `localhost[:port]`, `127.0.0.1[:port]`, `[::1][:port]` → 200 (tests; mutation with `*` makes 12 fail). **Consequence**: the service is no longer reachable by a LAN address even if bound to one. No CORS policy exists or was added (tests: no `Access-Control-Allow-Origin` on a read or a preflight). Existing UI (`/`, `/static/*`, `/config`, `/jobs`) verified on localhost:8000. Tests: stubbed yt-dlp/FFmpeg/GPU in `FoulFilterApplication` (so no Web test starts a process, except `RealPipelineApplication`, whose host start runs `yt-dlp --version`/`deno --version` via the warm-up probe; no network). `Microsoft.Extensions.TimeProvider.Testing` referenced by Web.Tests (already in Directory.Packages.props). 285 new tests (278 Web, 7 Watch); Web tests 5 consecutive green runs. **Smoke test (real, RTX 3080 Ti, large-v3-turbo, data dir in scratchpad, test list incl. "long")**: `jNQXAC9IVRw` (19 s, cold model): fetching 1 s → preparing at 4 s → first coverage and complete at 15 s (≈10 s cold model load), 2 hits ("long" ×2), realtime factor 21. `YwARwww5aFo` (649 s, warm model): preparing at 6 s, transcribing at 7 s, **first coverage `[0,24]` at 8 s**, complete (30/30 windows) at 29 s, 2 hits, factor 25. Then DELETE → 204, GET → 404, re-POST → cache hit, complete at once, `from_cache: true`, revision 1, `since`+`session` → `unchanged: true`, `hits: null`; text/plain → 415; `--exec=cal` → 400; foreign Host → 400; `[::1]` → 200. **For W11–W15**: send `Content-Type: application/json`; keep `session` and `revision` from each answer and send both back; on `unchanged` keep the previous hits; treat a changed `session` as a fresh start (drop old hits); `state` complete means fully covered - **a cached session's coverage ends at the last word heard (646.3 s of a 649.2 s video) and `title` is null**, so the gate must treat `complete` as covered to the end rather than compare coverage with `video.duration`; `failure_kind` drives the advice; a failed session is kept 1 min and re-POSTs do not retry it until then; GET does not keep a session alive, only POST does (idle timeout 2 min). |
| W11 | Extension skeleton | ✅ | `task/W11-extension-skeleton` | `e052828` | Plain ES modules, no deps. **Layout** (see extension/README.md): pure `src/settings.js` (`DEFAULT_SETTINGS` {serverUrl `http://localhost:8000`, enabled, censorMethod silence/bleep, failPolicy `closed` only, offsetMs 0}; `validateSettings`/`normaliseSettings`/`mergeSettings`, `normaliseServerUrl`, `originPattern`, `needsOptionalPermission`, `createSettingsStore({area, onChanged})` → `load` (never rejects; bad values fall back per field), `save(patch)` (writes only when valid), `subscribe`; one storage key `settings` in `chrome.storage.sync`). **Decided**: any http(s) URL accepted, trimmed, trailing slashes dropped, no credentials/query/fragment; a host other than localhost/127.0.0.1/[::1] is a *warning* (the service's AllowedHosts refuses it); offset rounded and clamped to ±500 with a warning; `remove` → silence with a warning (ADR-0004). `src/api-client.js`: `createApiClient({serverUrl, fetch, timeoutMs=3000, setTimeout, clearTimeout})` → `heartbeat`, `get`, `cancel` (404 → `{ok:true, cancelled:false}`), `config`; results `{ok:true, view|config|cancelled}` or `{ok:false, error:{kind, status?, detail?}}`, kinds unreachable/timeout/http/bad_response/invalid_request; args checked before fetching (provider `youtube`, 11-char id, finite position ≥ 0, since a safe integer); `?since=&session=` only when both set; `parseWatchView` (camelCase, strict: unknown `state` → bad_response, unknown `failure_kind` accepted, coverage ascending/non-overlapping, `hits` null only when `unchanged`) and `parseConfig` (requires `web_video`). `src/protocol.js`: messages `ff/heartbeat`, `ff/get`, `ff/cancel`, `ff/config` (optional `serverUrl` to test an unsaved URL) with constructors, `parseMessage`, `isProtocolMessage`, `isFromExtension`, `isReply`, and `createMessenger(sendMessage)` which never rejects (**added kind `extension`**: the page could not reach the worker → W15 "reload the page"). `src/relay.js`: the stateless worker logic (settings read per message). `src/connection.js`: user sentences (`describeError`, `describeConnection`). Adapters: `src/background.js` (module SW), `options.html` + `src/options.js` (form, Save, Test connection), `src/content-loader.js`, `src/content.js` (empty). **Module-loading rule for W12–W15**: the only manifest content script is the classic `src/content-loader.js`, which `import(chrome.runtime.getURL('src/content.js'))`; `web_accessible_resources` = `src/*.js` for `https://www.youtube.com/*`; keep content modules directly in `src/`; only the SW fetches. **Custom server URL**: `optional_host_permissions` `http://*/*`, `https://*/*`, requested for the one origin by Save / Test connection (first await in the click, to keep the gesture). `action` has only a title (W15 adds the badge); no icons. Scaffold `version.js` + smoke test deleted. Tests 440 (127 settings, 177 api-client, 58 protocol, 18 relay, 24 connection, 36 manifest integrity incl. import graph and WAR coverage). Not loaded in a real Chrome in this task (adapters syntax-checked only): W16's checklist covers it |
| W12 | Page watcher | ✅ | `task/W12-page-watcher` | `2b5d7a5` | Three new content-script modules, directly in `src/` (web accessible, manifest integrity test green). **`src/video-id.js`** (pure): `videoIdFromUrl(url)` → id or null, `isVideoId(id)` (the server's rule: exactly 11 of `[A-Za-z0-9_-]`, leading `-` valid; `api-client.js` now uses it instead of its own regex), `WATCH_HOST`, `WATCH_PATH`. **Decided**: https only (http → null); host exactly `www.youtube.com` after the parser lower-cases it (no port but the default, no credentials, no trailing dot); path exactly `/watch` (`/watch/`, `/watch/<id>`, shorts, embed, live, youtu.be, m./music. → null); `v` read percent-decoded; a repeated `v` counts only if every copy is identical, **conflicting copies → null** (never guess another video's Hits); fragment ignored; non-strings → null, never throws. **`src/page-state.js`** (pure): `reducePageState(state, event)` (same object back when nothing changed, else a new frozen one), `INITIAL_PAGE_STATE`, `PHASES`, `shouldMute(s)` (= `leaving`), `isFilterable(s)` (watching && !adShowing && hasVideoElement), `createPageState({onChange, initial})` → `{state, dispatch(event) → changed}`; `onChange(state, previous, event)` only on a real change. Events: `navigate-start`, `navigate-finish {url}`, `initial {url}`, `video-element {present}`, `ad {showing}`, `pagehide`; malformed ones are ignored. State `{phase, videoId, adShowing, hasVideoElement, generation}`; `videoId` is non-null exactly when `watching`. Transitions: navigate-start → `leaving` from **every** phase (idle too: the miniplayer plays on non-watch pages), `videoId` null; navigate-finish/initial with a watch URL → `watching` (generation +1) unless already watching that id with no navigate-start in between (then nothing changes); with a non-watch URL → `idle`; pagehide → `idle`. `adShowing`/`hasVideoElement` describe the player, so they survive every phase change. **Decided: generation rises on every entry into `watching`, including a navigation back to the same id** (it went through `leaving`, which dropped the snapshot): W15 treats a changed generation as a fresh start and discards older replies. **`src/page.js`** (adapter, injected `document`/`window`/`MutationObserver`): `watchPage({document, window, onChange, MutationObserver?})` → `{state, video, stop()}`; listens for `yt-navigate-start`/`yt-navigate-finish` on the document and `pagehide`/`pageshow` on the window; reads `location.href` only at start, at navigate-finish and at a bfcache `pageshow` (added: `persisted` → `initial` again), never polls. The element (`video.html5-main-video`) and player (`#movie_player`) are looked up at start; a document `MutationObserver` (childList+subtree) runs **only while either is missing**; once found they are kept and only rechecked (`isConnected`) at navigate-finish, so a replacement is reported as `present:false` then `true` (a player that left clears the ad). Ads: a MutationObserver on the player's `class` attribute. Order at start: elements first, then `initial`, so watching begins with the element known; `onChange` can fire before `watchPage` returns. `stop()` removes all four listeners and both observers, idempotent, and ignores callbacks already queued. **`src/content.js`** starts the watcher, exports `currentPageState()` and `watcher`; `localStorage.ffDebug = '1'` (YouTube's page storage) logs each change with `console.debug`, otherwise silent. **For W13–W15**: key everything on `generation`; on `shouldMute` close the gain and drop the snapshot; act only when `isFilterable`; W14 must still wait for `loadedmetadata`/`playing` after a `watching` change (the element's source changes after navigate-start, ADR-0007); `watcher.video` can go stale between navigations, check `isConnected`. **Open (W15/W16)**: on a non-watch page the phase is `idle`, but YouTube's **miniplayer keeps playing the previous video in the same element** - unfiltered unless W15 fails closed there (e.g. mute while idle and the element is playing); and an ad's `ad-showing` class is still unverified in stock Chrome (W16). Tests 719 (+279: 85 video-id, 121 page-state, 73 page with a fake EventTarget document/window and a hand-fired MutationObserver) |
| W13 | Playback Gate | ✅ | `task/W13-playback-gate` | `6559ce1` | Four new content-script modules directly in `src/` (not wired yet: W15). **`src/coverage.js`** (pure): `normaliseCoverage` (drops non-finite/empty/reversed intervals, sorts, merges overlapping or touching within `TOUCH_TOLERANCE` 1e-6), `coveredRunEnd(cov, pos)` (end of the run containing pos, closed intervals, else null), `coveredAhead(cov, pos)` (0 when uncovered or at a run's end; **negative position counts as 0**, NaN/Infinity → 0), `contains(cov, from, to)` (one run holds the whole span; point spans allowed; reversed → false; no clamping). **`src/gate.js`** (pure): `decideGate(input)` → frozen `{action: hold/release/none, reason, heldByUs, resume}`; `gateOverlay(input, decision?)` → `{visible, title, detail, percent, showUnfiltered}` (`HIDDEN_OVERLAY` unless `hold`); `mediaAhead`, `effectiveRate`, `HOLD_SECONDS` 8, `RESUME_SECONDS` 30, `END_TOLERANCE` 0.5. Input: `{page (PageState), view (WatchView or null), error ({kind,status?,detail?} or null), unfiltered, failPolicy, position, playbackRate, duration, paused, ended, heldByUs, userPaused, playRequested, serverUrl}`. **Decided: thresholds are wall-clock**, so media seconds needed = threshold × rate (hold < 16 s / release ≥ 60 s at 2×, 4 s / 15 s at 0.5×); strict `<` to start a hold, `≥` to release, keep the current state in between (hysteresis); a non-positive/non-finite rate counts as 1. **End**: `complete` = covered to the end whatever the coverage (never compared with the duration, per W10's cached-coverage note); otherwise a covered run containing the playhead that ends within 0.5 s of the duration (the element's, else the view's; never required) counts as reaching the end. **Precedence** (first wins): leaving → none; ad → none; not filterable → none (`not-watching`); ended → none; unfiltered → release/none; error → hold `error` (fail-closed) or release/none `fail-open`; no view, or a view whose `videoId` is not the page's → hold `starting`; complete / covered to end → release/none; else coverage with hysteresis, holding with reason `failed`/`unsupported` for those states (fail-open lets go), `not-keeping-up` when `keepingUp` is false, else `preparing`. `release` vs `none`: release = drop our hold and play again if `resume` (= `!userPaused`); none = drop it without playing (ads, navigation, end), and nothing when not held. **Also decided**: a failed session's coverage still counts (a mid-way failure plays the covered stretch, holds at its end); `cancelled` holds like queued (the next POST replaces it); server-side error kinds (`unreachable`, `timeout`, `http`, `bad_response`, `extension`) are ignored once the view is `complete` (all Hits known), but kind **`audio`** (W14/W15: `createMediaElementSource` refused, ADR-0007) always holds; a user-paused video with short coverage is still held (so a play press is caught) but never played on release; a play press during a starting/preparing/not-keeping-up hold → reason `still-preparing` (failure reasons are kept). Overlay: percent is progress towards the resume threshold (0–99, floor) while `transcribing` only, else null (whole-video progress would read ~1% on a long video); per-state detail; `failed` gets `failure_kind` advice plus the server's reason in brackets (no kind → the reason alone); `unsupported` gives the server's reason (fallback about livestreams); errors use `connection.js`'s `describeError` with per-kind titles; "You paused the video…" line when `userPaused`; `showUnfiltered` on every visible overlay. **`src/gate-controller.js`** (adapter): `createGateController({video, now?, onPlayWhileHeld?, onUserPause?, onPlayError?})` → `{apply(decision) → 'paused'/'held'/'played'/'released'/'nothing', heldByUs, userPaused, playRequested, stop()}`. Hold pauses only a playing video (a video already paused is held with `userPaused` true, so release will not start a video nobody started); repeated holds call nothing; release plays only if it paused the video itself or play was pressed during the hold, and the user has not paused since, and `decision.resume` is not false; `none` forgets the hold. Its own `pause()`/`play()` events are recognised by an expectation that lasts `SELF_EVENT_MS` (1 s) and is consumed by one event. A play press during a hold is **paused again at once by the controller** (no audio leak while W15 re-decides) and reported; `AbortError` from a play() interrupted by our pause is swallowed, other refusals (autoplay `NotAllowedError`) go to `onPlayError`. **`src/overlay.js`** (adapter): `createOverlay({document, onUnfiltered})` → `{host, render(model, player), destroy()}`: host `#foulfilter-gate-overlay` appended to `#movie_player` (moved when the player changes, removed for null), `position:absolute; inset:0; pointer-events:none`, closed shadow root, styles via `style.setProperty(..., 'important')` only (no `<style>`/style attribute, in case of page CSP) with `all: initial` on the panel; only the button takes pointer events; its click is `stopPropagation`ed (YouTube would toggle play). **For W14/W15**: build the gate input on every heartbeat reply, page-state change and media event (`play`, `pause`, `seeked`, `ratechange`, `durationchange`, `ended`) and on the controller's callbacks; feed back `controller.heldByUs/userPaused/playRequested`; one controller per `<video>` (stop it when `watcher.video` changes); pass `duration: video.duration`; reset `unfiltered` and the controller's hold per `generation`; "Watch unfiltered" should also call `video.play()` itself inside the click (a user gesture; release does not play a user-paused video); pass `error` for a failed heartbeat (keep the last view: a complete view survives server errors) and `{kind: 'audio'}` when the graph cannot be built; treat settings `enabled: false` as `unfiltered`; `failPolicy` from settings. **Open (W16)**: the overlay's look and CSP behaviour, and whether YouTube's own autoplay fights a hold, are unverified in a real browser. Tests 1143 (+424: 68 coverage, 254 gate, 68 gate-controller with a fake EventTarget video and hand-moved clock, 34 overlay with a fake document) |
| W14 | Live Censoring | ✅ | `task/W14-live-censoring` | `111477d` | Three new content-script modules directly in `src/` (not wired yet: W15). **`src/schedule.js`** (pure): `planSchedule({hits, currentTime, playbackRate, audioNow, horizon=2, offsetMs=0, playing})` → frozen `{audioNow, closedNow, events: [{time, gain: 0|1}], key}` (events ascending, alternating, all after `audioNow`; the first is an open when `closedNow`); `isInsideHit(hits, t)` (`start <= t < end`), `validHits`, `samePlan(a, b, tol=0.01)`, `HORIZON_SECONDS` 2, `MERGE_GAP_SECONDS` 0.02, `PLAN_TOLERANCE_SECONDS` 0.01. Mapping `audioNow + (t - currentTime)/rate + offsetMs/1000` (offset in wall-clock seconds, not scaled by rate; positive = later). **Decided**: every valid Hit is mapped to the audio clock first, then sorted and merged when overlapping or < 20 ms apart **on the audio clock** (so the 5 ms ramps never overlap), over all Hits, so a touching chain reaching past the horizon opens only at its end; a merged span is included when it starts ≤ horizon audio seconds ahead (inclusive, 1e-9 slack for float noise) and ends after now; its open is always scheduled even beyond the horizon; a span already started → `closedNow` (the "close now / clamp past times" rule), one already ended is dropped. **Not playing** (flag not `true`, rate 0/negative/NaN/∞, playhead or audio clock not finite) → no events, `closedNow = isInsideHit(hits, currentTime)` without offset, so a paused-inside-a-hit video stays closed and a resume cannot leak. Invalid Hits (non-object, non-finite, `end <= start`) ignored; bad horizon → 2, bad offset → 0. Dedupe: `key` lists the events to the ms without `audioNow`, but the controller compares with `samePlan` (10 ms tolerance) because `currentTime` jitters by one render quantum (2.7 ms). **`src/audio-graph.js`** (adapter): `createAudioGraphs({createContext})` → `{attach(video) → {ok:true, graph} | {ok:false, error}, context}`; `getPageAudio(createContext = () => new AudioContext())` is the module-level page singleton (the context is made on the first `attach`, then never closed). Per element one `createMediaElementSource`, results remembered in a WeakMap; `InvalidStateError` → `{kind:'audio', reason:'already-connected', detail:'…Reload the page to filter it.'}` (remembered, never retried); another throw → `reason:'failed'` (not remembered); context factory throws → `reason:'no-context'`. Graph: source → programme gain → destination; one page oscillator (sine 1 kHz, started once) → unity split → per-video bleep gain → destination. `graph.apply(plan, method)`: `cancelScheduledValues(plan.audioNow)` on both gains, set the value now, then per event: a close ramps linearly 1→0 over the **5 ms before** its time (start clamped to `audioNow`), an open ramps 0→1 over the **5 ms after** it, so the gain is fully 0 over the planned span; the bleep gain mirrors (level × (1 − programme)) at the same instants. `muteNow()` (programme 0, bleep 0) / `openNow()` (1, 0) are steps at `context.currentTime`; `resume()` resolves to the state, never rejects; `currentTime`, `state`. **Decided**: `BLEEP_LEVEL` 0.125 = FFmpeg `sine`'s default amplitude, which is what `FilterGraph.Bleep` mixes; `RAMP_SECONDS` 0.005; the programme gain starts **closed** until told; unknown method = silence; `muteNow` never bleeps. **`src/censor-controller.js`** (adapter): `createCensorController({video, graph, hits, method, offsetMs, mode, horizon, setInterval, clearInterval})` → `{setHits, setMethod, setOffset, setMode('filter'|'mute'|'open'; unknown → mute), refresh(), mode, plan, applyCount, ticking, stop()}`; `TICK_MS` 100, `MEDIA_EVENTS`. Schedules only when `!paused && !seeking && readyState >= 3` and not stalled; `seeking`/`waiting`/`emptied` stall it until `seeked` or `playing` (**decided: `seeked` also ends a stall**, since a seek inside the buffer fires no `waiting`/`playing`; readyState still gates it); `play`, `pause`, `ratechange`, `timeupdate`, `ended`, `loadedmetadata` just re-plan. Every event re-plans, so a stop applies an empty plan at once (= cancel). The tick runs only while filtering and really playing. A plan is applied only when `!samePlan` with the last applied or the method changed; `mute`/`open` are told once per mode change and schedule nothing; back to `filter` always re-applies. `stop()` removes listeners and the tick and **leaves the gain as it is**. **For W15**: call `getPageAudio().attach(video)` from the first `play` event (or the overlay's click) and `graph.resume()` there; on `{ok:false}` pass `result.error` to the gate as `error` (kind `audio` always holds); if `graph.state !== 'running'` after resume, show a click-to-enable overlay (W16 verifies in stock Chrome); one controller per `<video>` (stop it and create another when `watcher.video` changes; the graph for a reused element is the same object); `setHits(view.hits)` only when a view is not `unchanged`, and `setHits([])` on a new generation; mode = `mute` when `shouldMute` (leaving) or not filterable/idle-with-miniplayer or while the gate holds for an error, `open` for ads, "Watch unfiltered", `enabled:false`, `filter` otherwise; `setMethod(settings.censorMethod)`, `setOffset(settings.offsetMs)` on settings changes; call `controller.refresh()` after `resume()`. Tests 1487 (+344: 148 schedule, 86 audio-graph with a recording fake AudioContext, 110 censor-controller with a fake EventTarget video, recording graph and hand-run intervals). Not run in a real browser (W16) |
| W15 | Wiring and failure policy | ✅ | `task/W15-wiring` | `49f519e` | Two new content-script modules directly in `src/` (manifest integrity green). **`src/session.js`** (pure reducer): `reduceSession(state, event)` (same object when nothing changed, else frozen), `INITIAL_SESSION`, and derivations `deriveSession(state, media)` → `{input, gate, mode, hits, method, offsetMs, overlay, badge, miniplayer}`, `gateInput` (exactly the 14 W13 fields; `unfiltered` = clicked or `enabled:false`), `gateError`, `shouldHeartbeat`, `heartbeatCadence`, `nextHeartbeatAt`, `heartbeatDue`, `heartbeatRequest`, `isMiniplayerMuted`; `media` = `{position, playbackRate, duration, paused, ended, heldByUs, userPaused, playRequested}` read from the element and gate controller at derive time (never stored). State: `page`, `generation`, `videoId`, `view` (last good), `hits` (kept by identity across `unchanged`), `session`/`revision` (for `since`), `lastError`, `consecutiveErrors`, `unfiltered`, `settings`, `settingsLoaded`, `audio` {detached/running/suspended/failed, error} (per **element**, survives navigation; reset by `audio-detached`), `inflight` {generation, seq, at}, `nextSeq`, `lastSentAt`, `lastPosition`. Events: `page`, `settings`, `unfiltered`, `audio` (ok+state / !ok+error), `audio-detached`, `heartbeat-sent` {at, position}, `heartbeat-reply` {generation, seq, result}, `tick` {at}. **Decided**: a new generation *or leaving `watching`* forgets view/hits/since/errors/unfiltered/inflight/cadence; a reply counts only if generation **and** seq match the one in flight (stale and duplicate replies are no-ops); an `unchanged` reply from another session or with no Hits held is dropped and `since` forgotten (next asks in full); a view for another video = `bad_response`. **Cadence**: 1 s while working (also during a hold, while paused, during an ad, before the element is found); **5 s** once `complete`/`failed`/`unsupported` (keeps a complete session alive against the 2 min idle timeout, picks up a Bad Words edit, and retries a failed one after the server's 1 min retention); none when disabled, unfiltered, idle/leaving, settings not loaded yet, or the audio `failed` (a later successful attach resumes them). One in flight at a time; one lost for `INFLIGHT_TIMEOUT_MS` 10 s is a `timeout` error. During an ad the playhead sent is the last one sent before it. **Error tolerance**: a failed heartbeat reaches the gate only with no view yet, after `ERROR_TOLERANCE` 3 in a row, or at once when covered-ahead < 8 s × rate; until then the last view stands (its coverage is final, so playing the covered stretch is safe); the gate itself ignores server errors once `complete`; the audio error always goes through and wins. **Suspended context** → the session overrides the gate with `{action:'hold', reason:'audio-suspended'}` (when enabled, filterable, not ended; even if unfiltered, since the context carries the sound) and the overlay "Click to enable FoulFilter" with an **Enable sound** button (overlay.js gained `showEnable`/`onEnable`, `ENABLE_LABEL`; the second button comes after Watch unfiltered). **Censor mode**: `open` when disabled / ad / unfiltered; `mute` when not watching (leaving, idle), while the gate holds (the video is paused; a play press cannot leak), and with no element; else `filter`. **Miniplayer (W12 open problem)**: idle + element playing + graph attached → `mute`, overlay note "FoulFilter muted the miniplayer" (no unfiltered button), badge `MUTE`; filtering it with the last Hits was rejected (nothing proves the element still plays that video; a wrong guess is audible); cost: the miniplayer is silent. `enabled:false` → `open`, no heartbeats, no overlay, no hold, never attaches a graph. **Badge** (`BADGE_COLORS`): `OFF` disabled/unfiltered, `''` idle/leaving, `MUTE` miniplayer, `AD`, `…` starting/preparing/still-preparing/no element (blue), `!` error/failed/unsupported/not-keeping-up/audio-suspended/audio error (red), `✓` filtering (green); tooltip = overlay title (+percent) or "filtering (x% prepared)". **Protocol**: `ff/badge` `{text ≤ 4 characters (code points), color #rrggbb, title ≤ 300}` (`badgeMessage`, `BADGE_TEXT_MAX`, `BADGE_TITLE_MAX`); `relay.handle(raw, sender)` applies it with an injected `action` (`chrome.action.setBadgeText/BackgroundColor/setTitle`) on `sender.tab.id`, refusing a sender with no tab (`invalid_request`) and turning a throwing API into `extension`; background.js passes `chrome.action` and `sender`; no new permission. **`src/content-app.js`** (adapter, everything injected): `startContent({document, window, send, settings, audio, watchPage?, createOverlay?, MutationObserver?, now, setTimeout/clearTimeout, setInterval/clearInterval, log?})` → `{state, derived, watcher, overlay, censor, gate, clickUnfiltered, clickEnable, stop}`. `dispatch` → `sync` (not re-entered; a nested event runs one more pass): rebinds when `watcher.video` changes or disconnects (old gate/censor stopped, old gain `muteNow`, `audio-detached`), attaches the graph on the element's `play` (or at once if already playing and still `detached`) only while enabled and watching, `await graph.resume()` → `audio` event → `censor.refresh()`; pushes only *changed* hits/method/offset/mode to the censor controller; `gate.apply`; overlay into `#movie_player`; badge only when changed; one heartbeat `setTimeout` for `nextHeartbeatAt` (fires: `tick`, then send if due, tagged generation+seq). Gate re-decides on `pause playing seeked ratechange durationchange loadedmetadata timeupdate ended emptied` + the controller callbacks. Watch unfiltered: `unfiltered` event, `resume()`, `video.play()` inside the click. Enable sound: attach or resume, then `video.play()` (caught under the hold, played on release). **`src/content.js`** is now just the bootstrap (real messenger, settings store, `getPageAudio()`), exporting `app`, `watcher`, `currentPageState`. Tests 1958 (+471: 315 session, 96 content-app end-to-end with a fake page/video/messenger/clock/audio running navigate → hold → views → release → hits scheduled → server down → navigate away → miniplayer mute, stale replies, ads, suspended context, replaced element, settings live; 45 ff/badge protocol + relay; 15 overlay Enable sound). **W16 must verify in stock Chrome**: autoplay on a fresh tab (does `play` fire, is the context suspended, does Enable sound / a play press resume it, does Chrome let `video.play()` run after the click's `await`); the miniplayer really is `video.html5-main-video` inside `#movie_player` and the overlay note fits it; YouTube's home-page **inline previews** are not picked up as the main element (if they are, a muted hover preview would be treated as the miniplayer); ads (`ad-showing`, `currentTime` during the ad, heartbeat position after it); the badge per tab and that a full navigation clears it; a background tab (1 s timer throttled to ≥ 1 s is fine; the 100 ms censor tick is what matters); the extension reloaded under an open tab (orphaned script → `extension` errors → hold after 3; reload → `already-connected` → "reload the page"); overlay look and click-through; YouTube's own autoplay-next fighting a hold |
| W16 | End-to-end harness and checklist | ⚠️ | `task/W16-e2e-harness` | `ca9e2e4`, `e821a45`, `f2bb13f`, `eed7b12` | **Harness built and run; the stock-Chrome checklist is written but not yet run (needs a person), so ⚠️ until its Result column is filled in.** **Server** (`ca9e2e4`): `Watch:DevFileProvider` (`Enabled` false in appsettings, `Directory`, `ExtensionDirectory` blank = walk up from the content root / app folder for `extension/` with `manifest.json` + `harness/`). Least invasive VideoRef change: additive `VideoRef.FileProvider` (`file`), `TryCreateFile(name)` (1–128 ASCII `[A-Za-z0-9._-]`, first char letter/digit/`_`, no `..`), `IsYouTube`, `MaxFileNameLength`; `TryCreate`/`TryParseKey` still refuse `file`; `WatchUrl` throws for a file video and `YtDlpAudioSource` refuses one as Unsupported. Sources: `DevFileDirectory` (names = top-level files whose names `TryCreateFile` accepts, listed on every call, ordinal; `TryResolve` only matches a listed name) and `DevFileAudioSource(inner, directory)` (file → copied into the session scratch as `audio.<ext>`, `bin` if none; missing → `WebAudioException` Unavailable naming the file, not the directory; everything else and `CheckAvailabilityAsync` → inner). Web: the yt-dlp source is a **keyed** singleton (`DevFileProvider.RealSourceKey` = `yt-dlp`) and `IWebAudioSource` resolves to it, or to the dev source wrapping it; `WatchVideos(allowFiles)` replaces the three `VideoRef.TryCreate` calls in WatchEndpoints; `DevFileProviderStatus` singleton. Enabled with a blank or missing directory throws at startup; enabled logs one `DEV FILE PROVIDER IS ON` warning (plus one if the extension folder is not found). Only when enabled: `GET /dev/media` (names), `/dev/media/{name}` (range requests), `/dev/harness` (redirect to `/dev/harness/` = index; one endpoint because routing ignores a trailing slash), `/dev/harness/{name}` (.html/.js/.css/.json), `/dev/src/{name}` (.js), all by listing lookup, `no-store`. **Harness** (`e821a45`, `extension/harness/`, not referenced by the manifest or `src/`): the real `content-app.js`, `relay.js`, `api-client.js`, `audio-graph.js` etc. with Chrome's glue replaced (`file-bridge.js`: fetch maps fake id `ffHarness01` ⇄ `file/<name>`, fake `window.location`, memory settings, badge recorder); `tap.js` gives audio-graph a context whose destination is a tap with raw/out/1 kHz-notch/1 kHz-band-pass analysers; `self-check.js` judges each manifest span (silence: out < −50 dBFS; bleep: programme < −50 and tone > −35 in ≥ 80%; < 3 samples = NOT PLAYED; extra silence = warning); `timeline.js`; query `file`, `method`, `rate`, `seekAt`/`seekTo`, `offset`, `debug`; `window.__ffHarnessResult`. `tests/fixtures/generate-harness-media.ps1` builds a media dir with the fixtures + `long_video.mp4` (113.7 s, 5 windows, 22 spans, whole-sample offsets). **Run for real** (built-in browser pane, RTX 3080 Ti, large-v3-turbo; details in [web-video-checklist.md](web-video-checklist.md#harness-results)): first view held then released 1.47 s after the press, PASS 22/22; cached second view PASS 22/22 (`from_cache`); seek ahead before coverage PASS 9/9; seek during play PASS 11/11; 2× PASS 22/22; bleep PASS 22/22 (tone in 100% of samples) and 1/1 on `sample_video.mp4`; bleep + 2× + seek PASS 12/12; server killed mid-play on a complete session PASS 22/22 (keeps filtering, as designed); `repeated_hits.mp3` PASS 5/5; `sample_video.mp4` silence PASS 1/1. **Bugs found and fixed** (`f2bb13f`, regression tests): the self-check judged a sample by its block's middle, so at 2× a block straddling a word's end heard the next audio and failed a Hit ending 2 ms after the word (now only blocks wholly inside a span count; tap records `w`); the harness showed `0 hits` (a view's `hits` is null when `unchanged`). No extension or server bug showed up. **Findings for W17**: a seek sends no immediate heartbeat, so the server picks windows from the old playhead for up to 1 s; a cached video's first reply is `queued` (cache lookup still running), so it holds ~1 s. ASR timing: 6 consistent extra-silence warnings where Hits start 0.3–0.7 s early, one extra `damn` Hit, and one Hit ending just 2 ms past its word (padding only just covered it). **For the human**: run Part 2 of [web-video-checklist.md](web-video-checklist.md) in stock Chrome (install, first/second view, seek, 2×, ads, SPA navigation, miniplayer, server stopped mid-first-view, batch job alongside, fresh-tab autoplay, background tab, extension reload, overlay, autoplay-next, badge per tab) and record the results there and here. Tests: +174 .NET (Sources.Tests and Web.Tests), +212 extension (harness-self-check, -bridge, -tap, -timeline, -integrity) |
| W17 | Time-to-first-play | ✅ | `task/W17-time-to-first-play` | `5de4f38`, `f32b9d8`, `3483f2e`, `5823b82` | **Target met at the median: 30 s of Coverage on the 60-minute video in 9.6 s with a cold model, down from 19.4 s** (medians over 4–5 runs each; the after spread is 8.0–13.3 s, so two of five cold runs were over 10 s). Warm 18.4 → 9.2 s; the 10-minute video 9.7 → 6.8 s cold. Full before/after tables in [ADR-0007](adr/0007-web-video-two-streams.md#measurements-after-w17). Three changes: (1) `IWhisperEngine.WarmUpAsync` (the open's model load on its own, same gate, holds nothing) started in the background on a cache miss, so the model loads while yt-dlp fetches; (2) `IAudioHeadPreparer` (`FFmpegAudioPreparer.ConvertHeadAsync` = the whole-file command plus `-t` as an *output* option, so every sample matches; `-ss`/`-t` before `-i` does **not**) converts `Watch:HeadSeconds` (120 s, 0 turns it off) alongside the whole file, and the session hears the windows `TranscriptionWindows.FixedPrefixCount` guarantees are the same for any longer file (4 windows, shares to 91 s) against a provisional plan of yt-dlp's duration, then `WatchProgress.WithPlan` swaps in the real plan in one revision (throws rather than re-time a heard window); a failed head, a video no longer than the head, or a viewer already past the head all fall back to converting the whole file first. (3) `WatchSession.LeftQueue` + `WatchSessionManager.HeartbeatAsync` (what `POST /watch` now calls) let the heartbeat that starts a session wait up to `Watch:FirstAnswerWait` (500 ms) for the cache lookup, so a cached video's **first** reply is `complete` with its Hits (0.08 s) instead of `queued` (harness H3's ~1 s hold is gone); later heartbeats never wait. Extension: `seeking` makes the next heartbeat due at once, and the cadence is 250 ms while starting up (queued/fetching/preparing/cancelled, or transcribing with less than the gate's 30 s ahead), 1 s otherwise, never fast after an error. Equivalence checked hard: the head is a byte prefix of the whole conversion for Opus/WebM, AAC, MP3 and PCM; `AnalysisWav` reads identical samples; a GPU test hears identical words; and the saved Transcripts of both measured videos are **byte-identical** to `main`'s (12 804 and 1 940 words). Whole-video time is unchanged (60 min: 147.4 s before, 147.9–151.4 s after). **What is left is yt-dlp's single fetch call** (5.8–8.3 s), which is now the whole budget — everything else is under a second |
| W18 | Documentation | ✅ | `task/W18-documentation` | `9e029fe` | No behaviour change. **README.md**: new **Watching web video** section between "Running the web app" and "Running the CLI" — the two streams; prerequisites (yt-dlp and Deno on `PATH`, Chrome, `large-v3-turbo` recommended, keeping yt-dlp updated is the user's job) and how `GET /config`'s `web_video` reports them (verified against a running server: `available`/`yt_dlp_version`/`deno_version`/`problem`, probe cached 5 min when available and 30 s when not); the PowerShell to start the server; load-unpacked steps and the five options; the badge and overlay; behaviour (hold under 8 s of coverage ahead, release at 30 s, both wall-clock so they scale with rate; cached second view instant; seek reorders windows; ads stand aside; the miniplayer is muted, not filtered; fail-closed and "Watch unfiltered"; session lifetimes); the shared Bad Words List taking effect without re-transcribing; `youtube-<id>_<title>.json` in the transcript directory and deleting it to re-listen; every real `Sources:*` and `Watch:*` key with its default, `Watch:DevFileProvider:*` called out as development-only with a warning block; W17's measured timings from ADR-0007; limitations; and a plain **Terms of Service** note. Also: intro and Prerequisites mention web video, a pointer from the Configuration table, `extension/README.md` in More. **Stale things found and fixed**: the Tests section said 23 skipped / 9 transcription (really 41 = 26 GPU + 4 live-LLM + 11 web, and 16 transcription) and did not mention `RUN_WEB_TESTS=1` or `npm test`; **CONTEXT.md** still called Sources and Watch "scaffolded", gave Web's references as Domain/Pipeline/Jobs (it also references Sources and Watch), and listed the HTTP surface without `/watch`; its Transcript cache section did not mention the `youtube-<id>` key. **CONTEXT.md** additionally: Watch Session states (incl. Cancelled) and one-session-per-video, a new **Heartbeat** term, Coverage's 1 s guard, the Gate's wall-clock thresholds. **docs/README.md**: extension/README.md added to the index, the plan's row reworded (it is the design as well as the tasks); the checklist and ADR-0007 rows were already accurate. **extension/README.md**: added the options table and the badge legend, and a pointer to the README section; its module layout (21 modules), module-loading rule, load-unpacked steps and test instructions were checked file by file and were already correct. Verified by running: `/health` and `/config` against a server started with a scratchpad data directory, `dotnet test FoulFilterNet.slnx` (3374 passing, 41 skipped) and `npm test` (2224 passing) |
| W19 | Update the `foulfilter` Claude skill *(outside the repo)* | ✅ | `task/W19-skill` | — (this row) | **No code commit: the skill is `C:\Users\CuanM\.claude\skills\foulfilter\SKILL.md`, outside the repo and not in git**, so it was edited in place and this ledger row is the whole commit. **Frontmatter `description` widened** to trigger on web video as well as files: "…or filter a YouTube video live in Chrome while they watch it. Use when the user asks to foul-filter, censor, clean up, bleep or remove swearing from a media file or a web video, to check what would be cut or bleeped in a file or a YouTube video, to pre-warm or cache a video's filter, or to run, start or troubleshoot FoulFilter, its web server or its Chrome extension." **Body** reorganised and kept to 152 lines: intro (pointing at README.md as the authority), Defaults on this machine (list, weights, transcript cache, and yt-dlp/Deno from winget with the `Sources__YtDlpPath`/`Sources__DenoPath` overrides), Files: the CLI (unchanged content, options table + notes + how to handle a request, merged shorter), **Web video (YouTube)** — the two streams and the limits, start the server then `(Invoke-RestMethod …/config).web_video`, Driving a session from the command line (`POST /watch` with `{provider, video_id, position}`, JSON content type required, poll with the same POST because `GET` does not keep alive, the eight states, pre-warm and "what would be bleeped" recipes, `DELETE` to cancel), the `youtube-<id>_<title>.json` cache and the shared Bad Words List, W17 timings, the extension (load unpacked, options, badge), Troubleshooting and what not to do — and Other entry points (web UI, Smart Cut). **Verified by running every command** against a scratch data directory (`Storage__DataDirectory` in the session scratchpad) on port 8010, never the user's data dir, with `large-v3-turbo` and the real 19-second video `jNQXAC9IVRw`: `/config`'s `web_video` printed exactly the README's four fields (available True, yt-dlp 2026.08.19, Deno 2.9.6); the heartbeat answered `fetching` at 0.1 s and `complete` at 6.1 s through `fetching → transcribing`; adding two phrases to the list made `hits` appear on the next poll (`elephants` 2.55–3.85, `cool thing` 5.07–5.83) at revision 2 **with no re-transcription**; the cache file was `youtube-jNQXAC9IVRw_Me_at_the_zoo.json` (the title sanitised with underscores) and after `DELETE` the next heartbeat answered `complete`, `from_cache` true, in 0.02 s; a heartbeat with no JSON content type gave 415 and a bad `video_id` 400 with the `{"detail": …}` body. **No drift found** in the CLI half (options, exit codes, scratch directory, runtime log line, Smart Cut variables all still match README) |
| W20 | Honest message for YouTube's bot check | ✅ | `task/W20-bot-check-message` | the commit carrying this row | **Why:** on 2026-12-18 the overlay told the user a video was "age-restricted, private or members-only" when YouTube had in fact bot-checked the whole network: `yt-dlp --simulate` failed with "Sign in to confirm you’re not a bot" for every video tried, on the host (2026.08.19) and in the container (2026.12.12) alike, `jNQXAC9IVRw` included, so it was neither the video nor a stale yt-dlp. **Built:** new `WebAudioFailure.BotCheck` (appended, so existing values keep their numbers; wire name `bot_check`), matched on "not a bot" before the sign-in phrases, which no longer include it; `YtDlpDiagnostics.Reason` now cuts yt-dlp's " Use --cookies…" advice and its wiki links off every reason (this tool never passes cookies), so the private-video reason in the source tests lost that tail too; `BotCheckError` sample replaced by the real captured line. Extension: `FAILURE_ADVICE.bot_check` says YouTube is refusing automated requests from this network and that it usually clears by itself; an older extension shows the generic yt-dlp advice for the unknown kind. **Rejected for now:** passing cookies (an exported `cookies.txt`) to get past the check — it reverses the never-pass-cookies decision and ties requests to the user's Google account; `--cookies-from-browser` with Chrome on Windows is mostly broken by app-bound encryption anyway. *(Superseded by W21: the block did not lift, so signed-in fetches are now opt-in, from a dedicated Firefox profile signed in to a throwaway account rather than the user's own.)* **Not done:** the running `foulfilternet` image predates this; rebuild it and reload the extension to see the new message. |
| W21 | Signed-in fetches from a dedicated Firefox profile | ✅ | `task/W21-browser-cookies` | the commit carrying this row | **Why:** W20's bot check did not lift (still there on 2026-12-19, two days on), and the cheaper ways out were measured and failed: a newer yt-dlp (the container's 2026.12.12 failed like the host's 2026.08.19), and **a PO-token provider, measured and rejected** — `bgutil-ytdlp-pot-provider` 2.0.2 (HTTP server in Docker plus its yt-dlp plugin) loaded (`bgutil:http-2.0.2 (external)`) but no `Generating a … PO Token` line ever appeared, because the player request was refused before a token was asked for; its README says a token does not lift an IP-level sign-in demand. A signed-out real browser on this machine got the same wall (`playabilityStatus` `LOGIN_REQUIRED` on `jNQXAC9IVRw`). Design: [07-browser-cookies-plan.md](07-browser-cookies-plan.md). **Built:** `Sources:CookiesFromBrowser` (blank = off), passed through unchanged as `--cookies-from-browser <spec>` after the `--js-runtimes` pair and before `--format`; with it blank every command line is exactly what it was (asserted whole), and `--cookies` is never passed (yt-dlp would write its jar back to that file). New `WebAudioFailure.CookiesInvalid` (appended last; wire name `cookies_invalid`). `YtDlpDiagnostics.Classify` checks, after the unavailable/upcoming rules and before the bot check: cookie-load failures in the error evidence (`cookies database`, `failed to load cookies`, `specified for cookies`) and, **in any line** (the one exception to errors-only, documented in the remarks), the warnings `account cookies are no longer valid` and `without sqlite3 support`. `YtDlpAudioSource` turns `BotCheck` into `CookiesInvalid` when cookies are configured, with advice naming `Sources:CookiesFromBrowser`; signed out it stays `BotCheck`. **Decision kept from review:** a bot check on a perfectly good account is reported as `CookiesInvalid` too — the reason line still shows yt-dlp's own sentence, and with an account, changing account is the only action the user has. Web logs once at Information at startup (`Signed-in fetches are on (Sources:CookiesFromBrowser): yt-dlp reads cookies from <spec>`, via `SignedInFetches`, a `[LoggerMessage]` because CA1873 rejects a plain `LogInformation` here); nothing when off; `GET /config` unchanged. Cookie values are never logged (no `-v` is ever passed). Extension: `FAILURE_ADVICE.cookies_invalid`; `bot_check` reworded (it no longer claims the block clears by itself, and points at the README's 'Signed-in fetches'); `api-client.js` doc list. Compose: `Sources__CookiesFromBrowser: ${FOULFILTER_COOKIES_FROM_BROWSER:-}`, no new volume (the profile lives under the data directory, already `/data`); `.env.example` line; README key row and a **Signed-in fetches** subsection (why, throwaway account only, PowerShell setup, closing Firefox is required, what to do when it expires or the account is banned, ToS). Comments that said this tool never passes cookies (`CookieAdvice`, `SignInRequired`, `BotCheck`'s 'lifts by itself') reworded. **Deviations from the plan:** `sign_in_required`'s advice said FoulFilterNet 'cannot be' a signed-in viewer, untrue once this is on; reworded to 'will not let FoulFilterNet fetch it'. Two extra phrases beyond the plan's (`specified for cookies`, the optparse error for an unknown browser; `without sqlite3 support`, the warning yt-dlp gives before carrying on with no cookies). **Measured:** the load failure was captured for real on the host — `yt-dlp --ignore-config --cookies-from-browser firefox:<empty scratch dir> --simulate …` (2026.08.19) exits 1 with `ERROR: could not find firefox cookies database in '<path repr>'`, no extractor prefix, before any YouTube request; it is `YtDlpSamples.CookiesDatabaseNotFoundError`, and `Reason` returns it whole (`StripPrefix` needed no change). `failed to load cookies` and the no-longer-valid warning are from yt-dlp 2026.08.19's source, not captured (marked so in the samples). **Container check ran:** `docker run --rm --entrypoint /usr/local/bin/yt-dlp foulfilternet:latest --ignore-config --cookies-from-browser firefox:/nonexistent --simulate …` answered `could not find firefox cookies database in '/nonexistent'` and no sqlite3 warning, so the image's yt-dlp can read Firefox cookies. 3844 .NET tests pass (43 skipped), extension 2576. **Live check (2026-12-19), with a throwaway account signed in to the dedicated profile and Firefox closed (its `cookies.sqlite-wal` empty):** the bot check is gone. **Container** (image rebuilt with W21, `.env` setting `FOULFILTER_COOKIES_FROM_BROWSER=firefox:/data/firefox-profile`): yt-dlp 2026.12.12 resolved `jNQXAC9IVRw` as format 251 (Opus, 252 182 bytes, 19 s), the startup log reported signed-in fetches on, and a `POST /watch` session went fetching → preparing → transcribing → complete with `from_cache: false` (one window, real-time factor 6.5). No 403, so the PO-token sidecar is not needed. **Host** yt-dlp 2026.08.19 also got past the bot check, then failed on YouTube's current player: "n challenge solving failed" and "The page needs to be reloaded". That is a stale yt-dlp, not the cookies: `yt-dlp -U` (winget for this install) before running natively. **Still not done:** capturing the real expired-cookies output (only seen once the session expires); the session lifetime of a never-opened profile, to measure in use; reloading the extension in Chrome so the new advice text shows. |
| W22 | A Watch Session saves each window and the next one resumes them | ✅ | `task/W22-watch-resumes-windows` | the commit carrying this row | **Why:** the user (2026-12-22), part way through a long video, saw it start again from nothing: a session kept its windows only in memory and saved a Transcript only when Complete, so a session dropped after `IdleTimeout` (2 min without a heartbeat) or lost to a server restart or update re-downloaded and re-heard every window. **Built:** `WatchSession` saves every window it hears through L02's `WindowStore`, as words (so a Bad Words List edited in between still applies), and deletes them once its Transcript is saved (kept if that save fails). A later session for the video finishes the saved windows as soon as it has a plan, before hearing anything: they are Coverage and Hits at once and the scheduler never asks for them. **Key:** `WindowStore.ForAnyPlan(digest, hearingKey)` - a new mode beside `For`: the key is transcript version + digest + offset 0 + the engine's `IHearingKey` (model, language, Priority Word Pass words and sub-windows) and leaves the plan out; each window file carries its own bounds and share (`window`, infinities written as named literals), and `LoadAsync(plan)` resumes a window only where that plan holds it at the same index exactly. File jobs are untouched (`For` still keys the plan; their files gain no `window`). The digest is `WatchSession.SavedWindowsDigest`: `watch` + the first 128 bits of SHA-256 of `Video.Key` in hex - the key has a dash and is case-sensitive while the store's folder match ignores case, and `w` is not hex so it can never be a file job's MD5 digest (whose `Clear` or key-change sweep would delete it). **Plan:** keying the plan, as file jobs do, would have lost the windows exactly when wanted - every session hears first against the provisional plan of yt-dlp's claimed duration and then swaps in the real one. Into the provisional plan go only saved windows below `FixedPrefixCount(claimed)` whose bounds it holds (the ones `WithPlan` is sure to accept); the rest are resumed right after the real plan is swapped in. If a resumed window were ever missing from the real plan (only if the audio changed under the same key), the saved windows are cleared before the failure is thrown, so the next session starts afresh rather than failing again. A window is saved with `CancellationToken.None`: a dropped session is precisely the one whose windows are wanted. **Audio:** not kept - the resumed session fetches and converts again (minutes at most, against hours of hearing with the Priority Word Pass on); with the growing WAV the resumed windows are served once the growing WAV opens, i.e. after the fetch, not before. Caching the download is the obvious next step if the fetch itself starts to hurt. **Not done:** saved windows of a video never finished are never pruned (about 1 KB a window, a few hundred KB for an abandoned feature-length video); nothing was run against the live server or a real video, because the user was watching one - the behaviour is proven by 32 new Watch facts (whole-file, growing-WAV and real-plan-tail resumes, through the manager's idle drop and through `AddWatch`) and 18 new `WindowStore` facts. Tests 4044 → 4094 passing, 43 skipped. |
| W23 | A Watch Session keeps the video's download until it is finished | ✅ | `task/W23-watch-audio-cache` | the commit carrying this row | **Why:** W22 resumed a dropped video's windows but still deleted the download with the session's scratch, so every resumed session ran yt-dlp's whole download again before anything resumed (about 29 s for a seven-hour video, 6-8 s for an hour). The user (2026-12-22): keep the audio until the video is finished, and delete what a video nobody comes back to within a few weeks leaves behind. **Built:** `WatchAudioCache` (Watch). One folder per video under `Watch:AudioCacheDirectory` (default `<data>/watch-audio`; the Web host always sets it from `Storage:DataDirectory`, like the other Watch paths, and deliberately **not** under `scratch/`, which startup housekeeping empties - a restart is exactly when the download is wanted). The folder is named `WatchSession.SavedWindowsDigest(video)` - the same name W22's windows go under, so the sweep prunes both by one name - and holds yt-dlp's file as it came (`audio.webm`; not the analysis WAV, ten times larger and rebuilt every time) plus `entry.json`: version, the video key, title, claimed duration, container, format id, codec, the file's size, fetched-at and last-used-at. A session on a Transcript miss calls `TryOpen` (valid entry → the same `WebAudio` the fetch reported, last use recorded, no yt-dlp) or else `FetchAsync`, which fetches into a sibling `{digest}.partial-{guid}` and moves it into place only once whole, with its entry; a failed or cancelled fetch deletes its folder. Everything after is unchanged - same claimed duration so the same provisional plan, same growing WAV in the session's own scratch. An entry is trusted only if its key equals the video's ordinally (folder names ignore case, keys do not) and the file exists at the recorded size; otherwise it is deleted and costs a fetch, never the session. **Conversion failure (choice):** if FFmpeg fails on the audio (kept or fresh) the entry is deleted and the session fails as before; it does **not** re-fetch inside the session. A size-checked file that still will not convert is almost certainly not a truncation, so a re-fetch would usually fail the same way and pay twice; the next session (after `FailedRetention`, 1 min) fetches afresh. **Deleted** once the Transcript is saved (beside W22's window clear), on a Transcript-cache hit (a leftover from a failed delete), and if a resumed window is missing from the real plan (beside W22's clear). **Expiry:** `WatchAudioCache.SweepIdle(retention)` deletes every watch video whose later of entry last-use and newest saved window (`WindowStore.LastSaved`, file write times) is older than `Watch:AudioRetention` (default 21 days) - its audio **and its W22 windows**, including windows of videos that have no audio entry (pre-W23 sessions, or a lost entry); windows are tiny, but this way an abandoned video leaves nothing. It also deletes partial fetches nobody holds (crash leftovers). It touches only `watch<32 hex>` folders: file jobs' windows (MD5 digests), and folders it did not make, are left alone. New `WindowStore.DigestsStartingWith`/`LastSaved` find them. `WatchSessionManager.SweepIdleAudio()`; `WatchSessionSweeper` runs it at startup and then every `Watch:AudioSweepInterval` (default 1 day) on its existing 15 s tick - never a disk scan every tick; a failing disk sweep is logged and retried next time. **Concurrency:** the manager does key sessions by video under one lock, but a replaced (expired) session may still be cleaning up while the next starts, so a session takes a counted **hold** on its video at the start of its run and releases it just before `Completion`; the sweep skips held videos and holding/deleting share the cache's lock, so a sweep can never delete between a session's hold and its open. Two overlapping holds keep it held until both go. The move into place deletes a stale entry under the same lock. **Measured / not run:** no real YouTube fetch and nothing against the user's running server (the user was watching). What is proven with fakes: a dropped-and-resumed session calls the source once in total and converts the kept file both times (whole-file and growing-WAV paths), last use is updated on resume, the entry is gone once the Transcript is saved, and the real `DevFileAudioSource` (W16) fits the cache's layout (fetched once, opened again without asking the real source). The ~29 s / 6-8 s saving is the W22-era measurement of the fetch that is now skipped, not a new one. Download size: about 48 MB an hour for format 251 (Opus), from W21's measured 252 182 bytes for 19 s. Tests 4094 → 4191 (Watch 1096) passing, 43 skipped. **Not done:** a cap on total size (only retention bounds it: about 100 MB per abandoned two-hour video, for three weeks). |

## Crosstalk tasks (docs/05-crosstalk-plan.md)

Same status key and conventions; branches are `task/X<nn>-<slug>`. X01–X04 were
cut from and merged back into `feature/crosstalk-priority-pass` (worktree
`F:\SourceCode\FoulFilterNet-crosstalk`), which has since gone to `main`; X05
was branched from `main` in the main checkout. Weights are gitignored, so point
`Transcription__ModelDirectory` at `F:/SourceCode/FoulFilterNet/models` when
running from a worktree.

| Task | Description | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| X01 | Priority Word List + sub-window arithmetic | ✅ | `task/X01-priority-list` | `6c094e9` | Domain `PriorityWordList` (`Default`, `FromLines`, `Words`, `IsEmpty`, `Prompt` = words joined `", "`, `Contains(normalizedToken)`, `Matches(wordText)`); single-word entries only, multi-word lines ignored; an empty list is legal and means the pass is off. Pipeline `PriorityWordFile.ForOptions(TranscriptionOptions, dataDirectory)` gives the list to use: empty when `PriorityPass` is false, else the file at `PriorityWordsPath` or `DataLocations.PriorityWordsPath` (`priority_words.txt`), and `PriorityWordList.Default` when that file does not exist - read it once at startup. `TranscriptionOptions.PriorityPass` (default true) / `PriorityWordsPath` bind from `ConfigurationKeys.PriorityPass` / `PriorityWordsPath` with no host change; no legacy variable. Transcription `PriorityWindows`: `Plan(windowSeconds)` gives 5 s / 2.5 s sub-windows as `TranscriptionWindow`s on the window's timeline (same code as `TranscriptionWindows.Plan`); X02 slices each sub-window's audio, hears it with the prompted processor, then `Stitch([(subWindow, heard)], list)` → priority words on the window's timeline, and `Merge(primaryWindowResult, words)` → `PriorityMerge(Result, Added)` (Result is the same instance when nothing is added; log `Added`). Merge before `TranscriptionWindows.Stitch` moves the window onto the file timeline. +102 tests (3476 passing, 41 skipped). |
| X02 | Priority Word Pass in the engine | ✅ | `task/X02-priority-pass-engine` | `563bb3f` | **Where:** the orchestration is in `WindowedAudio` (testable with fake listeners): optional `PriorityPass(PriorityWordList, Func<IWindowListener>)` ctor arg; per window, primary hearing, then `PriorityWindows.Plan(window seconds)` sub-windows cut from the same samples, each padded with `TrailingSilenceSeconds` (0.5 s, as `9e8084f`) and trimmed by `Within`, then `Stitch` + `Merge`; an empty list or no pass builds no prompted listener. `WhisperNetEngine` only adds a second `ProcessorListener` over `BuildProcessor(factory, list.Prompt)` (`.WithPrompt`). **Lane:** every inference takes its own turn (primary and each of the 11 sub-windows of a 28 s window), so a waiting Watch (High) window gets the GPU after at most one inference of a Job window, not twelve (tested: `WhenAWatchWindowArrivesWhileAJobWindowIsBeingHeard`). Cancellation disposes whichever listener was hearing before leaving the lane; one arriving between sub-windows stops at the next turn. `DisposeAsync` disposes both listeners. **Config:** `PriorityWordFile.Resolve(options, dataDirectory)` → Transcription `PriorityWordSource(Words, Origin)`; Web (StorageOptions.DataDirectory), CLI and Evaluation (`Storage:DataDirectory` key) resolve once and pass it as the engine's new optional 4th ctor arg (null = off). Logged at model load: "Priority Word Pass on: 7 word(s) from built-in default" / "off: switched off by Transcription:PriorityPass"; per window at Debug: heard/added counts (also `window.priority` in CrashTrace). `Transcript.CurrentVersion` 1 → 2: a v1 cache entry is a miss (re-transcribed), and the re-save removes it (tested). **Measured** (turbo, CUDA, Release, user's list): crosstalk raw detection **29/33 on** vs 18/33 off; final-hit detection 29/33 vs 18/33, covered 10/33 vs 3/33; 0 false positives on `ct_clean_*` either way; 84.5 s vs 28.7 s evaluator runtime (90 s vs 30 s wall). Original manifest identical on/off: 10/11, 0 raw FP, final FP 1 (the planted innocent); 18.3 s vs 7.0 s. Missed with the pass on: `ct_interrupt_quiet`, `ct_sweep_0_*` (all three levels). **For X03:** crosstalk raw table shows 3 "FALSE+" that are duplicates of a planted word, not inventions (`ct_edge_1_1000ms`, `ct_edge_2_1000ms`, `ct_long_one_fword`): primary and prompted pass each placed the same word with 10 ms DTW timings that do not overlap, so `Merge` keeps both; `HitMerger` joins them and final FP is 0. A `Word`/`Hit` carries no provenance and the Transcript cache stores none, so a priority hit is best recognised by its phrase: `Hit.Phrase` normalizing to one token on the Priority Word List (which also widens primary-found F-words, equally loose under crosstalk) - the engine's list is not visible to hit building, so pass `PriorityWordFile.ForOptions` there too. Hits are built in batch by `MediaPipeline` (`_padding`, `HitReconciler` → `PhraseMatcher.FindHits`, `HitMerger`) and in Watch by `WatchProgress` (static `HitReconciler`/`HitMerger` on `HitPadding.Default`); the evaluator scores with `Scoring.PaddingStillToApply`. Coverage is the number to move (10/33): most misses are starts reported late (up to +0.84 s) on `ct_edge_*` and 10 ms words. **For X04:** ~2.6-2.9x the transcription time per window (12 inferences); each opened audio holds two whisper states (VRAM). +43 tests (3517 passing, 43 skipped: +2 opt-in GPU `LivePriorityWordPassTests`, all 28 GPU tests pass with `RUN_GPU_TESTS=1`). |
| X03 | Priority padding | ✅ | `task/X03-priority-padding` | `c3b2e17` | **Design:** Domain `CutPadding` (`Ordinary`, `Priority`, `PriorityMinimumSeconds`, `PriorityWords`, `IsPriority(phrase)`, `For`, `ToleranceFor`, `Widen(phrase,start,end)` unclamped, `ShortHitReachSeconds`; `Default` = HitPadding.Default for all, `None`, `ForPriorityWords(list)`). A Hit whose phrase normalizes to one Priority Word List token (or a `+`-merged window holding one) is grown **backward from its reported end to 0.8 s**, then padded **0.25 s / 0.5 s**; everything else keeps 0.15/0.25, so ordinary filtergraphs are unchanged. `HitMerger(CutPadding)` and `HitReconciler(CutPadding)` (per-Candidate tolerance = that phrase's pre+post, 0.75 s for a priority word; `ToleranceSeconds` stays the ordinary 0.40); old `HitPadding` ctors kept. Batch: `MediaPipeline` optional `cutPadding` ctor arg (+ `CutPadding` property), also used for Smart Cut `Adjust`. Watch: `WatchProgress.Start/FromTranscript(..., CutPadding?)` carries it through `With`/`WithBadWords`/`WithPlan`; `WatchSessionServices.Padding`, `WatchSessionManager(..., cutPadding)`, `AddWatch` takes the host's registered `CutPadding`. Coverage guard = `WatchProgress.GuardSecondsFor(padding)` = max(1 s, 0.8 + 0.25) = **1.05 s** with the pass on (CONTEXT.md updated). Web/CLI/Evaluation register one `PriorityWordSource` singleton (engine) and `CutPadding.ForPriorityWords(source.Words)`. Evaluator: `ScoringRules.PaddingStillToApply` is a `CutPadding`, `RawWordsFor(padding)`, `EvaluationReport.Build(runs, info, padding)` with the pipeline's registered instance; new `ScoreCard.CensoredSeconds` (union of padded windows per fixture) printed as "censored N s"; `EvaluationRunInfo.PriorityPadding`. Constants, not config. **Why these values** (turbo, CUDA, user's list, transcripts cached from X02's config, grid-simulated then confirmed): priority words that kept a length ended up to 0.44 s early (`ct_argument`) → 0.5 s post; masked ones collapse to a 10 ms point at or up to 0.47 s after the word's true end (`ct_edge_0_1000ms`: word 3.168-3.692, report 4.160-4.170) → grow backward; 0.8 s + 0.25 s = 1.05 s back from the end is the smallest round pair that covers that worst case (0.048 s margin). Pre 0.2 or minimum 0.75 miss it by 2 ms; (0.2/0.5, min 0.6) would cover 26/27 for 38.1 s. **Measured** before → after: crosstalk final hits covered **10/33 → 27/33** (every detected F-word; the two uncovered detections are `bullshit`/`shit`, ordinary words, unchanged), raw covered 10 → 27, detection 29/33 both, final FP 0 both, worst final margin -0.842 → -0.263 (the `shit`); censored **22.7 s → 44.2 s** (~+0.8 s per F-word: a typical F-word cut goes ~0.8 → ~1.55 s). Original manifest: every row identical, 10/11 covered, censored 10.583 s before and after (no priority words in it). **For X04:** Smart Cut re-merges survivors through `HitMerger` after a rejection, which pads already-padded windows again (pre-existing, asserted by `WhenSmartCutRejectsAHit.ReMergesTheSurvivors`); with priority words that second pass adds 0.25/0.5 s more. The 1.05 s guard shifts the Playback Gate's covered edge by 0.05 s; nothing in `extension/` assumes 1 s. README/ADR should mention that F-words are cut wider (~1.5 s). +94 tests (3611 passing, 43 skipped). |
| X04 | Throughput + docs | ✅ | `task/X04-throughput-docs` | `08d84e2`, `7aa6fed`, `2a84148` + the docs commit carrying this row | **Measured** (RTX 3080 Ti, large-v3-turbo, CUDA, Release; a 10-minute speech-dense file built from the fixtures, 27 windows, through the real HTTP API with `Watch:DevFileProvider` so no yt-dlp is in the figures, plus a small engine harness for per-window times). **Pass off:** 0.69 s median per window, 30 s of Coverage ahead at **3.8 s**, whole file 22.3 s, 30× real time. **Pass on, as X03 left it:** 4.44 s per window (6.4×), first play **11.6 s**, whole file 135.8 s, 4.4× real time. **Pass on, after this task's two mitigations:** **2.83 s** per window (4.1×), first play **8.4 s**, whole file 90.0 s, **7.5×** real time; the crosstalk evaluator run went 84.5 s → 47.3 s and the original 18.3 s → 11.1 s. So a first view of a real video costs about 4.5 s more than [ADR-0007](adr/0007-web-video-two-streams.md#measurements-after-w17)'s 9.6 s, and Watch still outruns a viewer 7×. **Mitigations (both exact - nothing heard changes):** (1) `PriorityWindows.Plan(windowSeconds, keepFrom, keepTo)` leaves out sub-windows whose share lies wholly outside the window's share (tolerance 0.01 s for the two millisecond roundings in stitching) - one of eleven mid-file, more in a last window pulled back to end with the file; `WindowedAudio` passes the window's own share. (2) The sub-windows are heard in the language the primary hearing reported: `IWindowListener.HearAsync(samples, language, ct)` now returns `WindowHearing(Result, Language)`, `ProcessorListener` calls Whisper.net's `ChangeLanguage` when what it is asked for differs from what it was built with (`Transcription:Language`, else `auto`), and `WindowedAudio` gives the prompted listener the primary's language (null = as built). Detecting the language costs whisper.cpp a second encoder pass **per sub-window**; 28 s is the better sample anyway. Checked by stitching all 27 windows before and after: identical words (2083) and identical priority words (75), and both manifests unchanged. **Rejected:** reducing whisper.cpp's audio context for the 5 s sub-windows (tried: decoding became erratic, 2.1–8.4 s per window, worse on average); deferring the sub-windows until the primary windows near the playhead are done (Coverage would be claimed before the priority words are known - the viewer would hear exactly what the pass exists to catch). **VRAM** (nvidia-smi, whole card, 1.8 GB of it the desktop): 3.6 GB model resident and nothing open, **4.2 GB peak transcribing, and the same 4.2 GB with a Watch Session and a batch Job open at once** (four whisper states) - about 2.4 GB for FoulFilterNet on the 12 GB card. **Smart Cut double padding: fixed.** `HitMerger.Rejoin` (static) merges already-padded windows without padding them, and `MediaPipeline.RefineAsync` calls it after a rejection; `WhenSmartCutRejectsAHit` now asserts 0.85 s where it asserted 0.70 s (the second 0.15 s of pre-roll was never intended, and for a priority word it was 0.75 s). Only Smart Cut jobs with at least one rejection are affected. **Docs:** README (new "The Priority Word Pass" section - list, config keys, that F-words are cut ~1.5 s wide, the cost, the launch profile's turbo; the first-view table gains a pass on/off table; config table gains `Transcription:PriorityPass` / `PriorityWordsPath`; skipped-test counts 41 → 43 and GPU 16 → 18 transcription tests), CONTEXT.md (Priority Word Pass and Priority Word List entries, padding-once note on Hit), new [ADR-0008](adr/0008-crosstalk-priority-word-pass.md) with the evidence, decision, measurement tables and rejected options, docs/README.md index (ADR-0008 and 05-crosstalk-plan.md), this file. **Final evaluation** (turbo, CUDA, the user's Bad Words List, transcripts fresh): crosstalk **29/33 detected, 27/33 covered (every detected F-word), 0 final false positives, 44.228 s censored**; original manifest **10/11 detected, 10/11 covered, 1 planted-innocent final hit, 10.583 s censored** - both identical to X03. Tests 3629 passing, 43 skipped (+18 over X03: 8 `PriorityWindows.Plan` share cases, 4 in `PriorityPassTests` (one skipped sub-window, three language), 6 `HitMerger.Rejoin`); all 28 GPU tests pass with `RUN_GPU_TESTS=1 FOULFILTER_MODEL_DIR=F:/SourceCode/FoulFilterNet/models` (the worktree has no `models/` of its own). `extension/` untouched. |
| X05 | Configurable priority tuning | ✅ | `task/X05-configurable-priority-tuning` | `53e74de`, `104047e` + the docs commit carrying this row | The five numbers X02/X03 measured are now bound from the `Transcription` section, with those values as defaults, so behaviour out of the box is unchanged: `PriorityPaddingPre` (0.25 s), `PriorityPaddingPost` (0.5 s), `PriorityMinimumCutSeconds` (0.8 s), `PrioritySubWindowSeconds` (5 s), `PrioritySubWindowStepSeconds` (2.5 s), all in `ConfigurationKeys` and listed in `appsettings.json`. **New types:** Transcription `PrioritySubWindows` (record: `DefaultLengthSeconds`/`DefaultStepSeconds`/`ShareToleranceSeconds`, `Default`, `Plan(windowSeconds)` and `Plan(windowSeconds, keepFrom, keepTo)` — moved off `PriorityWindows`, which keeps `Stitch`/`Merge`) and `PriorityTuning` (`Padding`, `MinimumCutSeconds`, `SubWindows`, `Default`, `ForOptions(options)`, `PaddingFor(list)`). `PriorityPass` gained an optional `subWindows`; `WhisperNetEngine` reads it from its options (so a bad layout throws when the engine is built). Web, CLI and Evaluation register `PriorityTuning` and build the one `CutPadding` from it; Web and the CLI resolve it right after the host is built, so a nonsense value is a startup failure naming the key (verified on all three hosts). **Zero or omitted = the shipped default** (a missing key binds as 0 and there is no telling them apart; zero padding is what `PriorityPass=false` is for); negative, NaN, infinite or a step longer than a sub-window throws `InvalidOperationException` with the key, the offending value and the default in the message. **The Watch Coverage guard needed no change** — X03's `WatchProgress.GuardSecondsFor(padding)` = `max(1 s, minimum + pre)` already derived it from the registered `CutPadding`, and `AddWatch` takes the host's; new tests move the padding and assert the guard and the trimmed Coverage edge move with it (0.5 pre + 2.0 minimum → guard 2.5 s, edge 25 → 22.5 s). Non-priority `HitPadding.Default` stays a constant. **Measured** (turbo, CUDA, Release, user's list): defaults unchanged — crosstalk **29/33 detected, 27/33 covered, 0 false positives, 44.228 s censored** (41.6 s run) and original **10/11 detected, 10/11 covered, 10.583 s censored**, both identical to X04. Non-default runs prove the wiring: `Transcription__PriorityPaddingPre=0.5 __PriorityPaddingPost=1.0 __PriorityMinimumCutSeconds=2.0` → censored **94.998 s** (detection and coverage unchanged, as expected); `__PrioritySubWindowSeconds=10 __PrioritySubWindowStepSeconds=5` → run 41.6 → **32.2 s** but detection **29 → 20/33** and covered **27 → 18/33**, which is the speed-against-detection trade the README now warns about. **Docs:** README config table (five rows) and the Priority Word Pass section (the keys, the zero rule, the startup failure, a block-quote warning that the sub-window values trade speed against detection and that the shipped ones are ADR-0008's), an "As built (X05)" section in 05-crosstalk-plan.md (the old "Constants, not configuration" bullet is marked superseded), ADR-0008 decision point 6 plus a consequence carrying the 10 s/5 s measurement, and this file. Tests 3701 passing, 43 skipped (+72). |
| X06 | Tighter priority minimum | ✅ | `task/X06-tighter-priority-minimum` | the commit carrying this row | **Why:** the user found priority (F-word) cuts too wide to listen to and asked for the minimum ~20% tighter. `CutPadding.DefaultPriorityMinimumSeconds` 0.8 → **0.64 s** (and `appsettings.json`); padding stays 0.25/0.5, so a typical F-word cut goes ~1.55 → ~1.4 s and a 10 ms Hit's reach 1.05 → 0.89 s, which is now inside Watch's 1 s default guard (Coverage edge back to the ordinary 1 s; the trimmed-by-reach behaviour is still tested with a 2.0 s minimum). Evaluation's `PriorityScoring.Padding` is pinned to X03's 0.8 s so its scoring facts still show the covered worst case. **Measured** (turbo, CUDA, Release, user's list, fresh transcripts): crosstalk **29/33 detected, 26/33 covered (was 27), 0 false positives, 40.328 s censored (was 44.228)**; the one lost is `ct_edge_0_1000ms`, the X03 worst case, now 0.112 s uncovered at its start (3.280 vs truth 3.168) - X03 predicted this (0.75 s already missed it). Original **10/11 detected, 10/11 covered, 10.583 s censored**, unchanged (no priority words). `Transcription:PriorityMinimumCutSeconds=0.8` restores the old trade. Tests 3768 passing, 43 skipped (11 expectations moved, none added). |

## Book tasks

| Task | Description | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| B01 | `foulfilter-books`: censor a folder of EPUBs | ✅ | `task/B01-epub-filter` | the commit carrying this row | New `Books` + `Books.Tests` projects (added to the slnx at the user's request). `TextMatcher` matches prose, `MarkupCensor` edits (X)HTML/XML, `EpubFilter` rewrites the zip, `BookFolderRunner` runs a folder and writes `near-misses.txt`. Domain gained `Tokenizer.TokenSpans`, Pipeline `DataLocations.PartialWordsPath`. **Traps it handles:** curly apostrophes (the tokenizer splits on them, so they are straightened, then quote marks trimmed and `'s` falls back to the stem); drop caps split by inline tags; entities; soft hyphens; files named `.epub` that are really RAR archives; DRM-encrypted chapters are refused rather than passed through looking censored. **Scanned, not parsed:** XML parsing rejects HTML entities, and reserializing reformats markup. **Measured** on the eight Dungeon Crawler Carl books: 3307 masks, 78 distinct near misses; an independent Python scan found 0 exact list words and 0 occurrences of the partial word left in the visible text, 0 tag changes, and only censorable entries differing. **Rejected:** masking every word containing a listed word: the near-miss report shows `cockpit` and `cockroach` would go, hence the opt-in Partial Word file. **Not covered:** text in images and in `alt`/`title` attributes. Tests 3747 passing, 43 skipped (+46). **`dotnet test` reports "Zero tests ran" (exit 5) in the session that did this, on an untouched `main` too; cause not found.** The counts come from running each test project's `.exe` directly. |

## Toggle, container and Doorman tasks (docs/06-doorman-plan.md)

Doorman is its own repository at `F:\SourceCode\Doorman`; its rows are kept here
so the whole feature reads in one place.

| Task | Description | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| D01 | Extension on/off toggle, quiet when off | ✅ | `task/D01-extension-toggle` | the commit carrying this row | **Built:** the existing `settings.enabled` (default on, so installs are unchanged) is now the switch. New `src/toggle.js` is its one home: `createToggle({store})` (`load`/`set`/`subscribe` to moves only), `switchView`, `popupStatus`, `globalBadge`, and `applyToggle`, which the service worker runs on every change (top-level `toggle.subscribe`) and at `onStartup`/`onInstalled` to set a global `OFF` badge for tabs that set none. Toolbar popup (`popup.html` + `src/popup.js`, `action.default_popup`): switch, one status line (the active tab's toolbar title when on, via `chrome.action.getTitle`; no `tabs` permission needed), Options link; it never calls the service. Under-player switch `src/player-switch.js`: first child of `ytd-watch-flexy #below`, right-aligned, closed shadow root, CSSOM styles, colours from YouTube's `--yt-spec-*` custom properties (inherit through the shadow root, so light/dark follow YouTube); content-app renders it on every sync from `derived.toggle`, which re-inserts it if YouTube drops it and so survives SPA navigation without its own observer; a host with our id that is not ours (left by a reloaded extension) is removed, so it never duplicates. Its click goes through `toggle.set`; both switches meet in `chrome.storage.onChanged`. **session.js:** moving the switch either way forgets the video like a navigation (view, Hits, errors, unfiltered, the heartbeat in flight; page and element audio kept), so off has nothing left to hold or complain with and a late reply is dropped, and on starts the current video afresh with an immediate heartbeat. Nothing acts until the settings are loaded (no hold, no overlay, empty badge, no switch, no audio attach): the defaults say on, so the old code paused and flashed "starting" on every page for a user who had switched off. Off opens the graph (`mode: open`, unity gain); a MediaElementSource cannot be detached, so open is the unmodified sound. **Watch Session when switched off: left to expire, not cancelled** — a `DELETE` is a service call, which off promises not to make (and it fails when FF is down); the server drops a working session after 2 min idle and keeps a complete one 30 min, which makes switching back on instant. **Considered and rejected (not built):** putting the switch inside YouTube's action-button row (`#top-level-buttons-computed`), rebuilt per video and moved between layouts; a MutationObserver to keep it in place (the per-sync re-render already does, at 4 Hz while playing; while paused and off it can be missing until the next play or navigation if YouTube removes it; not yet seen on real YouTube); cancelling the session on off. **Verified:** unit and wiring tests (fake DOM for the switch, the content-app harness for: no service messages at all while off over 60 s incl. seeks, heartbeats stop on switching off with FF down, failure overlay dropped and video plays on, no pause when starting off, graph opened mid-video, heartbeat at once and audio attached and filtering on switching back on, nothing before settings load); the real `player-switch.js` rendered in a scratch page in Chrome with light and dark `--yt-spec-*` values and clicked. **Not verified:** real YouTube in stock Chrome (the popup and the under-player placement on youtube.com need a person, as W16's checklist). Extension tests **2224 → 2336**. **For D04:** hook Doorman in `applyToggle` (worker side: only the worker may fetch); the popup is the place for its one-line note; `toggle.set` is what both switches call. **Follow-up (`fix/D01-switch-placement`):** on real YouTube the switch's own row pushed everything under the player down, so it now shares the title's row: absolute at the top right of `#below` (already `position: relative`), 28 px tall to centre on one line of the h1 (measured on youtube.com), and the title gets `padding-inline-end` of the switch's width + 12 px so a long title wraps before it; the padding is removed when the switch hides, leaves or is destroyed. Checked with a probe of the same box on a live watch page. Extension tests 2344. |
| D02 | FoulFilterNet container (GPU) + `/activity` | ✅ | `task/D02-container` | the commits carrying this row | **`GET /activity`** → `{"lastRequestUtc","busy"}` (camelCase per the plan, via `JsonPropertyName`; the rest of the API stays snake_case). `lastRequestUtc` = last request other than `/health`/`/activity` (exact paths, case-insensitive), touched at a request's start and end so a long upload/download counts while it lasts; startup time until then (`ActivityClock`, resolved at host build, on the DI `TimeProvider`). `busy` = any job `Queued`/`Processing`, or `WatchSessionManager.IsWorking`: a held session not terminal and not expired (heartbeated within `Watch:IdleTimeout`, 2 min). A retained `Complete` session is not busy - a viewer's heartbeats are requests, which keep `lastRequestUtc` fresh. Tests: 18 Web facts (red first: 15 failed with the endpoint unmapped), 6 Watch facts. **Container:** `Dockerfile` (sdk:10.0-noble → `nvidia/cuda:13.0.3-runtime-ubuntu24.04` + ASP.NET 10.0.16 copied from aspnet:10.0-noble, Ubuntu FFmpeg 6.1.1, yt-dlp_linux 2026.12.12, Deno 2.9.9), `.dockerignore`, `docker-compose.yml` (container `foulfilternet`, `restart: "no"`, `127.0.0.1:8000:8000`, network `foulfilter` with a fixed name, nvidia device reservation, `/models` bound read-only, `/data` bound to `%LOCALAPPDATA%\FoulFilterNet`, `Transcription__Device=Cuda`), `.env.example`. CUDA 13.0 because `libggml-cuda-whisper.so` says "Cuda compilation tools, release 13.0" and needs `libcudart`/`libcublas.so.13` (readelf); a newer 13.x image would demand a newer driver for nothing (host driver 610.88 = CUDA 13.3). **Measured** (Docker Desktop 27.4, WSL 2 engine; RTX 3080 Ti; `repeated_hits.mp3` uploaded with rescan, upload to completed, large-v3-turbo with the Priority Word Pass): build 285 s on the WSL 2 engine (483 s earlier on Hyper-V, slow apt mirror), image **5.55 GB** (2.1 GB content; /app 167 MB after pruning non-linux-x64 natives). Log: "Loading transcription model ... from /models/ggml-large-v3-turbo.bin, device preference Cuda" then "Transcription model ready on the Cuda runtime". Container **14.7 s cold / 4.6 s warm**; native Windows (same Release build, same file, same session) **24.0 s cold / 9.9 s warm**, 5 Hits both ways - one sample each, and the container was not slower. `/activity` showed `busy: true` during each job and `false` with the completion time after. GPU memory 3.2 GB before `up`, 5.0-5.2 GB with the model loaded, 3.5 GB after Doorman's `POST /off` (container exited 0). `docker compose up` adopted the `foulfilter` network Doorman had created with this project's labels, no error; Doorman's `/state` read `running`/`ready: true` (and said it was started outside Doorman), then `stopped` after `/off`. Left created and stopped, Doorman `desired: off`. **Trap found:** processes started from the Claude desktop app (an MSIX package) see a *virtualized* `%LOCALAPPDATA%\FoulFilterNet` merged with `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Local\FoulFilterNet`; Docker sees only the real folder. So a native run launched from an agent session can read a different `bad_words.txt` and transcript cache from the container's (they differed here). The container uses the real one, the one the user's own terminals use. **Rejected:** CUDA 13.5.1 (refuses drivers below 13.5); copying `global.json` into the build (it pins the host's feature band; the image tag pins the SDK); baking in the CLI (Doorman does not need it). **Build/tests:** first half of the session had no .NET 10 SDK and Docker on the Hyper-V engine (no GPU: `nvidia-container-cli: ... libnvidia-ml.so.1`); after the user installed SDK 10.0.405 and switched to WSL 2: `dotnet build -c Release` clean, `dotnet test -c Release` **3811 total, 3768 passed, 43 skipped, 0 failed**. |
| D03 | Doorman: launcher service and image | — | | | Lives in the Doorman repo |
| D04 | Extension toggle drives Doorman | ✅ | `task/D04-doorman-toggle` | the commits carrying this row | **Built:** new `src/doorman.js` (Doorman client: `state`/`on`/`off`, 20 s timeout because `POST /off` and `/state` block during a stop, never throws, strict on `desired`/`container`/`ready`), `src/launcher.js` (pure: the snapshot the worker keeps in `chrome.storage.local` key `launcher`, `isStarting`, `launcherHolds`, `adoption`, `optimisticStart`, `pollDelay`, the popup's `launcherLines`), `src/launcher-control.js` (the worker's logic: `switched` on a person's move → `POST /on` then poll `/state` 1 s ×20, 2 s ×20, then 5 s, 3 min cap; `POST /off`; `refresh` → read, store, adopt, follow). `applyToggle` hands every move to it; `background.js` builds it, reads Doorman at `onStartup`/`onInstalled` (adopting either way), on a `chrome.alarms` alarm every minute while on (new `alarms` permission: only an alarm wakes a stopped MV3 worker; created only when missing, as re-creating postpones it), and on `ff/launcher` (new protocol message, carries nothing, so a page cannot point the worker elsewhere). Settings `launcherUrl` (default `http://localhost:8001`, granted in `host_permissions`; others through the same optional-permission request as the server URL, both origins in one `permissions.request` since the gesture is spent by the first await) and `launcherEnabled` (default on). **Decided:** *Starting* = reachable, `desired: on`, not ready, container `starting` (or `running` but not answering `/health`); a stopped container with `desired: on` is a crash, not starting, so nothing waits for ever. While starting, a tab sends no heartbeats and the gate holds with its existing `starting` reason (no second gate); the overlay, not the under-player switch, says *FoulFilterNet is starting* (the hold shows it already, in the player; the switch stays a plain On/Off); badge `…`. Entering/leaving the wait forgets errors and the heartbeat in flight; on ready the first heartbeat goes at once. The worker writes an optimistic *starting* snapshot before `POST /on` (≈1 s) when Doorman was reachable with a container last time, so a tab switched on does not heartbeat a closed port first; never when it was unreachable, so a native set-up loses no time. Adoption: `desired: off` + `stopped` → extension Off (idle stop, Doorman's page); `desired: off` + running = started by hand, left alone; `missing`/`error`/unreachable never change the switch; `desired: on` with the extension off is adopted only at startup, otherwise the extension's Off stands until a person moves a switch (the popup notes the service is still running). User vs sync: an adopted change is marked in the worker just before it is written and consumed by the storage listener, so it calls nothing (no `POST /off` loop); the mark expires after 5 s. A person's move bumps an epoch and a `/state` answer started before it is dropped, so an alarm's stale "off" cannot undo a fresh On. Tabs ask the worker to read Doorman (`ff/launcher`) on each watch page and every 5 s while waiting (wakes a worker MV3 stopped mid-start). Popup: status (Off / *Starting FoulFilter…* / the tab's title), *FoulFilterNet is ready. Will stop after 1 h idle at HH:MM* (local, from `idleStopAt`; 1 h is Doorman's default, not read from it), one note line (unreachable, missing, error, crash exit code, started by hand). **Rejected:** showing *starting* on the under-player switch (duplicates the overlay); heartbeating through the start and tolerating refusals (a refusal with no view yet shows the failure overlay at once, and it would mean special-casing errors rather than reusing the `starting` hold); a `setInterval` in the worker for the periodic check (dies with the worker); recognising sync-from-Doorman by comparing the stored `desired` (wrong for a container started by hand). **Verified:** unit tests for every module above (fake Doorman, storage, alarms; the content-app harness for: no heartbeats and a calm overlay for 60 s of starting with the service down, a failure overlay replaced when the start begins, heartbeat at once and filtering on ready, asks/nudges counted, nothing sent while off or with launcher control off). **Live** (Node, the extension's own `launcher-control.js` + `doorman.js` against the running Doorman with `Origin: chrome-extension://test`): startup read `off/stopped`; On → optimistic starting → `POST /on` → `starting` ("Waiting for FoulFilterNet to answer /health (loading the model).", `idleStopAt` set) → `running`/`ready: true` at 2.4 s; `http://localhost:8000/health` 200 `{"status":"ok"}`; Off → `POST /off` → `off/stopped` at 3.0 s; calls were exactly `GET /state, POST /on, GET /state, POST /off`. A POST with `Origin: https://www.youtube.com` got 403. An unreachable launcher URL gave the one-line note and no adoption. Left Doorman `desired: off`, container exited (0). **Not verified:** real Chrome (the popup, the alarm, the storage round trip, the overlay on youtube.com) and a real idle stop (an hour). Extension tests **2344 → 2570**. |
| D05 | Start with Windows, end to end | WIP | `main` | the commit carrying this row | **Done:** Docker Desktop set to start at sign-in (2026-12-16): the HKCU `Run` value `Docker Desktop` (what its own setting writes) plus `"AutoStart": true` in `%APPDATA%\Docker\settings-store.json`, written from the user's own terminal because the Claude desktop app's processes see a private copy of HKCU. `doorman` is `restart: unless-stopped`; `foulfilternet` is `restart: no` and stopped. **Still to do, by hand:** a Windows restart showing Doorman answering on :8001 with no one starting it, and the Chrome checklist in the D04 row. |
| D06 | The under-player switch on a row of its own | ✅ | `task/D06-switch-own-row` | the commit carrying this row | **Why:** the user reported (2026-12-21) that in a large window YouTube's view count laid out over the switch; a small window was fine. D01 had placed it absolute at the top right of `#below`, sharing the title's row with end padding on the title, and nothing absolute follows YouTube's reflows. **Built:** `src/player-switch.js`'s host is now `position: static`, flex, left-aligned, 4 px under it: its own row above the title, so YouTube's layout moves it at every width. The title padding (`TITLE_SELECTOR`, `clearTitle`) is gone. **Rejected:** watching YouTube's layout (ResizeObserver) to re-place an absolute switch: it chases YouTube's markup, which shifts by layout. **Cost:** everything under the player sits one short row lower, which the user chose. Extension tests: 2571 passing (9 title-padding tests removed, 4 placement tests added). Not yet checked by eye in Chrome at both widths |
| D07 | "Play now" keeps filtering and catches up; a status dot by the switch | ✅ | `task/D07-play-now-catches-up` | the commit carrying this row | **Why:** the user asked (2026-12-21) whether "Watch unfiltered" keeps loading and starts muting once it catches up. It did not: it stopped the heartbeats and opened the graph, so the server dropped the session after its 2 min idle timeout and nothing was censored for the rest of the video. **Built:** `session.js`: after the click heartbeats go on and the censor mode stays `filter` (an ad still opens, no element still mutes); the gate still lets go. Every Hit heard so far is censored, and an unheard stretch plays as it is until the server, which already schedules from the playhead, catches up. The badge says `»` (amber, "catching up") while the playhead is outside the Coverage, `✓` once inside it, and `!` for a failed or unsupported video. New `toggle.status` (`off`/`idle`/`preparing`/`problem`/`filtering`/`catching-up`), drawn by `player-switch.js` as an 8 px dot after the switch (colours from `toggle.js`'s `statusView`, matching the badge; pulsing through `element.animate`, not a CSP-refusable @keyframes, while preparing or catching up) and added to the switch tooltip. The button is now **Play now**, with a tooltip saying the filter catches up; options, both READMEs and checklist row 16 reworded. Identifiers keep the old `unfiltered` name to keep the diff small (session.js "Decided (D07)" says so). Extension tests: 2602 passing. **Not checked in Chrome yet**: checklist row 16 is the test, ideally with an uncached video and a seek well past the Coverage |
| D08 | A swear count beside the status dot | ✅ | `task/D08-swear-counter` | the commit carrying this row | **Why:** the user asked (2026-12-22) for a swear counter next to the D07 status light. **Extension only:** the snapshot already serves every Hit, padded and merged as the batch pipeline does it, so a Hit is one bleep or mute; no server change. **Built:** `session.js` derives `toggle.count` = `{found, played, complete}` from the Hits held (`found` = all of them, in Coverage or not, as all are censored; `played` = those whose end the playhead has passed, offsetMs ignored; `complete` = the view is `complete`), or null - hidden - before the first answer (a "0" then would claim the video clean), when off, away from a watch page, during an ad, and for a failed or unsupported video; "Decided (D08)" there says so. `toggle.js` `countView` words it: the number, capped at `999+`, and one tooltip/aria-label ("FoulFilter censors 12 swears found so far (more may come as it listens ahead), 3 already censored." / "... 12 swears in this video, ..." once complete / "no swearing found so far"). `player-switch.js` draws it as a small rounded pill after the dot (11 px tabular digits, `--yt-spec-text-secondary` on `--yt-spec-10-percent-layer`, so it follows the light and dark themes as the switch does; important CSSOM styles), touched only when its text or tooltip changes, `role="status"` with `aria-live="off"` so a screen reader can read it without every Hit found ahead being announced. **Rejected:** "3/12" in the pill - under a video it reads as a page count or a rating, so played is in the tooltip only. The count can fall by one when a Hit outside Coverage merges with its neighbour once heard; accepted as honest. README paragraph added. Extension tests: 2640 passing (+38). **Not checked in Chrome**: no browser could load the extension in this task |
| D09 | A video plays at once while the filter gets ready | ✅ | `task/D09-play-while-preparing` | the commit carrying this row | **Why:** the user asked (2026-12-29) for the video just to play when FoulFilter is on, with filtering starting whenever the service has booted. **Built:** a new setting `holdUntilReady`, default **false**, so existing installs change too (a stored settings object without it reads as the default). Off is D07's "Play now" for every video: `gateInput` says `unfiltered`, so nothing is held before the first answer, through Doorman's start, after a seek past Coverage or on a failure, while heartbeats and `filter` mode go on. On is the old behaviour exactly. **Failures:** with no overlay, a service that was down would have read "catching up" for ever, so an error where the playhead is not heard is now `problem`/`!`, and the badge title (which the popup shows) carries the overlay's title and advice; this also fixes `✓` being shown after Play now when the page's audio could not be routed. **Kept:** a suspended AudioContext still holds, because the video would play in silence. **Cost, accepted by the request:** swearing before the filter catches up is heard. The harness turns the hold on, since it measures it. The Stremio script is unchanged and still holds. Extension tests: 2843 passing. **Not checked in Chrome** (checklist row 18) |

## Long media tasks (docs/08-long-media-plan.md)

| Task | Description | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| L01 | Hear the playhead from the analysis WAV as it is written | ✅ | `task/L01-growing-wav` | the commit carrying this row | **A viewer who opens the 7 h 5 min video at 27:38 now has the playhead's window heard 8.7 s after the download, down from 70.6 s; 30 s of Coverage ahead in 12.9 s, down from 74.1 s.** Measured offline on this machine (RTX 3080 Ti, large-v3-turbo, Priority Word Pass on, cold model, the real `WatchSession` + `FFmpegAudioPreparer` + `WhisperNetEngine`, the downloaded `audio.webm` of `1FnyNfSdzEE` behind a source claiming yt-dlp's 25,513 s, timed from `Start()`, so yt-dlp's 29 s download is not in it): playhead 1658 s, before (`main` 32ea19a) Transcribing at 66.7/66.5 s, playhead window 70.6/70.6 s, 30 s ahead 74.2/74.1 s (two runs); after (three runs) hearing starts at 4.20–4.35 s with 1,704–1,720 s written, playhead window 8.65–8.92 s, 30 s ahead 12.65–12.94 s. The rest of each figure is one window with the pass (~4.5 s incl. building the processors). Playhead 0: before (head) playhead window 5.74 s, 30 s ahead 9.26 s; after 5.01/5.25 s and 8.56/8.77 s (the cold model load, ~1.7 s, gates both). **What changed.** The whole `PadStartAsync(…, 0)` conversion is written to `<session scratch>/analysis.wav`, and while FFmpeg writes it the session opens it as growing audio planned for yt-dlp's duration; each time round, `TranscriptionWindows.HearableWhileWriting(written, claimed)` (= `FixedPrefixCount(min(written, claimed))`: fully written **and** fixed; capped by the claim because the provisional plan's own last two windows depend on it) bounds what `WindowScheduler` may pick, the playhead first as usual; when nothing the viewer needs is on disk it looks again every `WatchSession.GrowthPollInterval` (50 ms, real time racing the conversion, not the session's `TimeProvider`, which tests fake for throughput). Progress starts (state Transcribing, provisional plan) only once a window the viewer needs is written, exactly as the head did; when the conversion ends the growing audio is closed, the finished WAV opened and `WithPlan` swaps the real plan in (one revision). Only when the preparer is `IGrowingAudioPreparer`, the engine `IGrowingAudioEngine`, yt-dlp gave a duration and `FixedPrefixCount(claimed) > 0`; otherwise `PadStartAsync` and wait, as before. Cancellation/cleanup unchanged on every outcome: the conversion is cancelled and awaited, the audio disposed, then the WAV (named before it exists, so deleted even if the conversion failed) and the scratch dir deleted before `Completion`. **Windows file sharing, checked first:** FFmpeg 7.1.1's output can be opened while it writes with `FileShare.ReadWrite` (not with `FileShare.Read`: refused, it holds write access); its header carries `0xFFFFFFFF` RIFF and data sizes until close, data starts at byte 78 behind a `LIST` chunk, and the file grew ~490 s of 16 kHz audio per second from this Opus. **Contract changes (additive, approved for this task; no existing signature changed).** Transcription: new `IGrowingAudioEngine.OpenGrowingAsync(wavPath, plannedSeconds, priority, ct)` → `IGrowingAnalysisAudio?` (null = no file or header not all on disk yet, ask again; looks for the header **before** acquiring the model, so polling costs a file open) and `IGrowingAnalysisAudio : IAnalysisAudio { double WrittenSeconds }` (re-measured per read; a window not wholly written throws `InvalidOperationException`). `WhisperNetEngine` implements it; `WindowedAudio` implements `IGrowingAnalysisAudio` (finished audio: `WrittenSeconds == DurationSeconds`); `AnalysisWav.OpenGrowingAsync` (scans the chunks for `data` itself, then hands the header bytes to Whisper.net's `WaveParser` over a `MemoryStream`, since `File.OpenRead` cannot share with FFmpeg; written frames = (file length − data start) / frame size, whole frames only) and `AnalysisWav.WrittenSeconds`. Domain: `IAudioHeadPreparer` **replaced** by `IGrowingAudioPreparer.ConvertToAsync(audioPath, outputPath, ct)` (exactly `BuildPadArguments(audio, 0, output)`, makes the directory, deletes a failed render); `FFmpegAudioPreparer` implements it. Watch: `WatchSessionServices` lost its `HeadSeconds` parameter, `WatchOptions` lost `HeadSeconds`/`DefaultHeadSeconds`; new public `WatchSession.AnalysisWavName`, `GrowthPollInterval`. **The head is removed** (`IAudioHeadPreparer`, `ConvertHeadAsync`, `BuildHeadArguments`, `Watch:HeadSeconds` in appsettings, the launch profile, README and native-crash-trace.md, whose `session.head.open` step is now `session.growing.open`). Evidence: on the 7 h file the 120 s head conversion took 287–312 ms (3 runs), while the growing WAV held window 0 fixed (> 50 s) at 165–171 ms and the head's whole 120 s at 295–313 ms; and at playhead 0 the session is no slower without it (above). The growing file is the head, generalised: it holds the head's four windows by the time the head's own conversion would have finished, and keeps going. **Narrowed:** a video yt-dlp gives no duration for now waits for the whole file (the head heard its first four windows). That includes `DevFileAudioSource` (it reports none), whose W16 harness files convert in a fraction of a second anyway. Re-planning a growing unknown-length file with repeated `WithPlan` calls was considered and rejected: a revision every few polls for a case YouTube does not produce. **Tried and rejected** (before this task, see docs/08): an input seek (`-ss` before `-i`, 0.29 s) is 128 samples (8 ms) late on this Opus, so the user chose exactness. **Tests** (+49 .NET): Transcription — `HearableWhileWriting` (values incl. 1700/1700.001 s of 25,513 → 75/76, the 27:38 window, cap at the claim, fully-written and same-in-every-longer-plan sweeps, bad lengths); `AnalysisWav` growing (placeholder header + a live writer, written measured from length, whole frames only, a window ending on the last written frame, one frame short refused, refused then read once written, no-file/empty/half-header → null, not-a-WAV and non-16-bit refused); **real FFmpeg**: 300 s of Opus/WebM converted with `ConvertToAsync`, windows 0–2 read while FFmpeg was still writing are sample-identical to the finished file's; engine (`OpenGrowingAsync` null without loading a model, model load once the header is there, file released when the load fails); `WindowedAudio` growing; GPU test now hears windows from an 80 s-written growing WAV and gets the finished file's words and segments (passes). Media — `ConvertToAsync` args/dir/failure, and with the real FFmpeg byte-identical to `PadStartAsync` for Opus/AAC/MP3/PCM and readable mid-write. Watch — `WatchSessionHeadTests` became `WatchSessionGrowingTests` (fakes: `FakePreparer : IGrowingAudioPreparer`, `GrowingFakeEngine`, a fake growing audio that throws on any window not hearable, `Harness.Growing`): playhead 0, **starting past what is written** (nothing heard and Preparing until written, then 6 first and wrapping back, only 7–8 from the finished file), seeking past what is written, finished mid-window, header late, conversion ending before the header, no duration, claim too short, preparer or engine without growing, cancel while hearing, cancel while waiting, conversion failure, engine failure, and the manager. `dotnet test -c Release`: 3893 passing, 43 skipped (3844 before); with `RUN_GPU_TESTS=1` 3921 passing, 15 skipped (all 28 GPU tests pass) |
| L02 | A long file job resumes and reports per window | ✅ | `task/L02-resume-windows` | the commit carrying this row | **A file job saves every window as it is heard and a rerun hears only the missing ones; the transcribing stage reports after every window.** Measured on this machine (RTX 3080 Ti, large-v3-turbo, Priority Word Pass on, CLI `--no_edit`, a 25 min cut of `1FnyNfSdzEE`'s `audio.webm`, 69 windows): uninterrupted 242.6 s; killed hard (`taskkill /F`, not a cancel) after window 34 at 141.7 s with 34 windows on disk; the rerun said `Resuming: 34 of 69 windows already heard` at 22%, heard the other 35 and finished in 149.6 s (the model load and the whole conversion are paid again; 242.6 s over 69 windows is ~3.5 s a window with every overhead in), left no windows behind, and **its transcript file was byte-identical to the uninterrupted run's**. The first estimate (`Window 1 of 69 heard, about 4 min left`) matched the ~4 min the windows took. **What changed.** `WhisperTranscriber` (via the new `IJournaledTranscriber`) opens the analysis WAV, tells an `IWindowJournal` the `WindowPass` (hearing key, offset, duration, plan), gets back the windows already heard, hears the rest in order and records each, then stitches exactly as before (resumed windows are stitched like heard ones; a Rescan's windows are saved on the padded timeline and only the stitched whole is rebased). `MediaPipeline` uses it when the transcriber offers it, the plain calls otherwise, with a `PipelineJournal` per pass: it loads/saves through `WindowStore` and reports `transcribing` checkpoints - `Hearing n windows` or `Resuming: k of n windows already heard`, then `Window i of n heard, about 1 h 23 min left` (`less than a minute left`; nothing after the last) - at `5 + 35·i/n` for the first pass and `42 + 7·i/n` for the Rescan's (`Rescan window i of n heard`), so the stage table's 5/40/42/50 checkpoints are unchanged; with a Rescan to follow, the first pass's estimate counts the second pass's windows too. The estimate is the average of windows heard in this run (resumed ones excluded) times the windows left, on an injected `TimeProvider`. The CLI prints `  [ 22%] transcribing Window 35 of 69 heard, about 2 min left`; the upload page shows `transcribing — Window 35 of 69 heard, about 2 min left` (both render `JobProgress.Detail` as is, so nothing changed there). **Where and how.** `<transcript dir>/windows/{digest}_o{offset ms}_{first 16 hex of SHA-256(key)}/{index}.json`, each `{key, index, segments, words}` written to `.json.writing` and moved into place; a subfolder because `TranscriptStore` lists its entries as top-level `*.json` starting with the digest. **The key** (`WindowStore.KeyFor`): `version={Transcript.CurrentVersion};file={md5 digest};offset={offset:R};{hearing key};plan={duration:R}/{count}/{SHA-256 of every window's Start,End,KeepFrom,KeepTo}`; the hearing key (`WhisperNetEngine.HearingKey`) is `model={Model};language={Language}` plus `;priority=off`, or `;priority=on;sub={sub-window length:R}/{step:R};words={SHA-256 of the prompt, i.e. the whole Priority Word List}`. Left out deliberately: priority padding and minimum cut (they shape cuts, not hearing), the device and the weights' folder. A window is used only if its file's whole key equals the pass's and its index is in the plan; unreadable, other-key, out-of-plan and `.writing` files are heard again. Starting a pass deletes that file's folders for the same offset under other keys (they can never resume); the other pass's folder stays (same unfinished job). `WindowStore.Clear(digest)` deletes every folder for the file, and `windows/` once empty, right after `TranscriptStore.SaveAsync`. Saved windows are resumed by a `--rescan` job too: they exist only while a transcript is unfinished, and Rescan only declines a finished one. An engine with no `IHearingKey` gets progress but no saving. **`Transcript.CurrentVersion` not bumped:** what is heard and what a transcript means are unchanged; it is part of the window key, so a later bump also retires saved windows. **Contract changes (additive; no existing signature changed).** Transcription: `WindowPass` record, `IWindowJournal { BeginAsync(pass, ct) → IReadOnlyDictionary<int, TranscriptionResult>; RecordAsync(index, heard, ct) }`, `IJournaledTranscriber.TranscribeAsync(audioPath, offsetSeconds, journal, ct)` (implemented by `WhisperTranscriber` and `ReleasePolicyTranscriber`, which forwards or falls back to the plain calls), `IHearingKey.HearingKey` (implemented by `WhisperNetEngine`). Pipeline: `WindowStore` (`FolderName`, `For`, `KeyFor`, `Clear`), `SavedWindows` (`Key`, `DirectoryPath`, `LoadAsync`, `SaveAsync`), `TranscriptionProgress` (`Percent`, `TimeLeft`), and `MediaPipeline`'s constructor gained a trailing optional `TimeProvider? timeProvider`. README's data-directory paragraph says what `transcripts/windows/` is. **Evaluations** (fresh `--work`, large-v3-turbo): crosstalk **29/33 detected, 26/33 covered, 0 FP, 40.328 s** - as recorded. Original: **11/11 detected, 11/11 covered, 2 FP (1 expected), 11.383 s** - not AGENTS.md's 10/11, 10/11, 10.583 s, but `main` at a8445b8 gives exactly the same today (re-run in a worktree: raw words and final hits identical to this branch's in the JSON report; the extra FP is a `damn` heard in `audiobook.m4b`, which has no plant). Every original fixture is one window, so it never exercises resume; the recorded original figures look stale and want re-recording, which this task did not do. **Tried and rejected:** spreading a Rescan job's two passes across 5-40 (and moving the 40/42 checkpoints) - it reads better but changes the stage table the front end and its tests treat as a contract, so the per-pass estimate carries both passes instead; keying windows by the configuration file or the whole `TranscriptionOptions` - padding changes would needlessly discard hours of hearing; putting window files beside the transcripts - `TranscriptStore.FindAsync` would read them. **Tests** (+99 .NET): Transcription - journaled transcriber (hears only windows the journal lacks, records each in order, pass carries key/offset/duration/plan, result equals an uninterrupted stitch, no key without `IHearingKey`, Rescan saves padded and rebases, cancel mid-file records only finished windows), release policy forwarding and fallback, hearing key (stable; changes with model, language, pass off, words, sub-window length and step; ignores padding, weights' folder, and sub-window tuning with the pass off). Pipeline - `WindowStore` (exact round trip of non-round doubles, folder placement, no `.writing` left, invisible to `TranscriptStore`, key changes: model, tuning, Rescan offset, plan, file, version in key; stale same-pass folders deleted, other pass kept; bad files skipped; `Clear` scoped to the file, removes the empty folder), `TranscriptionProgress`, and through `MediaPipeline` + real `WhisperTranscriber` + a counting fake engine on a `FakeTimeProvider`: **cancelled at window 2 of 4 and rerun hears only 2-3 and saves the transcript an uninterrupted run saves**, windows deleted after the save, resume detail at 22%, estimate from this run's windows; **a changed hearing key hears all 4 again**; per-window percentages 5,5,13,22,31,40,40 with details; Rescan resumes both passes in its 42-49 band and its first-pass estimate counts both passes. `dotnet test -c Release`: 3992 passing, 43 skipped (3893 before) |
| L03 | The filtergraph as a script, and one mute filter | ✅ | `task/L03-filtergraph-script` | the commit carrying this row | **Any number of Hits now renders; a mute render of the 7 h 5 min audio costs what re-encoding it costs, whatever the Hit count.** Measured on this machine (`audio.webm` of `1FnyNfSdzEE`, 25,513 s Opus, rendered to `.webm`, synthetic 0.6 s Hits spread evenly; FFmpeg 7.1.1): re-encode with no filter **181.3 s**; before (per-Hit chain on the command line) 300 Hits **297.8 s** (308.1 s in a first, contended run), 593 Hits **1022.2 s** (contended by a build and a test run; the cost grows with Hits because every `volume` runs over the whole file), **594 Hits would not start** (`WinError 206`, the command line was 32,810 characters; 593 was 32,752); after (one filter, as a script) 300 Hits **181.5 s**, 593 Hits **181.3 s**, 2,000 Hits **180.1 s**. Old and new renders of 300 and of 593 Hits differ in 16 bytes, the two random 8-byte Matroska UIDs; the audio is byte-identical. **Script file.** `MediaEditor` writes the graph to `<scratch>/filtergraph-<guid>.txt` (UTF-8, no BOM) and passes the option and path in place of `-filter_complex <graph>`, on every path (audio silence/bleep/remove, video silence, bleep's track render); the file is deleted in a `finally`, so on success, FFmpeg failure and cancellation (tests for each). **Flag spelling:** no one spelling works everywhere, so the editor asks `ffmpeg -version` once per editor and `FilterScript.OptionFor` picks: a release below 7 (`6.1.1-3ubuntu5`, `n6.0`) gets `-filter_complex_script`; 7 and up, and any banner without a release number (git `N-…`, dated builds, unreadable) get `-/filter_complex`. Checked: 7.1.1 here takes `-/filter_complex` silently and prints "-filter_complex_script is deprecated"; the container image `foulfilternet:latest` (Ubuntu FFmpeg 6.1.1, run with `docker run --rm --entrypoint sh`) refuses `-/filter_complex` ("Unrecognized option '/filter_complex'") and takes `-filter_complex_script` with no warning, and rendered the new mute graph and the 2,000-Hit one; the yt-dlp git build on PATH (`N-125875-g5d4d3bdc61-20260731`) has **removed** `-filter_complex_script` ("Unrecognized option"), so the old spelling alone would have broken on a current build. The container's app itself was not rebuilt or run. **One mute filter** (the user's yes, 2026-12-21; mute only): `FilterGraph.Silence` is `volume='if(between(t,a,b)+between(t,c,d)+…,0,1)':eval=frame`, `Times.ToRepr` timestamps; `LabelSilence` wraps it as before (`[0:a]…[aout]`). Bleep keeps the Python's per-Hit chain as its muted base; bleep and remove graphs and their parity tests are unchanged. **Sample comparison:** old chain and new filter, rendered from the same WAV with non-aligned Hits, give identical files (7.1.1, 48 kHz and 16 kHz) and identical samples (6.1.1). **Correction to the plan:** neither graph is sample-exact at Hit edges. FFmpeg evaluates both once per decoded frame, at the frame's start, and mutes or keeps the whole frame: a Hit from 1.2345 s to 2.0 s in a 48 kHz WAV (4,096-sample frames on 7.1.1) was muted from 1.280 s to 2.048 s, leaving its first 45 ms audible and muting 48 ms past it. The frame size is the decoder's (WAV 4,096 samples on 7.1.1 but 2,048 on 6.1.1; MP3 1,152; Opus 960), so the edges move between FFmpeg versions too, identically for old and new graphs. The real-file test therefore pins "exactly the frames that start inside a Hit", to the sample. This is the Python's behaviour too; widening it (e.g. `between(t,a-nb_samples/sample_rate,b)` to mute any frame that overlaps a Hit) would change what is censored and is left for the user to decide. **Contract changes (additive).** Domain: `IMediaEditor` gained `CensorAudioAsync(…, outputPath, string scratchDirectory, ct)` and `CensorVideoAsync(…, outputPath, string scratchDirectory, ct)` as default interface methods forwarding to the originals; `MediaEditor` implements both, the originals using `Path.GetTempPath()`; it creates the directory if missing. `MediaPipeline` passes `JobRequest.ScratchDirectory`. Media: new `FilterScript` (`Option`, `LegacyOption`, `OptionFor`). `FilterGraph.Silence`'s output changed (agreed). **Tests** (+48 .NET): `FilterGraph` silence string tests of the new form (replacing the parity ones; one filter for 2,000 Hits); `FilterScript.OptionFor` (7.1.1, 6.1.1, n6.0, 10.0, git, dated, empty); editor through a recording runner that answers `-version` and captures each script's content before it is deleted: whole commands for every method and path, script contents (bleep/remove exactly the Python graphs), script in the job's scratch directory, deleted after success/failure/cancellation, the 6.1.1 spelling, one version query per editor, temp folder without a scratch directory, scratch created; pipeline passes the job's scratch directory (and its matchers moved to the new overloads); **real FFmpeg**: a 16 kHz WAV of a never-zero tone muted at two Hits matches the frame mask sample for sample, is unchanged outside it, silences a Hit from its first frame boundary to the end of its last frame, leaves a mid-frame Hit start audible, and equals the legacy chain's render; 2,000 Hits render for mute, bleep and remove on a 4.5 s file (a 30 s file took 74 s for bleep alone: 2,000 tones mixed, cost is Hits × length). **E2E:** CLI `--censor_method silence` on `repeated_hits.mp3` (transcript reused from the cache): 5 Hits, output 11.016 s, RMS -inf in all five Hit spans and about -19 dB between them, scratch left empty. `dotnet test -c Release`: 4040 passing, 43 skipped (3992 before). **Rejected:** writing the script beside the output like bleep's track (a crash would leave it beside the user's file); a fixed `-filter_complex_script` (deprecated on 7, removed on current git builds); a fixed `-/filter_complex` (breaks the container); a configuration key for the spelling (the version answers it); sample-exact muting with `aeval` (a per-sample expression, far too slow on 7 h) |
| L04 | FFmpeg 9.1 everywhere, and a mute sum 9.1 accepts | ✅ | `task/L04-container-ffmpeg` | the commit carrying this row | **Why:** the user asked (2026-12-21) to update every FFmpeg after L03 found three versions spelling the script option three ways. **Host:** `C:\ProgramFiles\ffmpeg` is now gyan.dev `9.1-full_build` (SHA-256 checked against gyan.dev's); 7.1.1 kept at `C:\ProgramFiles\ffmpeg-7.1.1`. The FFmpeg beside yt-dlp is winget `yt-dlp.FFmpeg` N-129398 (2026-11-29); `C:\ProgramFiles\ffmpeg\bin` still comes first on PATH. **Container:** the Dockerfile drops Ubuntu's 6.1.1 for BtbN's static `ffmpeg-n${FFMPEG_BRANCH}-latest-linux64-gpl` (`ARG FFMPEG_BRANCH=9.1`, checked against the release's `checksums.sha256`); it reports `n9.1-55-g7b14643730-20261220`, which `FilterScript.OptionFor` reads as 9 → `-/filter_complex`. **Bug L03 left for 9.1:** 9.1 refuses a flat `a+b+…` volume expression of **100 or more** terms ("Error when evaluating the volume expression", exit -12; 99 renders; 7.1.1 took 2,000), so any mute job with 100+ Hits failed. `FilterGraph.Silence` now groups the sum as a balanced tree (`(a+b)+(c+d)`), so 2,000 Hits nest 11 deep; one and two Hits print as before. On 7.1.1 the tree and flat forms render byte-identical output (300 Hits); the container renders 2,000. Rejected: a `max(…)` tree (works too, but changes the expression's meaning for overlapping Hits for no gain). **Scores on 9.1:** crosstalk 29/33 detected, 26/33 covered, 0 FP, 40.328 s; original 11/11, 11/11, 2 FP (1 expected), 11.383 s, the same as on 7.1.1; AGENTS.md updated to these. |

## Flag and review tasks (docs/09-flag-review-plan.md)

| ID | Task | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| F00 | Plan, mockup, independent review | ✅ | `task/F00-flag-plan` | the commit carrying this row | **Why:** the user wants real, non-synthetic timing data, captured while watching. **Rejected first** (2026-12-25, scratch scripts, nothing checked in): finding cut edges from the waveform. Cutting at energy dips lost coverage at almost every setting (typical: crosstalk 27/29 → 21/29 of the detected swears, 25 ms tolerance), often taking the closure inside "ck" for the end; the safest trim-only setting saved 2%. Trusting DTW with ordinary padding when an F-word is at least 0.2 s long kept 22/22 on 24 connected-speech SAPI clips (24.1 → 16.2 s censored) but dropped crosstalk to 18/29, so length alone does not tell clean from muddy. SAPI's `SpeakProgress` positions need scaling by 16000/22050 for a 22.05 kHz file. |
| F01 | Flags on the server | ✅ | `task/F01-flag-server` | the commit carrying this row | **Built:** `src/FoulFilterNet.Web/Flags/` and `Endpoints/FlagEndpoints.cs`; the contract is [below](#f01-the-http-contract). `FlagStore` keeps records in memory behind one lock, and every change (note, review, finished capture) is applied to the record as it stands and flushed to disk first, so none loses another's fields and a capture that ends after its flag was deleted has nothing to write to. `FlagCapture` takes pending flags oldest first, one at a time; the queue is the store, so a restart picks them up. `FlagJudgement` works out `judge` for the page and again to check the review, so the two cannot disagree. `WatchAudioCache.TryCopyTo` (via `WatchSessionManager.TryCopyAudioTo`) and `FFmpegAudioClipper` (Media) are new. **Default region:** 5 s before, not the 15 s first planned: the user's choice, 2026-12-25. **The clip's time is counted in samples** (`asetpts=N/SR/TB` before the `atrim`), as the analysis WAV's is, and a clip holding the last window is cut with no end, because a container's length is only a claim; `video.duration` is then measured from the clip. FLAC is forced to 16-bit: FFmpeg would make 24-bit of a lossy source. **Analysis at capture** is whichever of the session, the saved Transcript and what was known at the click had heard most of the clip, so a session started afresh cannot replace a better one. **Run for real** (temp data directory, dev file provider, a 90.8 s opus file joined from the fixtures, large-v3-turbo): flag at 50.5 s gave a 22-72 s clip, 48 kHz stereo, exactly 50 s; the evaluator re-heard the clip and put the four marked swears within 0.02 s of where Watch had (e.g. 22.980 s against 44.980 - 22), and paired 4/4 through `manifest.json`; a flag pending when the host was killed was captured after the restart, from the saved Transcript. The 6 false positives it reported are real swears outside `scored`, which is F02's to ignore. **Not run:** YouTube through yt-dlp. |
| F02 | A scored region in the evaluator | ✅ | `task/F02-scored-region` | the commit carrying this row | **Built:** `ScoredRegion` on `FixtureTruth`, applied in `BoundaryScorer` and `ScoreCard`; the exact rule is in [09](09-flag-review-plan.md#evaluator-f02). **The midpoint rule was refined:** dropping reports by midpoint before pairing would turn a marked swear into a miss when the merger fuses its cut with an unjudged one past the edge, and pairing first with the ordinary 1 s window would let that unjudged swear hide a real miss. So a report centred outside may pair only with a swear its padded cut overlaps, and is ignored if it pairs with none. **No regression** (2026-12-25, cached transcripts, the user's list): crosstalk 29/33 detected, 26/33 covered, 0 final false positives, 40.328 s; original 10/11, 10/11, 1 final false positive (the accepted "damn" in `audiobook.m4b`), 10.583 s. Both levels of both JSON reports equal the ones written before the change. **Not run:** a real reviewed flag; a region was tried on a copy of `audiobook.m4b`. |
| F03 | Review page | ✅ | `task/F03-review-page` | the commit carrying this row | **Built:** `wwwroot/review.html`, `review.css`, `review.js` (draws and asks), `review-model.js` (every decision, pure) and `review-player.js` (Web Audio); the server's contract is unchanged. A review in progress is an immutable draft kept per flag, which is what undo, "unsaved" and switching flags without a question rest on; `beforeunload` covers the tab. **The region splits no cut and holds every swear marked:** an edge put inside a cut goes to its nearer side, and one nudged goes through. A cut left out takes its marks with it, and they are back when it is. **Checked by the page, not the server:** a `good` or `timing` cut has a swear marked for it, one that is `not_a_swear` has none centred in it, and each prefilled edge was moved or accepted. **Prefill** is the run of heard words that spells the phrase, else the cut. Mutes fade 3 ms inside their own span, so nothing outside a cut is altered. **Tests:** `tests/review-page` (Node's runner, a small fake document whose `innerHTML` throws). **Run for real** (built-in browser, throwaway data directory, dev file provider, `long_video.mp4` with large-v3-turbo): dragged, typed, nudged, `[`, Delete, undo, saved, reopened, retried a failed capture, deleted, 1280 and 800 px wide. An analyser on the output showed 0 inside the cut and sound outside it. On `go to hell` the heard words started 0.07 s before the planted swear and ended 0.11 s before its end, so accepting a prefilled edge unheard would have been wrong. **Not run:** a copy to the clipboard (refused to the unfocused pane; the page then offers the text to copy by hand), a real YouTube flag (yt-dlp was asked to sign in), and nobody has listened to it: only levels were measured. |
| F04 | Flag button under the player | ✅ | `task/F04-flag-button` | the commit carrying this row | **Built:** `flag-model.js`, `flag-control.js`, `flag-cuts.js`, `page-info.js` and `row-style.js` in `extension/src`, `ff/flag` and `ff/flag-note`; the server and the manifest are unchanged. **Cuts are what was heard:** the Hits held at the click include ones that arrived after their stretch had played ("Play now"), so the playhead is followed and those are left out; none count while the audio could not be routed. Without a view `cuts`, `session` and `revision` are omitted. **Timeout** is 10 s for flags (3 s elsewhere): the answer waits for a disk flush, nothing waits behind it, and a retry is idempotent. **Not lost:** a save the row moved on from is retried in the background for about 9 min with the same `request_id`, while the tab lives and the switch is on; an unsent note goes too. **Keys, on real youtube.com** (built-in browser, no sign-in, a probe box in a closed root with the same three listeners, while a video played): `k m f c N 0`, space, arrow, Tab, Enter and Escape in the row did nothing to the player; `k` outside paused it, and in an unguarded box `m` muted and space was swallowed. YouTube acts while they bubble, so stopping them at the host is enough. **YouTube renamed its colours** (`--yt-sys-color-baseline--*`; `--yt-spec-*` is gone), which had left the existing switch dark on dark; fixed. Its title, channel and `video-id` lag a navigation by about 0.9 s, so they are null until they match. **Run for real** in the harness (now with the row), port 8123, throwaway data: both kinds, notes, Review opening that flag, service killed and Retry after its restart, an answer lost after saving (one flag, not two), a navigation during a save, ad, dark, 380 px, keyboard alone, the row taken out and moved mid-word. **Not run:** the unpacked extension in Chrome, so the worker relay, an extension reloaded under the page and a flag from YouTube itself are covered by tests only; no screen reader. |
| R01 | Real clips: collect, mark, compare ([10](10-real-clips-plan.md)) | ✅ | `task/R01-clip-review` | the commit carrying this row | **Why:** X07's word profiles were only ever measured on synthetic speech; the user wants real swears marked by ear, to judge them on. **Built:** `/review` extended, not a second page. `POST /flags/samples` makes clips of a video's first N swears not already held (`FlagSamples`); evaluator reports in `flags/variants/` are read as other ways of cutting (`FlagVariants`), shown, played and scored against the marks, only once a clip is marked; `flags/clips.json` lets the evaluator hear clips nobody has reviewed. **Two independent reviews.** The design's (12 findings, all taken) caught clips that could not have held a swear near a window share's end, and a comparison between two transcriptions rather than two settings. The code's found that Stop then Add let the session expire, and that a cut over a marked swear on no list was scored as wrong. **Run for real** (2026-12-30, this build in a throwaway GPU container, dev file provider, an 85.6 s file joined from the fixtures, turbo, CUDA): 8 swears asked for gave 5 clips, the same request again the same 5, "2 more" the next 2; one was marked in the browser at its planted times (4.526-5.293) and the evaluator, reading `manifest.json`, gave the numbers the page did: baseline covers it with 0.593 s extra, X07's profile starts 0.024 s late with 0.102 s extra. X07 (`adf5603`, unmerged) on the user's two reviewed flags: 1 of 7 Hits placed, cuts unchanged (10.76 s), as it sits inside a merged cut. **Not run:** YouTube, which refused all three of the user's videos signed out ("confirm you're not a bot"), so no real clip is collected yet; nobody has judged playback by ear. |
| R02 | Marking a swear by ear, made obvious | ✅ | `task/R02-easier-marking` | the commit carrying this row | **Why:** the user opened the first 16 real clips and could not see how to mark one: the edges only appeared after a verdict, and Save was off the screen. **Built (page only, no contract change):** a box under the waveform that says what to do next, with *Swear starts here* / *ends here*, *This is the swear* for a drag, *Hear just the swear* and *Save and next*; playback at ¼, ½, ¾ and 1×. `placeEdge`/`placeSpan`/`nextToPlace` in `review-model.js` choose which swear is meant: the chosen one, else the nearest unjudged cut (which becomes `timing`), else a new one; after a swear has both edges the next unplaced one is chosen, for bursts under one cut. **Speed** is `playbackRate`, so the pitch drops: an `<audio>` element keeps the pitch but not the sample an edge falls on. **Checked** in a browser over the user's own clips through a read-only proxy: a 0.36 s swear played in 0.40, 0.76 and 1.47 s at 1, ½ and ¼×; dragging and marking while playing work. Page tests 292 (32 new). |
| R03 | Kinds of clip, scored apart | ✅ | `task/R03-clip-categories` | the commit carrying this row | **Why:** the user's notes on the reviewed clips said which were noisy, hard to hear, misheard or two swears run together, and asked (2026-12-30) for the tests to know it, and for the noisy one not to be lumped in. **Built:** `category` on a flag (`FlagCategories`), chosen on `/review` and saved at once; it and the note go into `flags/manifest.json`. `noisy` and `hard_to_hear` are `setAside`: `LevelReport.Summary` leaves them out and `LevelReport.Categories` scores every kind by itself, with the notes in the table. The page's totals do the same. A manifest with no categories gives the report it gave before. **Trap:** `FlagStore.Update` rewrote the manifest only for a new review; it now does for a note or category too. |
| X08 | Phrases on the list cut at least what their swear did | ✅ | `task/X08-phrases-first` | the commit carrying this row | **Why:** the user asked (2026-12-30) for phrases to be looked for before single swears. `PhraseMatcher` already did that, longest first, up to three words; what was wrong is that listing a phrase made its cut *worse*. **Fixed:** (1) `CutPadding.IsPriority` counts a phrase holding a priority word, so "fuck off" keeps the 0.25/0.5 s padding; (2) `HitReconciler` measures the 0.64 s minimum back from the swear's own end, not the phrase's, for a swear that collapsed to a point; (3) a Candidate for the swear alone is covered by an aligned phrase holding it (`PhraseMatcher.Holds`), so a phrase split between Segments is not cut twice; (4) `BoundaryScorer` pairs a mark with a phrase holding it, so swears marked before the phrase was listed still score. **Measured** (GPU): crosstalk 29/33, 26/33, 0 false positives, 40.388 s; original 11/11, 11/11, 2 (1 expected), 11.383 s. The crosstalk 0.06 s over the recorded 40.328 s is the transcription: `adf5603` gives 40.388 s on the same transcripts. On the user's 17 clips with audio, 42 draft phrases left 40 cuts, none shorter, 4 longer, 64.640 → 65.960 s. **Know:** a phrase has no word profile, so with X07 it falls back to padding. |
| X09 | Cut an F-word closely when its timing is believable | ✅ | `task/X09-believable-timing` | the commit carrying this row | **Why:** the user's marks on real clips (R01-R03) showed F-word cuts running 0.35-0.7 s early and 0.39-0.89 s late. **Did:** (1) a priority word timed at 0.25 s or longer is padded 0.2/0.45 s with no 0.64 s minimum (`CutPadding.Believes`, `Believed`; `HitReconciler` judges, `Hit.TimingBelieved` carries it to `HitMerger`, which clears it, and it is never serialized). Not believed: shorter ones, a phrase whose swear is not, Segment estimates, and compounds ("motherfucker" was timed 0.56 s late). (2) No single word is taken to be longer than 1 s (`CutPadding.LongestWordSeconds`), counted back from its end; a Candidate is still covered by the word as heard, so it is not cut twice. Hand-set priority padding or minimum turns (1) off. **Measured** (GPU, large-v3-turbo, the user's list of 2026-12-30): 17 real clips, main score 16/16 covered before and after, censored 29.870 → 22.200 s (ordinary clips 19.110 → 16.970, the pause between two swears 5.430 → 3.580, the misheard "baseball" 5.330 → 1.650); noisy clip 4/5 before and after. Crosstalk 29/33 and 26/33 before and after, the same swears, 43.448 → 37.858 s. Original fixtures unchanged, 11/11 and 11.383 s. **Tried and rejected:** the user's first idea, a small pad wherever the audio is not noisy (the word's level over the quiet around it, 20 dB): crosstalk is not noisy by that measure, coverage fell to 10/33 at 0.15/0.25 s, and two real clips with loud backgrounds were timed well. A 0.35 s post-roll leaks six more crosstalk swears; 0.4 s leaks none but leaves less room. A 0.8 s cap uncovers a marked "shit". **Mind:** the numbers were chosen on the same 16 swears they are scored on; score fresh marks before going tighter. The evaluator's raw-word level still applies the wide padding to every priority word; the final-hits level is the one to read. |

## Stremio tasks (stremio/README.md)

| Task | Description | Status | Branch | Commit | Notes |
|---|---|---|---|---|---|
| S01 | Prototype: filter Stremio's desktop player | ⚠️ | `task/S01-stremio-prototype` | the commit carrying this row | **Runs in Stremio 5.0.31** (the user, 2026-12-27: a 2 h 10 min film held, then played); whether it muted the right words there is not yet reported. The measurements below are from the `libmpv-2.dll` of 5.0.26. **Why an mpv script:** a Stremio addon can only supply streams and subtitles, and the desktop player has no `<video>` for the extension's Web Audio route. **Built:** `stremio/foulfilter.lua`; `POST /watch/stream` (`{url, audio_stream, position}`), off unless `Watch:Streams:Enabled`; in `Sources`, `StreamLinks`, `StreamAudioSource` (probes, downloads nothing) and `StreamAudioPreparer` (FFmpeg reads the link while L01's growing WAV is heard). No contract changed; a stream skips the audio cache. **Links are secrets** (a debrid addon's holds the account key): the session sees `stream-<sha256>` and `stream:<digest>`, and failures are scrubbed, because `FFmpegException` quotes the whole command and a failure is logged and served. **Measured**, that libmpv with `ao=pcm`, a 70 s film with two audio tracks and its sound starting 3 s late, throttled HTTP: 14/14 planted swears digitally silent, 4907 of 4931 other audible 10 ms frames as unfiltered. 20 min film at 8 Mbps over 12 MB/s, model cold: first play after 15.9 s; a seek to 15:00 had not resumed 50 s later, since audio is read front to back. **Traps:** mpv ignores `stdin_data` on Windows, so the heartbeat goes by a temp file; mpv filters ahead while paused, so releasing a hold seeks in place or the opening second is lost; `first_pts=0` keeps a late audio track on the player's timeline. **Next:** try it in Stremio with a Real-Debrid film; start converting from the playhead on a far seek or a resume. |
| S02 | Filter English audio tracks only | ✅ | `task/S01-stremio-prototype` | the commit carrying this row | The user's choice, by the track's label (`current-tracks/audio/lang`), not by what is spoken. In `foulfilter.lua` alone: a track labelled other than English is never sent to the service and plays unfiltered with a message; unlabelled, `und`, `mul` and `mis` are filtered. Judged only after the 1 s settle, as Stremio picks the track just after loading. `script-opts-append=foulfilter-english_only=no` in `mpv.conf` filters everything. **Not `Transcription:Language=en`**, which makes Whisper hear foreign speech as English. **Fixed on the way:** the "Playing UNFILTERED" warning was wiped at once by the release that followed it, so S01's was never seen; and a track change is now acted on at once, not at the next heartbeat. **Checked** in the 5.0.31 `libmpv-2.dll` with a stub service: labelled fre, eng, en-US, und and none, the override, a change before and after settling and back again, and the service down; then S01's film on the real service (14/14 swears silent, 4907 of 4931 other audible frames as unfiltered, no link in the log). |

**Checked together after F04 (2026-12-25), in the container image** (built from `577fc71`,
throwaway data, dev file provider, `repeated_hits.mp3` eight times over as opus): a flag at
50 s whose capture failed (file absent) was retried after a restart, gave a 22-72 s FLAC
(48 kHz), was reviewed by `PUT`, and `flags/manifest.json` scored 3/3 marks covered with no
false positives; the clip's 20 other Hits lay outside `scored` and were ignored. Raw starts
were 0.13-0.20 s early and ends within 0.04 s, as on the original fixture, so clip, review
and evaluator share one timeline. **Still untried:** a flag from the unpacked extension in
Chrome, and a capture through yt-dlp. A container needs `docker compose build` and
`docker compose up -d` to have `/flags`; until then the row says the service is too old.

### F01: the HTTP contract

Snake case; every write needs `Content-Type: application/json`, **those without a body
too** (else 415); a refusal is `{"detail": "a sentence"}`. A member the contract does not
have is a 400 naming it, so extend the server before the extension. Bodies are capped at
64 KB (413). An unknown or malformed id is 404. 503 means the disk refused and nothing
changed. Times are seconds; on the video's timeline except in `judge` and `review`, which
count from the clip's start.

| Route | Body | Answers |
|---|---|---|
| `POST /flags` | below | 201 + the flag, `Location`; 200 + the first flag when `request_id` was seen before (the new body is ignored) |
| `GET /flags` | | `{"flags": [...]}`, newest first: `id, created_at, kind, position, note, category, provider, video_id, title, channel, clip_status, clip_error, reviewed, outcome, reviewed_at` |
| `GET /flags/{id}` | | the flag |
| `PATCH /flags/{id}` | `{"note": "..."}`, at most 2000 characters, and/or `{"category": "..."}`, one of `noisy`, `hard_to_hear`, `misheard`, `close_together` (R03); `""` clears, what is left out stays | 200 + the flag |
| `PUT /flags/{id}/review` | below | 200 + the flag; 409 for `marked` before there is a clip |
| `POST /flags/{id}/capture` | none | 202 + the flag (`pending`); 409 when it has its audio |
| `POST /flags/samples` | `{request_id, provider, video_id, count}`, `count` 1-50 (R01) | 201 `{heard, wanted, ids}`, the same for a repeated `request_id`; 202 with no `ids` while too little is heard; 409 when nothing is being heard, the session failed, or the id was used for another video |
| `GET /flags/{id}/clip` | | `audio/flac`, ranges; 404 until captured |
| `DELETE /flags/{id}` | none | 204 |

`POST /flags`: required are `request_id` (1-64 of `A-Za-z0-9_-`), `provider`, `video_id`,
`position`, `kind` (`missed` or `bad_cut`). Optional: `title`, `channel` (cut to 300
characters), `session`, `revision`, `cuts`, `player`. `session` and `revision` are kept only
with `cuts`. **Leave `cuts` out only when they are unknown**: `[]` says the player was cutting
nothing, and is believed. They are Hits as `/watch` serves them, before the player's offset;
send only those within a minute of the flag, as only those are kept and 64 KB is the cap.

```json
{"request_id": "4f0c...", "provider": "youtube", "video_id": "jNQXAC9IVRw", "position": 50.5,
 "kind": "bad_cut", "title": "...", "channel": "...", "session": "6585...", "revision": 4,
 "cuts": [{"start": 49.4, "end": 50.4, "phrase": "damn"}],
 "player": {"method": "silence", "offset_ms": 0, "playback_rate": 1, "mode": "filter",
            "gate_action": "none", "gate_reason": "covered", "status": "filtering",
            "extension_version": "1.0"}}
```

The flag (every member is always there, null when unknown; `player`'s are all optional to
send, free text up to 200 characters or a number):

```json
{"schema_version": 1, "id": "20261225-115713-85cc3011", "request_id": "4f0c...",
 "created_at": "2026-12-25T11:57:13.0704107+00:00", "kind": "bad_cut", "position": 50.5, "note": "",
 "video": {"provider": "youtube", "video_id": "jNQXAC9IVRw",
           "watch_url": "https://www.youtube.com/watch?v=jNQXAC9IVRw",
           "clip_url": "https://www.youtube.com/watch?v=jNQXAC9IVRw&t=22s",
           "title": "...", "channel": "...", "duration": 90.822},
 "clip": {"status": "captured", "error": null, "start": 22, "end": 72, "codec": "opus", "format_id": "251"},
 "player_cuts": {"session": "6585...", "revision": 4, "cuts": [{"start": 49.4, "end": 50.4, "phrase": "damn"}]},
 "analysis": {"source": "session", "session": "6585...", "revision": 4, "state": "complete", "from_cache": false,
              "coverage": [[22, 72]], "hits": [{"start": 51.51, "end": 52.51, "phrase": "damn"}],
              "words": [{"text": "damn!", "start": 51.66, "end": 52.26}],
              "segments": [{"start": 52, "end": 53, "text": "Damn!"}]},
 "configuration": {"model": "large-v3-turbo", "priority_pass": true, "priority_padding_pre": 0.25,
                   "priority_padding_post": 0.5, "priority_minimum_cut_seconds": 0.64,
                   "priority_sub_window_seconds": 5, "priority_sub_window_step_seconds": 2.5,
                   "padding_pre": 0.15, "padding_post": 0.25, "service_version": "1.0.0+3998628"},
 "player": {"method": "silence", "offset_ms": 0, "playback_rate": 1, "mode": "filter", "gate_action": "none",
            "gate_reason": "covered", "status": "filtering", "extension_version": "1.0"},
 "review": null,
 "judge": {"duration": 50, "position": 28.5,
           "cuts": [{"start": 27.4, "end": 28.4, "phrase": "damn", "phrases": ["damn"], "source": "player"},
                    {"start": 29.51, "end": 30.51, "phrase": "damn", "phrases": ["damn"], "source": "server"}],
           "region": [23.5, 30.51], "limits": [3, 47],
           "words": [{"text": "damn!", "start": 29.66, "end": 30.26}], "coverage": [[0, 50]]}}
```

- R01 adds `sample`, null or `{from, to}` on the video's timeline, and the stored `kind`
  `sample`, which `POST /flags` refuses; and to every full flag `variants`:
  `[{name, run: {model, padding, started_at}, cuts: [{start, end, phrase}]}]`, clip time.
- `clip.status` is `pending`, `captured` or `failed` (`error` says why); poll while `pending`.
  `judge` is null until `captured`. `clip_url` and `watch_url` are null for a dev file.
- `judge.region` is the default; `judge.limits` is how far it may be dragged.
  `judge.cuts[].phrases` splits a merged cut (`a+b`) into one mark each.

`PUT /flags/{id}/review`, which replaces any earlier review:

```json
{"outcome": "marked", "region": [23.5, 30.51],
 "cuts": [{"start": 27.4, "end": 28.4, "verdict": "timing"}, {"start": 29.51, "end": 30.51, "verdict": "good"}],
 "swears": [{"phrase": "Damn", "start": 27.624, "end": 28.111}, {"phrase": "damn", "start": 29.763, "end": 30.25}]}
```

- Every `judge` cut overlapping the region needs a verdict (`good`, `timing`, `not_a_swear`),
  named by its own `start` and `end` (2 ms of slack). Others may have one. Every swear needs a
  word and lies in the region. The server does **not** check that a `good` or `timing` cut has
  a swear marked, nor that prefilled edges were confirmed: that is the page's (F03).
- `{"outcome": "silent_no_cut"}` is enough on its own, needs no clip, and stores no region,
  cuts or swears even if they are sent.
- Stored as `review`: `outcome, reviewed_at, region, cuts: [{start, end, phrase, verdict}],
  swears: [{phrase, list_phrase, on_list, start, end}]`, sorted by start.

`flags/manifest.json` (F02): `fixtures: [{file, kind: "audio", duration, scored: [from, to],
hits: [{phrase, start, end}], category?, setAside?, note?}]`, with the list's own phrase. R03's last
three are left out when there is nothing to say.

## Completed outside the ledger

| What | Commit | Notes |
|---|---|---|
| Docs: plan, analysis, breakdown, parallelisation review | `cdcd2f8`…`3fc3e06` | |
| Media fixtures + generator | `6bdeda6` | 7 fixtures, exact ground truth in `manifest.json` |
| `appsettings.json` with the feature flags | `eaf26ee` | The docs and `.gitignore` both described a file that did not exist; `Storage` deliberately excluded, see the flag block |
| Root `.gitignore` + `.gitattributes` | `6bdeda6`, `a03fdd8` | |
| `Legacy/` removed; README credits the original | this commit | The Python lives at https://github.com/therealmichaelberna/FoulFilter (remote `upstream`), same layout. `Legacy/...` paths left in comments and older docs name files there; living docs link to it directly |

## Container dropped (after T34)

T32 wrote a `Dockerfile`, `docker-compose.yml`, `.dockerignore` and
`.env.example`, but no Docker daemon was running and the image was never built.
Once T31 and T34 had shown the app running natively on the RTX 3080 Ti - the CLI
in 16 s cold, the evaluation harness across all seven fixtures in 12.7 s - a
container bought nothing on the target machine: on Windows it could only reach
the GPU through WSL2 and the NVIDIA container toolkit, a harder path to the same
card. The user chose to drop it, and the files were deleted rather than left as
untested configuration that looks supported.

What survives from T32 is everything that was not container-specific: the legacy
variable mapping (an old `.env`'s values still work when set in the
environment), the per-user data directory, and the CLI sharing Web's
`appsettings.json`. If the app ever needs to run on Linux or as a hosted service,
the deleted files and T32's list of untested assumptions are in git history at
`7f04e44`.

**2026-12-16, D02: a container is back, for a different reason.** Not portability but switching the GPU-holding service on and off from the extension through Doorman (docs/06-doorman-plan.md). The new `Dockerfile`/`docker-compose.yml` were built and proven on the RTX 3080 Ti through Docker Desktop's WSL 2 engine (the Hyper-V engine cannot reach the GPU): transcription on CUDA, no slower than native - see the D02 row. Running natively still works and stays documented.

## API key hardening (after T33)

T33 reported that user-secrets never worked. Following it up found a real hole
behind the docs problem: `AddSmartCut` looked the key up as
`configuration["GOOGLE_API_KEY"]` before the environment, and configuration
merges every JSON file the host loads - so a key pasted at the top level of the
committed `appsettings.json` switched Smart Cut on and would have travelled
with the repository. The existing guard only covered the guessed spelling
`SmartCut:GoogleApiKey`.

The configuration lookup is gone; the key comes from the `GOOGLE_API_KEY`
environment variable only. A test now pins the exact-name case
(`IgnoresTheKeyEvenUnderItsOwnNameInConfiguration`), written red first. The
lookup was not rewired to user-secrets: none of it worked, and a narrower
provider-filtering scheme would be more code guarding a feature nobody uses.

## Decisions already made

1. **ASR: Whisper.net (whisper.cpp) on CUDA.** Replaces the HF Whisper +
   WhisperX hybrid. Collapses transcription and alignment; `IAligner` survives
   as a seam. Target is an RTX 3080 Ti, 12 GB.
2. **Smart Cut is feature-flagged off** via `SmartCut:Enabled` in
   `appsettings.json`. Disabled resolves a no-op advisor.
3. **Contracts hoisted into T02** so the orchestrator is not blocked by engine
   implementations — see
   [03-parallelisation-review.md](03-parallelisation-review.md).
4. **FFprobe replaces libmagic** for media type detection.
5. **Fixtures are generated, not downloaded**, so every profanity's span is
   exact by construction.

## Toolchain gotchas (learned the hard way in T01)

- **Never pass `--nologo` to `dotnet test`.** Under Microsoft.Testing.Platform,
  unrecognised arguments are forwarded to the test executable, which rejects
  them and reports "Zero tests ran" with exit code 5 rather than failing
  loudly. This looks exactly like a broken test discovery setup.
- **Run `dotnet test` from the repository root.** A relative project path
  resolved from elsewhere silently runs a stale assembly.
- **Transitive pinning is off** in `Directory.Packages.props`. With it on, the
  `xunit.v3` metapackage resolves but none of its assemblies reach the output.
- **The MTP opt-in is in `global.json`** (`"test": {"runner": ...}`), not
  `dotnet.config` and not an MSBuild property.

## Interrupted work, second occurrence (2026-09-16)

A second usage limit killed Stream E mid-T27 and T13 before it wrote anything.
Per-task committing worked exactly as intended: **T23-T26 were committed and
are merged**; only the in-progress task was lost. Discarded uncommitted work,
safe to start clean:

- **T13** - nothing but a csproj edit.

This is the second interruption, and the reason the execution policy above is
now sequential.

## Interrupted work (session usage limit, 2026-09-16)

Three agents were killed mid-task by a usage limit. Stream B's T07-T09 were
complete and committed, and are merged. Everything else was **discarded rather
than salvaged**: a TDD agent killed mid-cycle leaves state whose test-first
ordering cannot be verified after the fact, and re-running the task is cheaper
than auditing it. Specifically discarded, and safe to start clean:

- **T23** — a branch at `3e17d99` with seven uncommitted files in
  `FoulFilterNet.Jobs`.

## Notes for T13 (left by Stream C)

`FoulFilterNet.Transcription` now contains everything T13 needs that is not the
engine itself. Nothing in it loads a model, touches a GPU, or downloads
weights, and it must stay that way — CI is CPU-only.

- **`ModelNames.Normalize`** returns Hugging Face-style ids (`base` becomes
  `openai/whisper-base`) because that is what existing configuration and the
  Python carried. whisper.cpp wants a **GGML weights file**, so T13 owns the
  mapping from a repository id to `ggml-base.bin` and the decision about where
  it is cached. Keep the configuration spelling; map at the edge.
- **`RescanPass`** owns all the Rescan arithmetic. `TranscribeShiftedAsync`
  should pad the audio (T10's job), transcribe the padded file, and hand the
  raw result to `RescanPass.Shift(TranscriptionResult, offsetSeconds)` — which
  rebases segments *and* words in one call. Do not re-derive the arithmetic.
  `RescanPass.Union` is the pipeline's (T21) merge, not the transcriber's.
- **`TranscriptionOptions.UnloadAfterJob`** is the flag, and T22 has already
  wired it: the pipeline calls `ReleaseAsync` after every job and
  `ReleasePolicyTranscriber` decides whether that reaches the engine. T13 writes
  the release itself and nothing else - see the T22 output section below for the
  three properties it has to have.
- **`TranscriptionDevice.Auto`** means "CUDA if it is usable, else CPU". The
  runtime packages are already declared centrally (`Whisper.net`,
  `Whisper.net.Runtime`, `Whisper.net.Runtime.Cuda`, all 1.9.1); referencing
  them needs no version attribute.
- Word timestamps are expected to arrive as **token**-level timestamps on each
  segment (enabled on `WhisperProcessorBuilder`; confirm the exact member
  against the installed 1.9.1 package before building on it) rather than from a
  ready-made word API. Whisper.cpp emits sub-word tokens, with a word's first
  token carrying the leading space, so **tokens must be joined into words
  before they become `Word` records** — one `Word` per whitespace-delimited
  word, taking the first token's start and the last token's end. Getting this
  wrong shows up as plausible-looking but systematically early word boundaries.
  `Word.Text` is matched against the Bad Words List downstream, so lowercase
  and strip punctuation the way `Legacy/src/aligner.py` did
  (`w["word"].lower().strip()`).
- The tolerance question ("is DTW precise enough?") is **answered** — yes, with
  the DTW pass rather than the token-timestamp heuristic. `PassThroughAligner`
  stays as the seam. See ADR-0006 and the T13 output section.

## T34 output — the evaluation harness, and what it measured

`foulfilter-eval` (`src/FoulFilterNet.Evaluation`, tests in
`tests/FoulFilterNet.Evaluation.Tests`) ports the scoring half of
`eval_misses.py`. It runs every fixture in `tests/fixtures/media/manifest.json`
through the real `MediaPipeline` (the CLI's composition, `Render = false`) and
scores it at two levels:

- **Raw words**: the words the pipeline persisted to its transcript store, read
  back and matched with `PhraseMatcher.FindHits`. This is what ADR-0006
  measured. Margins assume the 0.15/0.25 s padding still to come.
- **Final hits**: `JobSummary.Hits`, which are reconciled, padded, merged and
  Smart Cut-refined if enabled. This is what actually gets censored. No further
  padding is assumed.

Only `FoulFilterNet.slnx` was touched among the shared files (two project
entries, as authorised).

### How it scores

- **Scoring is pure.** `BoundaryScorer.Score(FixtureTruth, IReadOnlyList<Hit>,
  ScoringRules)` needs no FFmpeg, model or GPU, and the 91 unit tests live there.
  `ScoringRules.RawWords` and `ScoringRules.FinalHits` differ only in the padding
  still to apply.
- **Pairing**: each planted span goes to the nearest report of the same phrase,
  greedily over all eligible pairs, nearest first by |Δstart| + |Δend|. A report
  is eligible only within 1.0 s of the span; further away it is a false positive
  plus a miss, not one huge error. A merged window (`damn+go to hell`) can be
  claimed once per phrase it carries. This is what pairs the five repeats in
  `repeated_hits.mp3` correctly.
- **Signs**: `dStart` = reported − truth, so **positive is a late start**.
  `dEnd` = reported − truth, so **negative is an early end**. These are the two
  directions that leave speech audible. `margin` is the smaller of the two
  sides' slack, and a negative margin is how much would be heard. `covered`
  means both margins are >= 0.
- **Two denominators.** The manifest records where words are, not whether they
  are profane, so `false_positive.mp3` is named innocent by the harness
  (`--innocent`, default that file). *Detection* and every boundary figure count
  all 11 spans (as ADR-0006 did). *Recall* counts the 10 profanities.
  *Precision* is reports paired with a profanity over all reports, so the "hoe"
  hit is a false positive, marked expected.
- **Magnitude "within tolerance"** (|dStart| <= 0.15, |dEnd| <= 0.25) is kept
  because it is ADR-0006's "10/11 starts" column. At the final level it means
  little, since padding moves every window by design; read `covered` and
  `margin` there.

### Running it

```powershell
$env:Transcription__ModelDirectory = 'F:\SourceCode\FoulFilterNet\models'
$env:Transcription__Model = 'large-v3-turbo'
$env:Transcription__Language = 'en'      # optional: auto-detect gave identical results
dotnet run --project src/FoulFilterNet.Evaluation -- --work <scratch dir>
```

Options: `--manifest`, `--work` (default: a new folder under `%TEMP%\foulfilter-eval`),
`--json` (default `<work>/evaluation.json`), `--bad-words` (default: exactly the
manifest's phrases, written into `<work>`), `--innocent`, `--transcripts`
(default `<work>/transcripts`; point it at an existing cache to resume instead
of transcribing), `--rescan`. The JSON has `run` (model, language, device, the
runtime that actually loaded, Smart Cut, timings), `rawWords` and `finalHits`
(each a `summary` plus every span), and `timings`, so two runs can be diffed.
Nothing is ever downloaded.

`RUN_GPU_TESTS=1` also runs `TheRealPipelineAgainstTheFixtures` (10 facts, one
shared run), which pins the ADR-0006 figures below as an acceptance test.

### Measured results (large-v3-turbo, Cuda runtime, 2026-09-17)

Raw words:

```
fixture              phrase            truth           reported                   dStart    dEnd covered  margin
single_hit.mp3       damn              3.410-3.897     3.480-3.940                +0.070  +0.043 yes      +0.080
phrase_hit.mp3       go to hell        3.505-4.227     3.360-4.120                -0.145  -0.107 yes      +0.143
repeated_hits.mp3    damn              0.000-0.487     0.050-0.520                +0.050  +0.033 yes      +0.100
repeated_hits.mp3    damn              2.202-2.689     1.960-2.720                -0.242  +0.031 yes      +0.281
repeated_hits.mp3    damn              4.651-5.138     4.560-5.180                -0.091  +0.042 yes      +0.241
repeated_hits.mp3    damn              6.790-7.277     6.700-7.300                -0.090  +0.023 yes      +0.240
repeated_hits.mp3    damn              8.925-9.412     8.820-9.420                -0.105  +0.008 yes      +0.255
false_positive.mp3   hoe (innocent)    2.634-3.082     2.560-2.960                -0.074  -0.122 yes      +0.128
sample_video.mp4     damn              2.941-3.428     2.800-3.460                -0.141  +0.032 yes      +0.282
audiobook.m4b        damn              5.580-6.067     5.500-5.860                -0.080  -0.207 yes      +0.043
audiobook.m4b        go to hell        11.252-11.974   11.180-11.860              -0.072  -0.114 yes      +0.136
detection 11/11 (1.000)   recall 10/10 (1.000)   precision 10/11 (0.909)   false positives 1 (1 expected)
|dStart| mean 0.105 max 0.242 signed mean -0.084   within 0.15 s: 10/11
|dEnd|   mean 0.069 max 0.207 signed mean -0.031   within 0.25 s: 11/11
worst late start +0.070   worst early end +0.207   covered 11/11   worst margin start +0.080 end +0.043
```

Final hits:

```
fixture              phrase            truth           reported                   dStart    dEnd covered  margin
single_hit.mp3       damn              3.410-3.897     3.330-4.190                -0.080  +0.293 yes      +0.080
phrase_hit.mp3       go to hell        3.505-4.227     3.210-4.370                -0.295  +0.143 yes      +0.143
repeated_hits.mp3    damn              0.000-0.487     0.000-0.770                 0.000  +0.283 yes       0.000
repeated_hits.mp3    damn              2.202-2.689     1.810-2.970                -0.392  +0.281 yes      +0.281
repeated_hits.mp3    damn              4.651-5.138     4.410-5.430                -0.241  +0.292 yes      +0.241
repeated_hits.mp3    damn              6.790-7.277     6.550-7.550                -0.240  +0.273 yes      +0.240
repeated_hits.mp3    damn              8.925-9.412     8.670-9.670                -0.255  +0.258 yes      +0.255
false_positive.mp3   hoe (innocent)    2.634-3.082     2.410-3.210                -0.224  +0.128 yes      +0.128
sample_video.mp4     damn              2.941-3.428     2.650-3.710                -0.291  +0.282 yes      +0.282
audiobook.m4b        damn              5.580-6.067     5.350-6.110                -0.230  +0.043 yes      +0.043
audiobook.m4b        go to hell        11.252-11.974   11.030-12.110              -0.222  +0.136 yes      +0.136
audiobook.m4b        damn              (no plant)      4.570-5.283                               FALSE+
detection 11/11 (1.000)   recall 10/10 (1.000)   precision 10/12 (0.833)   false positives 2 (1 expected)
|dStart| mean 0.225 max 0.392 signed mean -0.225   within 0.15 s: 2/11
|dEnd|   mean 0.219 max 0.293 signed mean +0.219   within 0.25 s: 4/11
worst late start 0.000   worst early end -0.043   covered 11/11   worst margin start 0.000 end +0.043
```

The final-level start margin of 0.000 is `repeated_hits.mp3`'s first word, which
starts at 0.000 s; the window is clamped to the file start and nothing can
precede it.

**Run time.** The first GPU run took 12.7 s wall clock for all seven fixtures,
model load included (2.7 s for the first fixture, 1.3-1.7 s for each after).
The GPU was shared with a game during later runs, and those varied from 67 s to
328 s, with single fixtures stalling for up to 130 s. That is contention, not
the harness. The same run on `Transcription__Device=Cpu` took 220.6 s (about
31 s per fixture).

### Did it reproduce ADR-0006? Yes on the CPU; on CUDA, all but one figure

- **CPU: exactly.** 0.107 / 0.242 s start, 0.069 / 0.207 s end, 10/11 and 11/11
  inside the padding, worst late start 0.070 s (margin 0.080), worst early end
  0.207 s (margin 0.043), 11/11 covered, "hoe" reported once.
- **CUDA: every figure but the start mean, 0.105 instead of 0.107.** The cause
  is one word: the fourth "damn" in `repeated_hits.mp3` starts at 6.700 s on
  CUDA and 6.680 s on the CPU. The ADR measured on the CPU, and its addendum's
  "to the millisecond" was checked on `single_hit.mp3` alone. The backends are
  close but not bit-identical. Neither the harness nor the ADR's conclusion is
  wrong. A dated addendum in ADR-0006 records it, and the opt-in test allows
  exactly that difference (0.0025, which absorbs floating-point rounding).
- **Wording, not numbers:** ADR-0006's "11 planted profanities" are ten
  profanities and the garden hoe. The addendum says so too.

### A finding at the final level: one extra window in the audiobook

The pipeline censors `audiobook.m4b` at 4.570-5.283 s ("thought, a") as well as
at the real "damn". The segment is 3.00-7.30 s, and interpolating by character
offset puts the Candidate at about 4.72 s. DTW puts the word at 5.50 s, which
is 0.78 s away, beyond `HitReconciler`'s 0.40 s proximity tolerance (T20). So
the Candidate is kept at its estimate as well, and the pipeline logs "No aligned
timestamps for 'damn'". This over-censors about 0.7 s of speech and never
leaks. **Not fixed here**: it is T20's reconciliation rule, a behaviour change
with its own trade-off (a wider tolerance lets one word's hit suppress a
neighbouring Candidate). Worth its own task, and this harness is the way to
measure the fix.

### Not done

- No real long-form corpus was measured. The harness takes any `--manifest` in
  the same shape, but only the seven synthetic fixtures exist.
- The Rescan Pass and Smart Cut were not evaluated (`--rescan` and
  `SmartCut__Enabled` are wired but were not run; Smart Cut needs an LLM).
- No committed baseline JSON. The report contains absolute paths and timings,
  so a baseline belongs in a scratch directory; the tables above are the record.

## T33 output — documentation, and where the docs had drifted from the code

The repository root now has a [README.md](../README.md) for the .NET solution
(there was none — the Python's stays at `Legacy/README.md`) and a
[CONTEXT.md](../CONTEXT.md) carrying `Legacy/CONTEXT.md`'s vocabulary forward
with what the .NET design changed. [README.md](README.md) here indexes both and
`adr/`. ADR-0006 was already written by T13; it was re-read and needed no
correction.

**Verified on this host**: `dotnet build FoulFilterNet.slnx` (0 warnings) and
`dotnet test FoulFilterNet.slnx` (1083 passing, 13 skipped, unchanged);
`foulfilter --help` (the documented flags are the real ones); the CLI with no
weights exits 1 with the "No Whisper weights" message and downloads nothing;
`dotnet run --project src/FoulFilterNet.Web -- --urls ...` with a scratch
`DATA_DIR` answered `/health`, `/config` and `/` with 200, and logged its content
root as `src/FoulFilterNet.Web` (the launch profile) - whereas `dotnet run` of
the CLI keeps the caller's working directory, so its default `models` resolves
against the repository root. **Not verified**: anything Docker (no daemon, no
image pulls), a GPU job through Web, the opt-in test gates, and every model size
other than `large-v3-turbo` (the README marks the rest approximate).

Discrepancies found - all fixed in the docs, no code changed:

1. **User-secrets do not work.** The porting plan, the Stream D notes below and
   a comment in `SmartCutServiceCollectionExtensions` say the Google API key can
   come from user-secrets. `AddSmartCut` does consult configuration for
   `GOOGLE_API_KEY`, but neither host declares a `UserSecretsId`, so
   `dotnet user-secrets list --project src/FoulFilterNet.Web` fails with "Could
   not find the global property 'UserSecretsId'", and the CLI's host is never in
   the Development environment anyway. The README documents the environment
   variable as the only working source. Making user-secrets real is a one-line
   csproj change for whoever wants it (not done: docs task).
   *Resolved after T33 - see "API key hardening": the configuration lookup was
   itself the problem, and was removed rather than wired to user-secrets.*
2. **An unaligned Candidate is not dropped.** The T21 notes said a candidate the
   aligner never placed "is logged and dropped rather than censored at a guessed
   timestamp". The code does the opposite, correctly: `HitReconciler` falls back
   to the Candidate's segment estimate (finding 2), and `MediaPipeline` logs "No
   aligned timestamps ... using the segment estimate". Corrected in place below.
3. **The open question "CUDA has never actually run on this host"** was still
   listed after the T13 addendum recorded CUDA as verified. Struck through below.
4. **T31's configuration notes are superseded** by T32 (appsettings read from
   beside the executable, not the working directory; the transcript cache default
   is the per-user data folder, not `/data/transcripts`). Left as history, since
   T32's section says so; the README describes the current behaviour only.
5. **The porting plan's dependency diagram** shows `Pipeline -> Domain` and
   `Media` only. In the project files `FoulFilterNet.Pipeline` also references
   `Transcription` and `SmartCut`; `MediaPipeline` uses the static
   `RescanPass` and `MediaEditor.ResolveOutputPath` (its engines are still only
   interfaces), and no source file in Pipeline uses the `SmartCut` project at
   all. `Jobs` references `Pipeline`, and Web reaches the engines transitively
   through `Pipeline`. `CONTEXT.md` has the
   actual reference table; the plan is left as the plan.
6. **`Transcription:ModelDirectory` "resolved against the process directory"**
   (the XML docs on `TranscriptionOptions` and `WhisperModelSource`) means the
   working directory - `Path.GetFullPath` - not the executable's directory,
   which is where the CLI reads `appsettings.json` from. The README says working
   directory.
7. **"Never from appsettings" is a convention, not an enforcement.** The key is
   looked up as `configuration["GOOGLE_API_KEY"]` before the environment, and
   configuration includes `appsettings.json`, so a top-level `GOOGLE_API_KEY`
   entry in a JSON file *would* be read. Nothing in the repository does that; the
   README says to use the environment and never a committed file, rather than
   claiming the file is ignored.

## T32 output — what T33 and whoever deploys need to know

Configuration is `appsettings.json` first, environment second, under both
spellings. The Web app runs natively on Windows and serves the UI (verified).
T32 also wrote container files; they were never built and have since been
deleted - see "Container dropped".

### Legacy variables

`LegacyEnvironmentVariables` in `FoulFilterNet.Pipeline` (the one project both
hosts reference) is a configuration source that Web and the CLI each add after
their defaults. So a legacy variable beats `appsettings.json`, exactly as it beat
the Python's defaults; a `Section__Key` variable for the same key beats the
legacy name, because nobody types the .NET spelling by accident. A **blank**
legacy variable is unset - the legacy compose file's `X=${X}` pass-through set
every missing variable to the empty string, so an old `.env` still behaves, and the Python read nearly all of them with
`os.getenv(X) or default`.

| Legacy variable | .NET key | Translation |
|---|---|---|
| `DATA_DIR` | `Storage:DataDirectory` | as is |
| `TRANSCRIPT_DIR` | `Storage:TranscriptDirectory` | as is |
| `BAD_WORDS_PATH` | `Storage:BadWordsPath` | as is |
| `MAX_UPLOAD_MB` | `Storage:MaxUploadMegabytes` | as is |
| `CENSOR_METHOD` | `Cli:CensorMethod` | as is; the CLI still accepts `delete`. Web never read it, in the Python or here |
| `WHISPER_MODEL` | `Transcription:Model` | as is; `TranscriptionOptions` normalises |
| `WHISPER_LANGUAGE` | `Transcription:Language` | as is |
| `UNLOAD_MODELS_AFTER_JOB` | `Transcription:UnloadAfterJob` | `1`/`true`/`yes` (any case) is true, else false - the Python's set |
| `AI_ENHANCE` | `SmartCut:Enabled` | only `true` (any case) is true - the Python's `== "true"` |
| `AI_MODE` | `SmartCut:Mode` | `local` is `Local`, anything else `Google` - `ai_helper.py`'s branch, so no value crashes the binder |
| `LOCAL_LLM_URL` | `SmartCut:LocalUrl` | as is |
| `LOCAL_LLM_MODEL` | `SmartCut:LocalModel` | as is |
| `GOOGLE_API_KEY` | *(not mapped)* | still read by that name only, by `AddSmartCut`; `SmartCut:GoogleApiKey` stays ignored |

**Retired**, not mapped, and **warned about at startup** by both hosts when set
to anything non-blank (`LegacyEnvironmentVariables.Retired` carries each reason):
`ALIGN_DEVICE` (alignment is part of transcription now; use
`UNLOAD_MODELS_AFTER_JOB`, or `Transcription__Device=Cpu` to move all of
transcription off the GPU - mapping it would have silently made every job ~5x
slower for someone who only wanted the aligner moved), `WHISPER_MULTI_GPU`,
`WHISPER_ATTN`, `ANALYSIS_CHUNK_SIZE` (the Python never read it either),
`TORCH_INDEX_URL`, `HSA_OVERRIDE_GFX_VERSION`, `HF_HOME`, `MIOPEN_USER_DB_PATH`,
`TRITON_CACHE_DIR`. `Transcription:Device` and `Transcription:ModelDirectory`
have no legacy name; use `Transcription__Device` / `Transcription__ModelDirectory`.

One consequence worth knowing: an `appsettings.json` value is beaten by a legacy
variable, but so is a `--Section:Key=value` **command-line** switch, because the
legacy source is added last. Neither host takes configuration switches in
practice (the CLI's arguments go to System.CommandLine), so this was accepted
rather than coupling the translator to the environment provider's type.

### Decisions handed over by T13 and T31

1. **Native data directory.** The code default is now
   `DataLocations.DefaultDataDirectory`: `%LOCALAPPDATA%\FoulFilterNet` on
   Windows (`~/.local/share/FoulFilterNet` on Linux), not `/data`. It is absolute,
   writable without elevation, and the same whichever directory a terminal is
   in, which is what lets the two hosts share a transcript cache. `DATA_DIR`
   moves it. `BadWordsPath` now defaults to
   `bad_words.txt` *inside the data directory* rather than a fixed
   `/data/bad_words.txt`, so moving the data moves the list. `appsettings.json`
   lists every `Storage` key blank, and blank means default.
2. **The CLI shares Web's configuration.** `FoulFilterNet.Cli.csproj` links
   `src/FoulFilterNet.Web/appsettings.json` into its output, and the CLI's host
   reads it from `AppContext.BaseDirectory` instead of the working directory -
   one file, found wherever the terminal is. Its transcript cache is resolved
   from the same `Storage` keys as Web's (`TRANSCRIPT_DIR`, else
   `<DATA_DIR>/transcripts`, else the per-user default), so a file transcribed by
   either host is a Resume hit for the other. The Python CLI ignored `DATA_DIR`;
   honouring it is the deliberate change. `FoulFilterCommandLine.ToRequest`
   now takes a configuration lookup by **.NET key**, not a raw environment lookup.
   `Transcription:ModelDirectory` (`models`) is still resolved against the
   working directory, as T13 left it.
3. **`Whisper.net.Runtime.Cuda12` stays undeclared.** `Whisper.net.Runtime.Cuda`
   1.9.1 is built with the CUDA **13** toolchain and needs a driver that
   supports 13.x (>= 580). The target host reports driver **595.79** on the RTX
   3080 Ti and has already run the Cuda runtime natively, so the 12 build would
   never be selected on this machine. Declaring it would add another ~170 MB
   native library per platform to every build output. If this ever runs on a
   host whose driver predates CUDA 13: declare the package and reference it from
   `FoulFilterNet.Transcription`. Until then Auto quietly falls back to the CPU on such a host,
   and `RuntimeOptions.LoadedLibrary` in the log says so.

### Running natively (Windows)

```powershell
$env:Transcription__ModelDirectory = "$PWD\models"   # reuse the weights at the repository root
dotnet run --project src/FoulFilterNet.Web   # launch profile binds http://localhost:8000
```

Put `bad_words.txt` in `%LOCALAPPDATA%\FoulFilterNet` (or set `DATA_DIR` /
`BAD_WORDS_PATH`). The relative `models` default resolves against the working
directory, and `dotnet run` runs from `src/FoulFilterNet.Web`, hence the
explicit model directory above; without it Web downloads the model there on
first use. Verified on this host both ways - the built DLL, and `dotnet run`
from the repository root (`/` and `/config` both 200, then stopped). With
`DATA_DIR`, `WHISPER_MODEL=small`, `AI_ENHANCE=True`
and `ALIGN_DEVICE=cpu` set, `GET /` served the UI (200) and `GET /config`
answered 200 with `whisper_model: openai/whisper-small` and `ai_enhance: true`
(Local mode needs no key); the data directories were created under `DATA_DIR`,
and the `ALIGN_DEVICE` warning was logged. The CLI loaded the copied
`appsettings.json` and logged the same warning.

## T31 output — what T32 and T33 need to know

`foulfilter` (`src/FoulFilterNet.Cli`) is `find_and_remove.py` argument for
argument, composing the same engines Web does. Verified end to end on this host:
`single_hit.mp3` with `large-v3-turbo` found `damn` at 3.33-4.19 s padded, on
the **Cuda** runtime, in 16 s wall clock including the cold model load.

- **`System.CommandLine` 2.0.12 is the post-GA API.** `RootCommand.Add` for
  arguments and options, options configured through object initialisers
  (`Description`, `HelpName`), `AcceptOnlyFromAmong`, `Command.SetAction((parseResult,
  ct) => ...)`, `Command.Parse(args).InvokeAsync(new InvocationConfiguration { ... })`,
  and `ParseResult.GetValue` / `GetRequiredValue`. `SetHandler` and the beta
  shapes do not exist.
- **Parsing and mapping never run anything.** `FoulFilterCommandLine.ToRequest`
  turns a `ParseResult` plus an environment lookup into a `JobRequest`, which is
  how the precedence matrix is tested as a unit. `--no_edit` is `Render = false`.
- **Precedence is the Python's whole chain**: `--censor_method`, then `--bleep`,
  then `--delete`, then `CENSOR_METHOD`, then silence. An unrecognised variable
  falls back to silence rather than failing the run.
- **One deliberate departure**: `--censor_method delete` is accepted. The
  Python's `choices` rejected it while its environment variable accepted it, so
  the flag and the variable disagreed about a word in every legacy `.env`.
- **The CLI never downloads a model.** It wires `WhisperModelSource` without an
  acquisition delegate, so missing weights fail with the path it wanted. Web
  downloads on first use; a terminal run should not pull 1.6 GB silently.
- **Configuration**: `Host.CreateApplicationBuilder` reads `appsettings.json`
  from the working directory and the environment, so `Transcription__Model`,
  `Transcription__ModelDirectory`, `CENSOR_METHOD` and `TRANSCRIPT_DIR` all work.
  The CLI ships no `appsettings.json` of its own — T32 should decide whether it
  shares Web's. `TRANSCRIPT_DIR` defaults to the Python's `/data/transcripts`,
  which on native Windows means the root of the current drive; T32 owns that
  default too.
- **Failures are one line and an exit code**: 1 for an unreadable or
  unrecognised file or a failed job, 130 for a cancelled one. The probe sits
  inside the handled region, so a missing file is not a stack trace.
- **The scratch directory is left behind** (`.<name>_scratch` beside the
  output), exactly as the Python left it: `--debug` writes `transcript.txt`
  there, and that is where a user looks for it. Web's scratch is wiped at startup
  by T30; nothing wipes the CLI's.

## T13 output — what T31, T32, T33 and T34 need to know

Transcription is real, and `PendingTranscriber` is gone. `WhisperTranscriber`
owns everything around inference (conversion, Rescan padding, rebasing,
temporary-file cleanup) and `WhisperNetEngine` owns inference itself (model
lifetime, device selection, token joining). `Program.cs` puts the engine inside
`ReleasePolicyTranscriber`, exactly where the placeholder used to sit, so the
`UNLOAD_MODELS_AFTER_JOB` flag still decides whether a release reaches the model.

- **The Whisper.net 1.9.1 API, verified against the installed package** rather
  than against any documentation:
  - Word timestamps come from `WhisperProcessorBuilder.WithTokenTimestamps()`
    (no argument). There is **no word-level API**: `SegmentData.Tokens` is a
    `WhisperToken[]`, and `WhisperToken` is a class of public **fields** whose
    `Start`, `End` and `DtwTimestamp` are raw whisper.cpp **centiseconds** —
    unlike `SegmentData.Start`/`End`, which are `TimeSpan`. Reading the token
    fields as milliseconds would place every word a hundred times too early.
  - **DTW word timestamps are a factory option, not a processor one.**
    `WhisperFactoryOptions` is a struct (start from `.Default`) carrying
    `UseGpu`, `UseDtwTimeStamps` and `HeadsPreset`, and DTW produces nothing
    without a `WhisperAlignmentHeadsPreset` that matches the model — hence
    `WhisperModelFiles.AlignmentHeadsFor`.
  - **Device selection is an order of native runtimes**, process-global and read
    only while the first factory loads: `RuntimeOptions.RuntimeLibraryOrder`, a
    `List<RuntimeLibrary>` on a static class, over `Cpu, Cuda, Cuda12, Vulkan,
    CoreML, OpenVino, CpuNoAvx`. "CUDA if usable, else CPU" *is* that order, and
    forcing CUDA is the same order with no CPU entry left — so an unusable card
    fails to load a model instead of quietly transcribing at CPU speed.
    `RuntimeOptions.LoadedLibrary` afterwards says which one won, and it is
    logged at Information.
  - `WhisperFactory` is `IDisposable` and holds the model; a `WhisperProcessor`
    is built per transcription. `ProcessAsync(Stream, ct)` yields
    `IAsyncEnumerable<SegmentData>` and wants 16 kHz mono PCM WAV.
- **Token joining needed two things these notes did not predict.** First token's
  start to last token's end is the right shape, but on `t0`/`t1` it is not
  accurate enough — 0.31 s mean and 0.90 s worst-case error, which escapes the
  hit padding and would have left profanity audible. The DTW instants are about
  three times better *and* mark where a token **ended**, so a word starts at the
  instant of the token *before* it (reading them as starts puts every word ~0.3 s
  late). Second, whisper.cpp reports `t0 == t1` for whole words often enough to
  matter — 9 of the fixtures' words, including "Long" and "horse" — and
  `aligner.py`'s rule of dropping those costs **detection**, so they are kept
  with a minimal span instead and the padding covers the difference.
- **`IAudioPreparer.PadStartAsync(path, 0)` is the conversion path.** The frozen
  contract has no "render this as an analysis WAV" member, and padding by zero is
  exactly that (`adelay=0|0` plus the mono 16 kHz render), which makes the first
  pass and the Rescan Pass one code path with a different offset. Nothing was
  changed for T13; if that contract is ever revisited, the honest signature is
  `ToAnalysisWavAsync(path, offsetSeconds)`.
- **Weights.** `Transcription:ModelDirectory` (default `models`) says where GGML
  weights live, and `WhisperModelSource` resolves `ggml-<size>.bin` there. It
  downloads only when it is constructed **with** an acquisition delegate, into a
  `.downloading` temporary that is then moved into place, so an interrupted fetch
  cannot leave a truncated model that loads and mis-transcribes. Web wires the
  real downloader, so **a first job on a fresh machine fetches the model** (1.6 GB
  for `large-v3-turbo`). Weights are gitignored and must never be committed.
- **CUDA verified (2026-09-17).** T13 measured on the CPU because the host had no
  CUDA toolkit runtime; with it installed, Whisper.net's loader picks the `Cuda`
  runtime unprompted. `RUN_GPU_TESTS=1` over the Transcription tests passes all
  192 with none skipped in 5.6 s - model load plus all seven fixtures - where
  the CPU needed about 28 s for one 8 s fixture. The CLI's end-to-end run on
  `single_hit.mp3` reproduced ADR-0006's boundaries to the millisecond, so the
  timestamps really are backend-independent. **`Whisper.net.Runtime.Cuda12` is
  still undeclared** in `Directory.Packages.props`; it only matters on a host
  with 12.x drivers, and T32 owns that decision.
- **Opt-in GPU tests.** `RUN_GPU_TESTS=1 dotnet test FoulFilterNet.slnx` with
  weights in `models/`; `FOULFILTER_MODEL_DIR` and `FOULFILTER_TEST_MODEL`
  override where and which. Nine facts, all passing against `large-v3-turbo`, and
  they are wired with **no** download delegate so they can never fetch anything.
  CI is unaffected — skipped by default, like the live-LLM four.

## Contracts (frozen at T02)

In `FoulFilterNet.Domain`:

- Artifacts: `Segment`, `Word`, `Candidate`, `Hit`, `Transcript`,
  `TranscriptionResult`, `MediaInfo`
- Enums: `CensorMethod`, `MediaKind`, `SmartCutOutcome`, `SmartCutMode`
- `Times` — rounding plus the two filtergraph formatters. **Use these, never
  `ToString()`**; `Times.ToRepr(1.0)` is `"1.0"` where C# would give `"1"`.
- Jobs: `JobProgress`, `JobRequest`, `JobSummary`, `JobCancelledException`
- Smart Cut: `SmartCutDecision` (three-valued: KeepOriginal / Reject / Adjust),
  `SmartCutOptions`

In `FoulFilterNet.Domain.Abstractions`: `ITranscriber`, `IAligner`,
`ISmartCutAdvisor`, `IMediaProber`, `IAudioPreparer`, `IMediaEditor`,
`ITranscriptStore`, `IMediaPipeline`.

If one of these is wrong, **report it — do not change it**. Six streams write
test doubles against these.

## Stream A output (T03–T06) — what the rest of the port can use

New public types in `FoulFilterNet.Domain`, all pure and static-or-trivial to
construct. No frozen contract was touched.

- `Tokenizer.Tokenize(text)` — the `[a-z0-9']+` token list over lowercased text.
  `Tokenizer.Normalize(text)` is those tokens space-joined: the one spelling
  everything else compares against.
- `BadWordsList.FromLines(lines)` — normalization plus the empty-list check.
  `Contains(phrase)` expects an already-normalized phrase.
- `PhraseMatcher.FindCandidates(segments, badWords)` and
  `PhraseMatcher.FindHits(words, badWords)`.
- `HitMerger` / `HitPadding` — `new HitMerger().Merge(hits)` uses the 0.15/0.25
  defaults. Padding is injectable so T21 does not have to hard-code it.
- `SmartCutMapper.Map(startIndex, endIndex, contextWindow, centerIndex, allowWidening)`
  returns a `SmartCutDecision`. **T16**: parse the response to two ints and call
  this; `SmartCutMapper.RejectIndex` is the `-1` sentinel. It throws
  `ArgumentException` on an empty window (Python raised `IndexError` there and
  the caller swallowed it), so T18 must map any throw to
  `SmartCutDecision.KeepOriginal`.

Two deliberate departures from the Python, both noted in the commits:

1. **`FindHits` normalizes each word before matching.** The Python compares the
   aligned word verbatim, relying on `aligner.py` having lowercased and stripped
   it; a word still carrying punctuation ("Hell,") silently fails to match.
   Whisper.net emits exactly that, so T13/T14 do not have to sanitize word text
   for matching to work.
2. **`BadWordsList` throws only when no line is usable** (all blank or all
   comments), exactly as `load_bad_words` does. A list whose every entry is
   longer than three tokens is *not* an error — it simply matches nothing, which
   is the Python's behaviour. Worth a second look if that ever bites.

`merge_hits` was ported faithfully, finding 2 included: T20 still owns
reconciling Candidates to Hits by time proximity. Nothing in `HitMerger` blocks
that — it takes and returns plain `Hit` lists.

## Stream D output (T15–T18) — what T21 and T29 need to know

`FoulFilterNet.SmartCut` is complete and wired for DI. No frozen contract was
touched; `ISmartCutAdvisor` was sufficient exactly as written.

- **Register with `services.AddSmartCut(configuration)`** (T29/T32). It binds the
  `SmartCut` section, registers a named `HttpClient` with a 240 s timeout, and
  resolves **one** `ISmartCutAdvisor`. T21 injects that and calls it for every
  hit; **there is no flag to check in the pipeline.**
- **Disabled, or enabled-but-unusable, resolves `NoOpSmartCutAdvisor`** —
  `IsEnabled` false, every hit answered `KeepOriginal`, never `Reject`. "Unusable"
  means Google mode with no API key or no model, or Local mode with an
  unparseable URL; each logs one warning at startup rather than failing.
  A local server that simply is not listening cannot be detected at startup, so
  that degrades per hit instead: the transport reports it unavailable and the hit
  keeps its original timestamps.
- **`GET /config` should report `ISmartCutAdvisor.IsEnabled`**, not the raw flag —
  that is what makes the UI badge honest when the key is missing (finding 1).
- **The Google API key never comes from appsettings.** `AddSmartCut` resolves a
  `GoogleApiKeySource` delegate that reads the `GOOGLE_API_KEY` environment
  variable and nothing else. *(Originally it consulted configuration first, which
  let a committed `appsettings.json` entry supply the key - fixed, see "API key
  hardening".)* Tests substitute the delegate; nothing logs the key.
- **`RefineAsync` never throws**, including for an empty context window, which it
  short-circuits before `SmartCutMapper.Map` can reject it — no LLM call is spent
  on one either.
- **T21 owns building the context window**: `SmartCutOptions.ContextRadius`
  (default 11) words either side, and the `centerIndex` of the target within it.
  `allowWidening` is true only for `remove` on audio (ADR-0004).
- Live-LLM scenarios ported from `Legacy/src/test_ai_filter.py` live in
  `LiveLlmSmartCutTests` and are skipped unless `RUN_LIVE_LLM_TESTS` is set, the
  same gate the Python used. CI has no LLM and no network; every other transport
  test drives a fake `HttpMessageHandler`.

## T29's front end (and the wiring T21 has now closed)

The front end ported across untouched, as predicted: `index.html`, `app.css` and
`app.js` are byte-identical to `Legacy/src/static`, served at `/` with the assets
mounted at `/static`. **No API change was needed** - every field and spelling the
UI reads (`job_ids`, `detail`, `filename`, `ai_enhance`, `max_upload_mb`, the
unnamed SSE events) is already what the endpoints produce.

Both debts T29 left with the orchestrator are **closed by T21** (`71e4ce5`):
`Program.cs` calls `services.AddSmartCut(configuration)`, and `GET /config`
reports `ISmartCutAdvisor.IsEnabled` rather than the raw flag - so turning the
flag on without a key no longer produces a dishonest badge. That was the last
live half of finding 1.

## T22 output — what T13, T14 and T32 need to know

`UNLOAD_MODELS_AFTER_JOB` is honoured after every job. The policy is split the
way Stream D split the Smart Cut flag, and for the same reason: **there is no
flag to check in the pipeline.**

- **`MediaPipeline.RunAsync` releases unconditionally, in a `finally`**, so a
  job that threw or was cancelled hands its VRAM back exactly as a finished one
  does - including a job cancelled before it loaded anything. The release runs
  *after* the render, because the engines have to stay usable while the file is
  still being written.
- **`ReleasePolicyTranscriber` (in `FoulFilterNet.Transcription`) owns the
  flag.** It wraps `ITranscriber`, delegates `ReleaseAsync` only when
  `TranscriptionOptions.UnloadAfterJob` is true, and passes both transcribe
  calls straight through. `Program.cs` registers it around the transcriber, so
  **T13 replaces `PendingTranscriber` inside that registration and leaves the
  wrapper where it is** - registering a bare `ITranscriber` would silently drop
  the flag.
- **Three properties T13's `ReleaseAsync` must have**: idempotent (it is called
  after every job, and the tests call it twice), safe when no model was ever
  loaded (a job that resumed a cached transcript never transcribed, and must not
  fail on the way out), and cheap enough to sit on the critical path of every
  job, because that is where it now sits.
- **A failed release never changes a job's outcome.** Each engine is released
  independently and any throw is logged at Warning and swallowed, exactly as
  `_release_models_if_configured` did: a wedged driver must not turn a finished
  job into a failed one, nor replace the failure a failed job needs to report.
- **The aligner is released too**, because the Python released both models and
  `IAligner` carries the same `ReleaseAsync`. `PassThroughAligner` holds nothing,
  so this is free today - but **if T14 ever puts a real model behind that seam it
  needs its own flag-honouring wrapper**, or it will unload regardless of the
  flag. That wrapper is the one piece of this policy deliberately left unwritten:
  there is no implementation yet that would exercise it.
- **The harness carries the seam for this**: `PipelineHarness.EngineCalls` is the
  ordered list of transcribe / render / release calls a test asserts against, and
  `ReleaseThrows` makes releasing fail the way a wedged driver would.

## T21 output — what T22, T13 and T31 need to know

`MediaPipeline` in `FoulFilterNet.Pipeline` is the whole spine: probe, extract
audio, resume-or-transcribe, optional rescan, match, align, reconcile, merge,
refine, render. It reports the Python's exact stage names and percentages and
re-checks cancellation at every checkpoint, not merely between stages.

- **It takes a `TranscriptStoreFactory` delegate**, not an `ITranscriptStore`,
  because the store is scoped to the request's transcript directory and the
  pipeline is a singleton. Tests assert which directories it asked for.
- **Alignment is all-or-nothing (ADR-0001)**; a candidate the aligner never
  placed is logged and censored at its segment estimate (`HitReconciler`,
  finding 2). *(Corrected in T33: this line used to say such a candidate was
  dropped, which the code never did.)*
  Widening is allowed only for `remove` on audio (ADR-0004).
- **It releases the engines in a `finally`** - closed by T22, which also covers
  the failure and cancellation paths rather than only the happy one.
- **Transcription is the only engine still stubbed.** `PendingTranscriber` in Web
  throws `NotSupportedException` with a message the UI shows; its `ReleaseAsync`
  is a deliberate no-op because it holds no VRAM. T13 replaces the registration
  in `Program.cs` and nothing else. A file whose transcript is already cached
  runs end to end today (ADR-0002), which is how the resume path is exercised.
- **Logging is `[LoggerMessage]`-generated** throughout; the Pipeline project
  takes `Microsoft.Extensions.Logging.Abstractions` only.

### Why this one was salvaged rather than discarded

The third usage limit killed T21 mid-verification, and the standing policy is to
discard ambiguous uncommitted work. This was the documented exception: the tests
were demonstrably written first (the agent recorded them red against
`NotImplementedException`), the implementation was complete rather than a
skeleton, and the build failed on **analyzer rules only** - five CA1873 and one
CA1068, both mechanical. Fixing those took the suite from 721 to 827 passing
with nothing else changed, which is the evidence that the salvage was sound.

## T19 output — what T21 needs to know

`TranscriptStore` in `FoulFilterNet.Pipeline` implements the frozen
`ITranscriptStore` against a directory handed to its constructor
(`new TranscriptStore(request.TranscriptDirectory)`).

- **`SaveAsync` keys the file off `transcript.FileHash`, not off a separate
  argument.** T21 must build the `Transcript` with the digest that
  `ComputeHashAsync` returned; the `baseName` argument only supplies the
  human-readable half of the file name and is truncated to 80 characters and
  scrubbed to `[A-Za-z0-9-_.]` exactly as the Python did.
- **Nothing a cache entry can contain will fail a job.** Unreadable, unparseable,
  wrong schema version, or an inner `file_hash` that disagrees with the lookup
  key are all misses; the worst case is a re-transcription. Cancellation is the
  one thing that propagates, so a cancelled job stops instead of falling through
  to the GPU.
- **One digest keeps one file.** Saving again (T21 saves after alignment)
  replaces the earlier entry rather than leaving a word-less transcript beside
  the refined one. Writes go to a `.writing` temporary and are then moved into
  place, so an interrupted save cannot poison the cache.
- The store takes no logger - the Pipeline project has no logging dependency.
  The Python logged "Reusing persisted transcript" at the call site, and that is
  where it still belongs, in T21.

## T20 output — what T21 needs to know

`HitReconciler` in `FoulFilterNet.Pipeline` replaces the hit-confirmation block
in `pipeline._run_job_impl`. One call does the whole stage:

```csharp
var hits = new HitReconciler().Reconcile(candidates, words, badWords);
hits = new HitMerger().Merge(hits);
```

- **It calls `PhraseMatcher.FindHits` itself**, so T21 hands it the aligned words
  rather than pre-computed hits. It pads and merges nothing - that stays
  `HitMerger`'s job, run afterwards, exactly as the Python ordered it.
- **The proximity tolerance is 0.40 s**, the pre-padding plus the post-padding,
  which is the gap at which `HitMerger` fuses two windows. Inside that distance
  the two possible decisions produce the same final cut, so the tolerance sits
  exactly where the choice starts to matter. A reconciler built with a custom
  `HitPadding` derives its tolerance from that padding - if T21 ever passes
  custom padding to the merger, pass the same padding here.
- **A fallback hit has a null `WordIndex`**; an aligned one carries the index of
  the word it came from. Smart Cut's context window is built from word indices,
  so for a fallback there is no exact index to trust - the Python's
  `_context_window` picked the word whose start was nearest the hit, and that
  approach still works for these.
- Coverage requires the same phrase *and* proximity. Position alone would let one
  word's aligned Hit suppress a different word's Candidate at the same moment,
  which is the same class of bug as finding 2 in the other direction.

## Open questions

- ~~Whisper.net DTW boundary error vs the wav2vec2 forced aligner it replaces.~~
  **Answered in T13 — see [ADR-0006](adr/0006-whisper-net-collapses-transcription-and-alignment.md).**
  Measured against the manifest: 0.107 s mean / 0.242 s worst start error and
  0.069 s / 0.207 s at the end, with every one of the 11 planted hits inside the
  0.15/0.25 s padding (worst late start 0.070 s, worst early end 0.207 s). So
  `PassThroughAligner` stays and T14's seam needs no real implementation. The
  answer holds **only** for the DTW pass with its instants read as token ends:
  whisper.cpp's older `t0`/`t1` heuristic errs by 0.90 s at worst, which the
  padding does not absorb.
- ~~**CUDA has never actually run on this host.**~~ **Answered 2026-09-17** -
  with the CUDA runtime installed Whisper.net loads `Cuda` unprompted, and the
  GPU tests and the CLI reproduce the CPU boundaries; see the T13 output section
  and ADR-0006's addendum. *(T34: close, not identical; one fixture word differs
  by 20 ms - see the T34 output section.)*
- **`HitReconciler`'s 0.40 s tolerance vs DTW words.** T34 found the audiobook's
  segment-interpolated Candidate 0.78 s from its aligned word, so the pipeline
  censors an extra ~0.7 s of speech there. Over-censoring only; a candidate for
  its own task, measured with `foulfilter-eval`.
