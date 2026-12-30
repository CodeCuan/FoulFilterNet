# FoulFilterNet

Automated profanity removal for audio and video files, built for long-form media
such as audiobooks, podcasts and films. Upload files in the browser (or run one
from the terminal), and every word or phrase on your Bad Words List is made
inaudible — silenced, bleeped, or cut out — with the picture of a video left
untouched. A Chrome extension does the same to a **YouTube video as you watch
it**, without editing anything.

It transcribes with [Whisper.net](https://github.com/sandrohanea/whisper.net)
(whisper.cpp) on an NVIDIA GPU, matches the transcript against the list, and
edits the audio with FFmpeg. An optional LLM pass (Smart Cut) can widen a cut to
a whole idiom or reject a false positive.

This is a .NET 10 port of
[FoulFilter](https://github.com/therealmichaelberna/FoulFilter) by
[@therealmichaelberna](https://github.com/therealmichaelberna), the Python
original and the behavioural reference; credit for the design and the domain
it carries over belongs there. Paths such as
`Legacy/src/pipeline.py` in comments and docs name files in that repository.
The domain vocabulary is in [CONTEXT.md](CONTEXT.md).

## Prerequisites

- **.NET SDK 10.0.400** or a later 10.0 feature band (see [`global.json`](global.json)).
- **FFmpeg** with `ffmpeg` and `ffprobe` on `PATH`. Developed and tested on
  9.1; 6.1 and later work (the editor picks how to hand FFmpeg its filtergraph
  script from `ffmpeg -version`).
- **An NVIDIA GPU with the CUDA 13 runtime** for GPU speed. Whisper.net's CUDA
  build is compiled against CUDA 13, so it needs a driver that supports 13.x
  (580 or newer) and the CUDA runtime libraries installed on the host. Without
  them transcription falls back to the CPU: it works and produces the same
  timestamps, but it is much slower (about 28 s for an 8 s clip on the CPU, where
  the GPU transcribes all seven test fixtures, model load included, in about
  6 s). The log line `Transcription model ready on the {Runtime} runtime` says
  which one was loaded.
- **Whisper GGML weights** — see below.
- For web video only: **yt-dlp** and **Deno** on `PATH`, and **Chrome** — see
  [Watching web video](#watching-web-video).

## Model weights

Transcription needs a GGML weights file named `ggml-<model>.bin` in the
directory `Transcription:ModelDirectory` names (default `models`). **A relative
path is resolved against the process's working directory**, so set an absolute
one when running from anywhere other than the repository root.

- **Web downloads a missing model on the first job** (from Hugging Face, via
  Whisper.net), into a temporary file that is moved into place when complete.
- **The CLI never downloads.** With no weights it stops with
  `No Whisper weights for '<model>'. Install 'ggml-<model>.bin' in '<directory>'.`
  and exit code 1. Run a job through Web once, or place the file by hand.

`Transcription:Model` picks the file: `base` (the default) means `ggml-base.bin`,
`large-v3-turbo` means `ggml-large-v3-turbo.bin`. Recognised names are `tiny`,
`base`, `small`, `medium` (each also with `.en`), `large-v1`, `large-v2`,
`large-v3` and `large-v3-turbo`; the Hugging Face spelling (`openai/whisper-base`)
works too. Approximate sizes: base ~142 MB, small ~466 MB, medium ~1.5 GB,
large-v3 ~2.9 GB, **large-v3-turbo ~1.6 GB** (the only one measured here, and the
model ADR-0006's measurements used).

Weights are gitignored (`models/`, `*.bin`) and must never be committed.

Web asks for `large-v3-turbo` in
[`appsettings.json`](src/FoulFilterNet.Web/appsettings.json), and its default
launch profile
([`launchSettings.json`](src/FoulFilterNet.Web/Properties/launchSettings.json))
points `Transcription__ModelDirectory` at this machine's `models` folder. So
running Web from the IDE or `dotnet run --project src/FoulFilterNet.Web` uses
turbo with no environment variables, while the checked-in configuration keeps
no machine-specific path. Running it any other way needs that directory set —
see [Running the web app](#running-the-web-app).

## The Priority Word Pass

When two people talk over each other, Whisper transcribes the dominant voice and
leaves the other one out, so a swear the second speaker says never reaches the
transcript and nothing downstream can cut it. The **Priority Word Pass** is a
second, prompted hearing of every transcription window in 5-second sub-windows,
from which only **priority words** — the F-word family by default — are kept and
added to what the primary pass heard. It found 29 of the 33 planted swears in
the crosstalk fixtures where the primary pass alone found 18;
[ADR-0008](docs/adr/0008-crosstalk-priority-word-pass.md) has the measurements
and what else was tried.

It applies everywhere: file jobs, the CLI and web video alike, and it is **on by
default**.

- **The default list** is built in: `fuck`, `fucks`, `fucking`, `fuckin`,
  `fucked`, `fucker`, `motherfucker`.
- **To use your own**, put `priority_words.txt` next to `bad_words.txt` in the
  data directory (same format: one entry per line, `#` comments), or name a file
  with `Transcription:PriorityWordsPath`. Single words only — multi-word lines
  are ignored. An empty file turns the pass off.
- **To turn it off entirely**, set `Transcription:PriorityPass=false`.
- **The Bad Words List still decides what is censored.** A priority word that is
  not on your Bad Words List is transcribed and then ignored like any other
  word: priority words only change what is *heard*.

**Hits on priority words are cut wider.** Word timestamps under crosstalk are
loose — a masked word can collapse to a 10 ms point up to 0.47 s after it was
spoken — so a Hit that is or contains a priority word is grown backward from its
reported end to at least 0.64 s (`Transcription:PriorityMinimumCutSeconds`) and
then padded 0.25 s before and 0.5 s after (`Transcription:PriorityPaddingPre`
and `PriorityPaddingPost`), instead of the usual 0.15 s / 0.25 s. A typical
F-word cut made this way is about 1.4 s long rather than 0.8 s. Every other word
keeps the ordinary padding.

**Unless the timing can be believed.** A priority word timed at 0.25 s or longer was
not one crosstalk collapsed, so it is padded 0.2 s / 0.45 s and not grown: about 1 s
in all. "motherfucker" is never believed, because it can be timed from its second
half. This applies only while the three numbers above are the shipped ones; change
any of them and every priority word is cut the way you set.

**No single word is taken to be longer than 1 s**, on the priority list or not. The
aligner sometimes stretches a word over the silence before it, so only its last
second is cut.

**The five tuning numbers are configuration**, in the same `Transcription`
section: the three above, and the sub-window length and step
(`Transcription:PrioritySubWindowSeconds`, default 5 s, and
`PrioritySubWindowStepSeconds`, default 2.5 s). Every one of the five falls back
to its default when it is left out or set to `0`; a negative value, one that is
not a number, or a step longer than a sub-window stops the host at startup with
the key named. The cut values move Watch's Coverage guard with them, so the
browser still never plays audio a later window could cut into.

> **The sub-window values trade speed against detection**, and the shipped ones
> are the values [ADR-0008](docs/adr/0008-crosstalk-priority-word-pass.md)
> measured. A shorter sub-window or step is more inferences per window; a longer
> one is fewer, and hears less. Changing them is an experiment to be scored with
> [the evaluation harness](#evaluating-against-the-fixtures), not a knob with a
> better setting waiting.

**It costs about four times the transcription time.** A 28-second window becomes
one primary inference plus ten short prompted ones. On an RTX 3080 Ti with
`large-v3-turbo` a window takes about 2.8 s instead of 0.7 s — still about 7×
faster than real time — and each open audio holds a second whisper state (a
Watch Session and a batch Job at once used about 2.4 GB of VRAM in total). For
web video it adds about 4.5 s to the first view; see
[How long the first view takes](#how-long-the-first-view-takes). Turn it off if
you would rather have the speed and do not care about crosstalk.

## Running the web app

```powershell
dotnet run --project src/FoulFilterNet.Web
```

Open <http://localhost:8000>, drop files, pick a censor method, upload. Jobs run
one at a time and report progress live.

`dotnet run` applies `src/FoulFilterNet.Web/Properties/launchSettings.json`,
which sets the Development environment and binds
**<http://localhost:8000>** — the address the Chrome extension expects, and the
only localhost origin its manifest asks permission for, so debugging from an
IDE serves the extension without any extra argument. Pass
`-- --urls http://localhost:9000` to bind somewhere else, and change the
extension's server URL to match.

The same file runs Web with `src/FoulFilterNet.Web` as its working directory.
That is why it also sets `Transcription__ModelDirectory` to an absolute path;
with the default relative `models` the weights would be downloaded into
`src/FoulFilterNet.Web/models`. Running Web without that profile means setting
it yourself:

```powershell
$env:Transcription__ModelDirectory = "$PWD\models"
```

Web reads the Bad Words List from `bad_words.txt` in the data directory —
`%LOCALAPPDATA%\FoulFilterNet` on Windows, `~/.local/share/FoulFilterNet` on
Linux — unless `Storage:BadWordsPath` says otherwise. Nothing is seeded there;
the original's
[`data/bad_words.example.txt`](https://github.com/therealmichaelberna/FoulFilter/blob/main/data/bad_words.example.txt)
is a template. One word or phrase per line, `#` starts a comment, matching is case-
and punctuation-insensitive, and phrases of up to three words are supported. Phrases
are looked for first: with both `fuck` and `fuck off` on the list, "fuck off" is one
cut over both words, and a "fuck" anywhere else is still cut by itself. A longer line
is ignored.

The data directory also holds `uploads/`, `outputs/`, `scratch/`,
`watch-audio/`, `flags/` and the transcript cache `transcripts/`. On startup Web
empties `uploads/` and `scratch/`; the rest are kept.

`flags/` holds what you flagged while watching, and the swears you added from a
video: a record (`<id>.json`) and up to 50 s of the video's audio (`<id>.flac`)
each. Beside them are two test sets for the evaluator, `manifest.json` (the reviewed
ones) and `clips.json` (all that have audio, with no answers), and `variants/`, the
reports you make to [compare ways of cutting](#comparing-ways-of-cutting). They say
what you watch and hold other people's audio, so they never leave this folder, and
stay until you delete them on the review page (reports you delete yourself). See
[docs/09-flag-review-plan.md](docs/09-flag-review-plan.md) and
[docs/10-real-clips-plan.md](docs/10-real-clips-plan.md). Do not run an older version
on the same folder at the same time: it skips the added swears, and rewrites
`manifest.json` without them (the records survive).

#### Flagging while you watch

Press **Flag** in the row under the YouTube player, after the swear count, the moment
something is wrong. It notes where the video is right then; the video plays on. Then say
which it was: **Missed a swear**, or **Bad cut** (not a swear, or silent for too long or
too short). That saves it. You can add a note, follow **Review** to open that flag in a
new tab, or just press **Flag** again for the next one.

*Not saved* says why, and **Retry** sends the same flag again without ever making two of
it. If you move to another video or another flag first, it keeps trying in the background
for a few minutes, as long as the tab is open; a note you had typed but not saved is sent
too. Flag is not available during an ad, and is hidden while FoulFilter is off. A service
from before this version cannot keep flags: restart it if the row says so.

#### Reviewing flags

Open `http://localhost:8000/review`, or follow the link on the upload page. The flags
still to review come first; `/review#<id>` opens one directly.

The green box under the waveform is the quick way to mark a swear. No verdict is needed
first:

- Play the clip, slowed to ¾, ½ or ¼ speed if that helps (`,` and `.` step it; the voice
  gets deeper), and press **Swear starts here** and **Swear ends here** as you hear them
  (`[` and `]`). It can keep playing.
- Or drag across the swear on the waveform and press **This is the swear**.
- **Hear just the swear** plays only what is marked, to check it. Drag a green edge to put it
  right.
- **Save and next** saves and opens the next clip.

If a cut has several swears, the box goes on to the next one after each. Placing a cut's
edges this way judges it *Right swear, cut too long or short*. The full set of controls:

1. **Listen.** *Play* plays the stretch being judged (5 s before the flag to 2 s after;
   drag its grey edges to change it) as the original, as it is cut today, or as you have
   marked it. Click the waveform to move the playhead, drag across it to select, and use
   the mouse wheel to zoom.
2. **Judge each cut** in the stretch: *Fine*, *Right swear, cut too long or short*, or
   *Not a swear*. The first two mark the swear where the filter heard it.
3. **Put the green edges where the swear really is.** Drag them, type a time, nudge a
   focused edge with the arrow keys (10 ms, or 1 ms with Shift), or press `[` and `]` at
   the playhead. *Play edge* plays 0.3 s either side of one. An edge the filter placed is
   dashed until you move or accept it, and saving waits for that. *Add a missed swear*
   marks one that was never cut.
4. **Save.** That says every swear in the stretch is marked. The page lists whatever still
   stops it. Space plays and pauses, Delete removes the selected swear, Ctrl+Z undoes.

*Stayed silent, but no cut here* is for sound that went away with no cut to blame. A
swear that is not on your Bad Words List is kept but not scored. The note is saved on its
own. *Everything recorded with this flag* shows the player's state, the settings and what
the filter heard, and copies it as JSON for a bug report.

#### Adding swears from a video

Flags only show what went wrong. For ordinary swears, open **Add swears from a video** on
the review page, paste a YouTube link, say how many (1 to 50) and press **Add**. It counts
up (*heard 4 of 10*) and then lists the clips, in the video's order. Leave the page open
until then; **Stop** or leaving it adds nothing.

- They are the video's first swears that you do not have a clip of yet, so asking the same
  video again gives the next ones. Swears close together share a clip, and one cut over two
  swears counts as two. A cut is never split, so you can get more than you asked for: a last
  cut over a burst of five made 2 into 6.
- They are swears today's filter *found*. They say nothing about the ones it misses.
- Review them like flags. The green edges start at the edges of the cut, which is wider than
  the swear, so expect to move both.
- If the video is already being filtered, because you are watching it, the page waits for
  that and leaves your viewing alone. It hears from where you are first, so the count can
  stay at 0 until nearly all of the video is heard. A couple of minutes after you stop
  watching, the page takes over.
- A video YouTube will not hand over without a sign-in is refused, with the reason.

Once a clip's review is saved, the page can also show how other ways of cutting do on it,
and play them. *All clips together* at the top of the list gives the totals. Both need the
reports described under [Comparing ways of cutting](#comparing-ways-of-cutting).

A web video watched part way keeps two things until it is finished, so coming
back to it — after the tab was closed, the session timed out, or the server
restarted or was updated — picks up where it was without downloading it again:
the windows already heard (in `transcripts/windows/`, a few hundred KB for a
feature-length video) and yt-dlp's download (in `watch-audio/<digest>/`, the
audio as YouTube serves it, roughly 50 MB an hour for Opus — not the analysis
WAV, which is rebuilt each time). Both are deleted as soon as the video's
transcript is saved. A video nobody comes back to for `Watch:AudioRetention`
(three weeks by default) has both deleted by a sweep that runs at startup and
daily after that.

A job saves each 28 s window it hears in `transcripts/windows/` as it goes, so
a long file whose job is cancelled, crashes or loses the machine picks up at
the first window it had not heard when it is run again — with the same model,
language and Priority Word Pass settings; change any of them and it starts
over. The windows are deleted once the whole transcript is saved. While it
hears them, the job's progress says which window it is on and roughly how long
is left.

`GET /health` answers `{"status":"ok"}`; `GET /config` shows the model, whether
Smart Cut is really in use, and whether web video is available.

`GET /activity` answers `{"lastRequestUtc": "...Z", "busy": false}` for a
launcher deciding whether the service is idle (docs/06-doorman-plan.md).
`lastRequestUtc` is the last request other than `/health` and `/activity`
themselves - startup until there is one - so polling never keeps the service
alive. `busy` is true while a job is queued or running, or a Watch Session is
still working (fetching, preparing or transcribing, and heartbeated within its
two-minute idle timeout); a complete session that is merely retained does not
count. The field names are camelCase, unlike the rest of the API, because that
is the launcher's contract.

## Running in Docker

The same Web host runs in a Linux container with the GPU, so a launcher
(Doorman) can start it when you want to watch something and stop it - freeing
the GPU memory the model holds - when you do not. Running natively, as above,
still works and needs none of this; the two share the data directory, so the
transcript cache is common to both. Do not run both at once: they want the
same port.

Prerequisites on Windows: Docker Desktop **with the WSL 2 based engine** (the
Hyper-V engine cannot reach the GPU, and asks before sharing each folder), and
an NVIDIA driver whose CUDA is 13.0 or later (`nvidia-smi` reports it).

```powershell
docker compose build        # the image: foulfilternet:latest
docker compose up -d        # creates and starts the container "foulfilternet"
curl http://localhost:8000/health
docker compose stop         # frees the GPU; the container stays for next time
docker compose start
```

The container is created with `restart: "no"`: it never starts by itself when
Docker Desktop does. It listens on 0.0.0.0:8000 inside and is published on
**127.0.0.1:8000** only; `AllowedHosts` stays localhost-only, which a browser
on `localhost:8000` satisfies. Another container on the `foulfilter` network
reaches it at `http://foulfilternet:8000` with a `Host: localhost` header.

Nothing large or personal is in the image. Two bind mounts, both compose
variables with defaults (copy `.env.example` to `.env` to change them; never
commit a `.env`):

| Variable | Default | Mounted at | Holds |
|---|---|---|---|
| `FOULFILTER_MODELS` | `F:/SourceCode/FoulFilterNet/models` | `/models`, read-only | the `ggml-*.bin` weights |
| `FOULFILTER_DATA` | `%LOCALAPPDATA%/FoulFilterNet` | `/data` | `bad_words.txt`, `priority_words.txt`, `transcripts/`, `uploads/`, `outputs/`, `scratch/`, `watch-audio/`, `flags/` |
| `FOULFILTER_MODEL` | `large-v3-turbo` | | `Transcription__Model` |
| `FOULFILTER_DEVICE` | `Cuda` | | `Transcription__Device`; `Cuda` so a container without the GPU fails rather than run five times slower |
| `FOULFILTER_PORT` | `8000` | | the host port on 127.0.0.1 |

One trap: a program started from a packaged (MSIX) Windows app - an IDE or
agent installed from the Store, say - may see a virtualized
`%LOCALAPPDATA%\FoulFilterNet` that Docker does not. The container always
mounts the real folder, the one an ordinary terminal sees.

Compose sets `Storage__DataDirectory=/data`, `Transcription__ModelDirectory=/models`
and the yt-dlp and Deno paths; any other configuration key can be added under
`environment:` with its `Section__Key` name.

The image is `nvidia/cuda:13.0.3-runtime-ubuntu24.04` (Whisper.net's CUDA
library is built with CUDA 13.0 and needs `libcudart.so.13` and
`libcublas.so.13`) with the .NET 10 ASP.NET runtime, BtbN's static FFmpeg build
of the `FFMPEG_BRANCH` release (9.1, checked against the release's checksums),
and the latest yt-dlp and Deno at build time. **Updating yt-dlp is a rebuild**:
`docker compose build --no-cache`, then `docker compose up -d` to replace the
container.

## Watching web video

The same service can filter a **YouTube video as it plays**, instead of editing
a file. Nothing is downloaded for you to keep and the picture never touches this
process: it runs as two streams ([ADR-0007](docs/adr/0007-web-video-two-streams.md),
[docs/04-web-video-plan.md](docs/04-web-video-plan.md)).

1. **Analysis, on the server.** Keyed by the video's ID, the service fetches its
   *audio only* with yt-dlp, converts it to a 16 kHz WAV and transcribes it
   window by window, publishing the Hits of each finished window as it goes.
2. **Live censoring, in the browser.** A Chrome extension routes the page's own
   `<video>` through Web Audio and closes the gain over each Hit, timed against
   `video.currentTime`. You watch YouTube's own HD stream, as normal.

### Prerequisites

Everything under [Prerequisites](#prerequisites) above, plus:

- **yt-dlp** on `PATH` (or named by `Sources:YtDlpPath`). It is a user-installed
  prerequisite like FFmpeg, and **keeping it up to date is your job**: YouTube
  changes, and an old yt-dlp fails to fetch. `yt-dlp -U` for the standalone
  build, otherwise your package manager.
- **Deno** on `PATH` (or `Sources:DenoPath`). Current yt-dlp needs a JavaScript
  runtime for YouTube; without one it only *warns* and the formats it wants are
  missing, so this is checked for explicitly rather than left to fail later.
- **Google Chrome**, for the extension.
- **Whisper weights**, as for a file job. `large-v3-turbo` is recommended:
  it is the model ADR-0006's and ADR-0007's measurements used, and the word
  boundaries the live gain is scheduled against are its DTW timestamps.

`GET /config` reports whether the two tools really run here, the way it reports
Smart Cut:

```powershell
(Invoke-RestMethod http://localhost:8000/config).web_video
```

```
available      : True
yt_dlp_version : 2026.08.19
deno_version   : 2.9.6
problem        :
```

When `available` is false, `problem` says which one could not be run and how to
point at it. The probe starts with the host and its answer is kept for 5 minutes
when it works and 30 seconds when it does not, so an install is picked up
without a restart, but not instantly.

### Starting the server for web video

```powershell
$env:Transcription__ModelDirectory = "$PWD\models"
$env:Transcription__Model = "large-v3-turbo"
dotnet run --project src/FoulFilterNet.Web
```

It binds <http://localhost:8000>, which is where the extension looks. The model
directory is set explicitly for the reason given above: `dotnet run` runs Web
with `src/FoulFilterNet.Web` as its working directory. Leave
`Transcription:UnloadAfterJob` at `false` so the model stays resident between
videos — the first view of the day pays for the load, the rest do not.

The service listens on localhost only, and `AllowedHosts` is
`localhost;127.0.0.1;[::1]`: a `Host` header naming anything else is refused
with a 400, so it cannot be reached through a LAN address or a hostname a web
page controls. The extension's own API is `POST /watch` (the heartbeat, which
starts the Watch Session and carries the playhead) and `GET`/`DELETE
/watch/youtube/{id}`.

### Installing the extension

1. Start the service.
2. Open `chrome://extensions` and turn on **Developer mode** (top right).
3. **Load unpacked**, and select the [`extension/`](extension) folder.
4. **Details → Extension options → Test connection**. It should say web video is
   ready; if not, it says what is missing.

Its options are: the **server URL** (`http://localhost:8000` by default — any
other origin is requested as a Chrome permission when you save it), **Filter
YouTube videos** on or off, **Hold each video until it can be filtered** (off
by default: videos play at once), the **censor method** (`silence` or `bleep`; there
is no `remove` live, as there is none for video files), what happens **when a
video being held cannot be filtered** (hold it and offer **Play now**, which is V1's
only answer), a **timing offset** of ±500 ms for a viewer whose output
latency needs it, and the launcher: **Switch FoulFilterNet on and off with
Doorman** (on by default) and the **Launcher (Doorman) URL**
(`http://localhost:8001` by default; another origin is requested as a
permission, like the server's).

**Switching it off.** A switch under the YouTube player (bottom right) and the
same switch in the toolbar popup turn filtering on and off; they stay in step.
Off, the extension leaves FoulFilterNet alone entirely — no calls, no overlay,
no held playback, the video's sound untouched — so it is quiet when the service
is not running. Switching it on again filters the current video without a
reload.

**Switching the service with it (Doorman).** With the container set up
([Running in Docker](#running-in-docker)) and Doorman running, the same switch
starts and stops the service itself: On asks Doorman to start the
`foulfilternet` container, and the video plays on, unfiltered, until it answers
(a few seconds; up to about 20 the first time), then is filtered without a
reload. The popup says *Starting FoulFilter…* meanwhile. With **Hold each video
until it can be filtered** on, the video waits instead, and the overlay says
*FoulFilterNet is starting*. Off asks Doorman to stop it, which frees the GPU memory.
Doorman stops it by itself after an hour unused, and the switch then reads Off
(the extension checks every minute while on, when the popup opens, and when a
watch page opens); the popup shows when that idle stop is due. If Doorman is
not running, or the container does not exist, the switch works exactly as
above, talking to the service directly, and the popup says so in one line —
which is how a native run behaves; turn **Switch FoulFilterNet on and off with
Doorman** off in the options to skip Doorman altogether.

The toolbar badge says what the extension is doing on that tab: `✓` filtering,
`…` preparing, `»` playing a part it has not heard yet, `AD` standing aside for an ad,
`MUTE` the miniplayer muted, `OFF` disabled, `!` something is wrong; its tooltip
says more. The switch under the player has a dot that says the same: green
filtering, amber catching up, blue preparing, red a problem, grey otherwise.
After the dot a small grey pill counts the swears censored in this video so
far, one per bleep or mute; its tooltip says how many have already played and
whether the whole video has been heard yet. It is hidden until the first
answer, while off, during an ad, and when the video could not be prepared.
**Flag**, after it, saves what the filter got wrong
([flagging](#flagging-while-you-watch)).
An overlay appears over the player only while playback is being held, gives the
reason, and offers **Play now** for that video (and **Enable sound** when
Chrome has suspended the page's audio until a click). **Play now** plays at
once without waiting, but the filter keeps listening: whatever it has heard is
censored, and a stretch it has not heard yet plays as it is until it catches
up.

[`extension/README.md`](extension/README.md) has the module layout, the rules
its code follows, and how to run its tests.

### How it behaves

- **A video plays at once.** The filter catches up behind it, so **swearing in the
  first seconds of a first viewing is heard**: until the service is up and has
  heard that part, it plays as it is, and the badge and dot say so (`»`, amber).
  The same goes for a jump to a part not heard yet. If the service cannot be
  reached or the video cannot be fetched, it plays unfiltered with a red `!`
  whose tooltip says why. The one hold left is Chrome suspending the page's
  audio, which would play in silence until a click.
- **Or have it held**, with **Hold each video until it can be filtered** in the
  options. Playback then holds while less than 8 seconds of
  filtered audio is ready ahead of the playhead, and is released once 30 seconds
  is (scaled by the playback rate, so 2× needs twice the media). On the
  reference machine that is about 9–10 seconds for a 60-minute video.
- **A video watched before plays at once**, from the Transcript cache, with
  every Hit known before the first frame.
- **Seeking** puts the window under the new playhead next in the queue, so a
  jump forward is filtered from where you landed rather than from the start.
- **Ads**: while YouTube is playing one, the gate and the filter both stand
  aside — nothing is held and nothing is censored.
- **The miniplayer is muted, not filtered.** Once you navigate away from a watch
  page nothing proves what that element is still playing, and a wrong guess
  would be audible.
- **Fail-closed, when holding.** With that option on, if the server is unreachable, the video cannot be fetched, it
  is a livestream, or the transcription cannot keep up, playback is held and the
  overlay says why. **Play now** releases it for that video only; filtering
  carries on behind it and catches up wherever it can.
- **Sessions are per video and shared**: two tabs on the same video share one
  session and one fetch. A session with no heartbeat for 2 minutes is cancelled,
  a complete one is kept for 30 minutes, and a failed one is kept for a minute
  before the next heartbeat retries it.

The **Bad Words List is the same file the file jobs use** (`bad_words.txt` in
the data directory, unless `Storage:BadWordsPath` says otherwise). It is reread
while a video is being watched, so adding or removing a word takes effect on the
next poll — a second or so — **without transcribing anything again**.

### Web transcripts in the cache

A web video's Transcript goes into the same cache as a file's
(`Storage:TranscriptDirectory`, default `<data>/transcripts`), keyed
`youtube-<id>` instead of a file hash: the file is
`youtube-<id>_<video title>.json`. That is what makes the second viewing
instant. Delete that one file to force the video to be listened to again.
Only a session that heard the whole video is saved, so a video you abandoned
halfway starts again.

### Configuration keys

| Key | Default | What it does |
|---|---|---|
| `Sources:YtDlpPath` | `yt-dlp` | Found on `PATH` unless this names it |
| `Sources:DenoPath` | blank (yt-dlp's own search) | Passed to yt-dlp as `--js-runtimes deno:<path>` |
| `Sources:CookiesFromBrowser` | blank (signed out) | Passed to yt-dlp as `--cookies-from-browser <value>`; see [Signed-in fetches](#signed-in-fetches) |
| `Watch:IdleTimeout` | `00:02:00` | No heartbeat for this long cancels the session |
| `Watch:CompletedRetention` | `00:30:00` | How long a complete session's snapshot is kept |
| `Watch:FailedRetention` | `00:01:00` | How long a failure is kept before a heartbeat retries |
| `Watch:SweepInterval` | `00:00:15` | How often expired sessions are dropped |
| `Watch:FirstAnswerWait` | `00:00:00.500` | How long the heartbeat that starts a session waits for the cache lookup, so a cached video is answered complete straight away |
| `Watch:AudioRetention` | `21.00:00:00` | An unfinished video's kept download and saved windows are deleted once no session has used them for this long |
| `Watch:AudioSweepInterval` | `1.00:00:00` | How often, after the one at startup, the disk is swept for downloads past `Watch:AudioRetention` |
| `Watch:Streams:Enabled` | `false` | Accept http(s) links at `POST /watch/stream`, for [Stremio](stremio/README.md) (prototype) |
| `Watch:DevFileProvider:Enabled` | `false` | **Development only — leave it off** |
| `Watch:DevFileProvider:Directory` | blank | The folder of fixture files the dev provider serves |
| `Watch:DevFileProvider:ExtensionDirectory` | blank | Where `extension/` is, for the harness page |

The Watch section sets only these; a session's scratch directory, the kept
downloads (`watch-audio/`), the transcript cache and the Bad Words List always
follow `Storage`, so there is one place to move the data rather than two that
can disagree.

> **`Watch:DevFileProvider` is for developing this tool, and must stay off.**
> Turned on, the service also accepts a `file` provider for the files in the
> configured directory and serves them, plus the end-to-end harness page and the
> extension's sources, under `/dev/`. It logs a `DEV FILE PROVIDER IS ON`
> warning at startup, and refuses to start if it is on with no directory. It is
> described in [docs/web-video-checklist.md](docs/web-video-checklist.md).

### How long the first view takes

Measured through the real HTTP API on an RTX 3080 Ti with `large-v3-turbo`
(the full tables, and what they were before, are in
[ADR-0007](docs/adr/0007-web-video-two-streams.md#measurements-after-w17)). The
figure is the time from the extension's first heartbeat to 30 seconds of
filtered audio ahead of the playhead — what the gate waits for:

| | Cold model | Warm model |
|---|---|---|
| 60-minute video | 9.6 s (8.0–13.3) | 9.2 s |
| 10-minute video | 6.8 s | 6.5 s |
| Watched before (cached) | 0.08 s | 0.08 s |

Most of what is left is yt-dlp's single fetch call (5.8–8.3 s, network-bound);
everything the tool itself does is under a second.

Those figures were measured before the [Priority Word Pass](#the-priority-word-pass),
which the gate waits for as well: the two windows a first view needs take about
2.8 s each instead of 0.7 s. Measured with the pass on and off over the same
10-minute local file, through the same API but with no yt-dlp fetch to pay for
(`Watch:DevFileProvider`):

| | Pass off | Pass on |
|---|---|---|
| 30 s of Coverage ahead | 3.8 s | 8.4 s |
| Whole 10-minute file transcribed | 22.3 s | 90.0 s |
| Transcription speed | 30× real time | 7.5× real time |

So a first view of a real video costs about 4.5 s more than the table above,
and the analysis still outruns the viewer by a wide margin once playing.

**Starting partway into a long video.** The session hears the analysis audio
while FFmpeg is still converting it, so a viewer who opens a video at 27:38
waits for the conversion to get past 27:38, not for all of it. On a 7 h 5 min
video, after the download, the window under the playhead was heard in 8.7 s
(it was 70.6 s when the whole file had to be converted first), and 30 s of
Coverage ahead took 12.9 s instead of 74.1 s. yt-dlp's download of the whole
audio (29 s for that video) still comes first.

### Signed-in fetches

**Why.** From some networks YouTube answers every signed-out request with
"Sign in to confirm you're not a bot", whatever the video — the overlay then
says YouTube is refusing signed-out requests from this network. On this
machine it started on 2026-12-18 and was still there two days later. A newer
yt-dlp did not get past it, and neither did a PO-token provider; a signed-out
browser gets the same wall. Only a signed-in session plays. So the service can
fetch signed in: yt-dlp reads the cookies of a **dedicated Firefox profile** on
every fetch (`--cookies-from-browser`), and never writes to it.

> **Use a throwaway Google account, never your own.** YouTube can ban accounts
> used this way, and the profile's cookies are a live session for that account:
> anyone who can read the data directory can use it.

**Setup**, in PowerShell (Firefox, not Chrome: Chrome on Windows encrypts its
cookies where yt-dlp mostly cannot read them; Firefox keeps them in plain
SQLite, which the container can read too):

1. Create the profile in the data directory:

   ```powershell
   & "C:\Program Files\Mozilla Firefox\firefox.exe" -CreateProfile "foulfilter $env:LOCALAPPDATA\FoulFilterNet\firefox-profile"
   & "C:\Program Files\Mozilla Firefox\firefox.exe" -P foulfilter -no-remote
   ```

2. In that Firefox, sign in to youtube.com with the throwaway account, play any
   video for a few seconds, and **close Firefox**. This step is required:
   Firefox keeps its newest cookies in `cookies.sqlite-wal` until it closes,
   and yt-dlp copies only `cookies.sqlite`.
3. Set the key and restart the service:
   - natively, `Sources:CookiesFromBrowser` =
     `firefox:C:\Users\<you>\AppData\Local\FoulFilterNet\firefox-profile`
     (in `appsettings.json`, with the backslashes doubled, or
     `$env:Sources__CookiesFromBrowser`);
   - in Docker, `FOULFILTER_COOKIES_FROM_BROWSER=firefox:/data/firefox-profile`
     in `.env` (the data directory is already mounted at `/data`; a profile
     anywhere else needs a mount of its own).

   The service logs `Signed-in fetches are on` with the profile at startup.
   The value is yt-dlp's own `BROWSER[+KEYRING][:PROFILE][::CONTAINER]` spec,
   passed through unchanged.

**When the overlay says the sign-in has expired or been blocked:** open the
profile again (`firefox.exe -P foulfilter -no-remote`), check YouTube still
shows you signed in, and close it. If YouTube has blocked the account, delete
the profile folder's contents, open the profile again (Firefox starts it afresh
in the empty folder), sign in with a new throwaway account, close Firefox, and
change nothing else. Signed in, a bot check is reported
this way too: with an account, changing the account is the only thing left to
try.

Signed-in downloads are still against YouTube's Terms of Service (see
[below](#terms-of-service)); turning this on is your choice to make.

### Limitations

- **YouTube watch pages only** (`https://www.youtube.com/watch?v=…`). No Shorts,
  no embedded players, no other sites, and livestreams and premieres are refused
  as unsupported.
- **Chrome only.** Manifest V3; Firefox and Safari are not supported.
- **No Smart Cut and no Rescan Pass for web video.** Both apply to file jobs
  only. `remove` has no meaning live and falls back to silence.
- Nothing is saved for a video you stopped watching part-way through.

### Terms of Service

**Downloading YouTube's audio with yt-dlp is against YouTube's Terms of
Service.** This is a local, personal tool: your machine fetches the audio,
transcribes it, and the audio never leaves it — nothing is uploaded,
republished or redistributed, and the picture is streamed by YouTube to your
browser as it always was. Whether to use it, and what follows from that, is
your decision and your responsibility.

## Running the CLI

`foulfilter` (`src/FoulFilterNet.Cli`) is `find_and_remove.py`, argument for
argument:

```powershell
dotnet run --project src/FoulFilterNet.Cli -- book.m4b bad_words.txt --output book_clean.m4b
```

```
foulfilter <file_path> <bad_words_list_path> [options]

  --output <output>         Explicit path to save the final file
  --bleep                   Bleep out words instead of replacing with silence
  --delete                  Cut words out entirely instead of silence (audio files only)
  --censor_method <method>  silence | bleep | remove | delete
  --debug                   Export transcript to text file (and log engine detail)
  --rescan                  Second detection pass with shifted chunk boundaries
  --no_edit                 Analyze only: report what would be cut, do not edit
```

- **Censor method precedence**: `--censor_method`, then `--bleep`, then
  `--delete`, then configuration (`Cli:CensorMethod`, or `CENSOR_METHOD`), then
  `silence`. An unrecognised configured value falls back to `silence`.
  `delete` is accepted as a spelling of `remove`. `remove` on a video falls back
  to silence, because cutting audio would desynchronise the picture.
- The output defaults to `censored_<name>` beside the input. A scratch directory
  `.<name>_scratch` is left beside the output; `--debug` writes
  `transcript.txt` there.
- Exit codes: `0` success, `1` an unreadable or unrecognised file or a failed
  job, `130` cancelled.
- The CLI reads the same `appsettings.json` as Web (copied beside its
  executable) and the same transcript cache, so a file transcribed by either
  host is not transcribed again by the other. `--rescan` always transcribes.
- Unlike Web, the CLI runs in your terminal's working directory, so relative
  file paths and the default `models` directory resolve against it. From
  anywhere but the repository root, set `Transcription__ModelDirectory` to an
  absolute path.

## Filtering EPUBs

`foulfilter-books` (`src/FoulFilterNet.Books`) censors the text of every EPUB
directly inside a folder. It needs no model and no FFmpeg.

```bash
dotnet run -c Release --project src/FoulFilterNet.Books -- "F:/Books/Some Series"
```

| Option | Default |
|---|---|
| `--output <dir>` | `<folder>/Filtered`; the input folder itself is refused |
| `--bad-words <file>` | `bad_words.txt` in the data directory |
| `--partial-words <file>` | `partial_words.txt` in the data directory, if present |
| `--mask <text>` | `****`, one mask per word or phrase |

- Bad Words List entries match whole words, as they do for audio. A word in
  `partial_words.txt` (one per line, optional) is masked anywhere inside another
  word, so that file is for roots no innocent word contains.
- `near-misses.txt` in the output folder lists words that were kept but contain a
  listed word: count, word, listed word. It holds innocent words too. The terminal
  only ever prints counts.
- Chapters, the table of contents and the package's title, description and
  subjects are censored. Image text and attributes such as `alt` are not.
- A file that is not really an EPUB, or whose text is DRM-encrypted, fails with a
  reason and the other books carry on. The exit code is then 1.

## Evaluating against the fixtures

`foulfilter-eval` (`src/FoulFilterNet.Evaluation`) runs every fixture in
`tests/fixtures/media/manifest.json` through the real pipeline and scores it
twice: the transcriber's **raw words**, and the **final hits** after padding and
merging. It reports detection, recall, precision (the fixtures' garden "hoe" is
an expected false positive), and signed boundary error: a positive `dStart` is a
late start and a negative `dEnd` an early end, the directions that leave speech
audible, and `margin` says by how much each planted span is covered.

```powershell
$env:Transcription__ModelDirectory = "$PWD\models"
$env:Transcription__Model = "large-v3-turbo"
dotnet run --project src/FoulFilterNet.Evaluation -- --work $env:TEMP\ff-eval
```

It prints a table and writes `evaluation.json` into `--work` (or `--json`) for a
later run to be diffed against. By default the Bad Words List is exactly the
manifest's phrases and the transcript cache is `<work>/transcripts`, so a fresh
`--work` always transcribes. Like the CLI it never downloads weights.

The clips you have reviewed are a second test set, on real audio. Score them with
your own list, as a job would match it:

```powershell
$data = "$env:LOCALAPPDATA\FoulFilterNet"
dotnet run -c Release --project src/FoulFilterNet.Evaluation -- `
  --manifest $data\flags\manifest.json --bad-words $data\bad_words.txt `
  --innocent none.mp3 --work $env:TEMP\ff-flags
```

Each of its fixtures has a `"scored": [from, to]`, the seconds the review speaks for.
Reports centred outside it are ignored unless their cut overlaps a marked swear, and
only censored time inside it is counted. **Compare this set only with itself**, one run
against another: flags are mostly failures, for that is why you made them, and swears added
from a video are all ones the filter found, so its rates say nothing beside the generated
fixtures'.

### Comparing ways of cutting

To see and hear on the review page what a setting changes, make two reports of your clips
with it off and on. Name the first `baseline`; the other is any name of small letters,
digits and hyphens.

```powershell
$flags = "$env:LOCALAPPDATA\FoulFilterNet\flags"
$work = "$env:TEMP\ff-compare"   # transcripts of what you watch: delete it afterwards
$common = @(
  "--manifest", "$flags\clips.json", "--innocent", "none.mp3",
  "--bad-words", "$env:LOCALAPPDATA\FoulFilterNet\bad_words.txt",
  "--transcripts", "$work\transcripts")

dotnet run -c Release --project src/FoulFilterNet.Evaluation -- @common `
  --work $work\baseline --json $flags\variants\baseline.json

$env:Transcription__WordProfiles = "true"   # the setting to try
dotnet run -c Release --project src/FoulFilterNet.Evaluation -- @common `
  --work $work\profiles --json $flags\variants\profiles.json
Remove-Item Env:Transcription__WordProfiles
```

`Transcription:WordProfiles` is only an example: it belongs to another branch (X07), and a
build without it makes two equal reports. Use the same build, clips and list for both, and
the same `--transcripts`, so that both cut the very same words. Make both again after adding
clips; the page warns when the two used different models or were started more than three
hours apart. `clips.json` holds no answers, so the scores these runs print mean nothing;
the comparison is on the page, against your marks:

| Column | Is |
|---|---|
| Swears covered | swears that one cut holds whole |
| Heard anyway | seconds of swears left audible, and the worst single one |
| Cut for nothing | seconds cut that you did not mark |
| Cuts on no swear | cuts that touch nothing you marked |

A clip shows this only once its review is saved, so that it cannot sway your marks. The
totals keep added swears and flags apart, and count only clips in both reports.

**Kind of clip.** Above its note, a clip can be called *Noisy*, *Hard to hear*,
*Misheard, not a swear* or *Swears close together*. The first two are special cases:
the page and the evaluator score them by themselves, out of the main score. The other
two count in the main score and are also broken out. Run the evaluator on
`flags\manifest.json`, the reviewed clips with your marks, and it ends with a line per
kind and your notes under each.

## Configuration

[`src/FoulFilterNet.Web/appsettings.json`](src/FoulFilterNet.Web/appsettings.json)
is the primary source for both hosts and lists every setting with its default.
One of them it deliberately sets away from the code's default:
`Transcription:Model` is `large-v3-turbo`, which the Priority Word Pass needs.
The model *directory* stays machine-specific and lives in the launch profile
instead.

| Key | Default | Legacy variable |
|---|---|---|
| `Transcription:Model` | `large-v3-turbo` (the code's default is `base`) | `WHISPER_MODEL` |
| `Transcription:Language` | blank (detect) | `WHISPER_LANGUAGE` |
| `Transcription:Device` | `Auto` (`Auto`, `Cuda`, `Cpu`) | — |
| `Transcription:ModelDirectory` | `models` | — |
| `Transcription:UnloadAfterJob` | `false` | `UNLOAD_MODELS_AFTER_JOB` |
| `Transcription:PriorityPass` | `true` | — |
| `Transcription:PriorityWordsPath` | blank (`<data>/priority_words.txt`, else the built-in list) | — |
| `Transcription:PriorityPaddingPre` | `0.25` seconds | — |
| `Transcription:PriorityPaddingPost` | `0.5` seconds | — |
| `Transcription:PriorityMinimumCutSeconds` | `0.64` seconds (`0.8` covers the worst crosstalk case measured, at the cost of a wider cut) | — |
| `Transcription:PrioritySubWindowSeconds` | `5.0` seconds | — |
| `Transcription:PrioritySubWindowStepSeconds` | `2.5` seconds | — |
| `Storage:DataDirectory` | blank (per-user folder) | `DATA_DIR` |
| `Storage:TranscriptDirectory` | blank (`<data>/transcripts`) | `TRANSCRIPT_DIR` |
| `Storage:BadWordsPath` | blank (`<data>/bad_words.txt`) | `BAD_WORDS_PATH` |
| `Storage:MaxUploadMegabytes` | `4096` | `MAX_UPLOAD_MB` |
| `Cli:CensorMethod` | `silence` | `CENSOR_METHOD` |
| `SmartCut:Enabled` | `false` | `AI_ENHANCE` |
| `SmartCut:Mode` | `Local` (`Local`, `Google`) | `AI_MODE` |
| `SmartCut:LocalUrl` | `http://localhost:8080/v1/chat/completions` | `LOCAL_LLM_URL` |
| `SmartCut:LocalModel` | blank (ask the server) | `LOCAL_LLM_MODEL` |
| `SmartCut:GoogleModel` | `gemini-2.5-flash-lite` | — |
| `SmartCut:ContextRadius` | `11` | — |

Web video adds the `Sources:*` and `Watch:*` keys, which are listed under
[Watching web video](#configuration-keys).

- **Environment overrides** use the standard `Section__Key` spelling, e.g.
  `Transcription__Model=large-v3-turbo`.
- **The Python's variable names still work** and override `appsettings.json`.
  If both spellings are set for one key, `Section__Key` wins. A blank value
  counts as unset. The value translations (for example `AI_ENHANCE` is true only
  for `true`) are in the T32 output section of [docs/STATUS.md](docs/STATUS.md).
- **Retired variables** from the ROCm/PyTorch era (`ALIGN_DEVICE`,
  `WHISPER_MULTI_GPU`, `WHISPER_ATTN`, `ANALYSIS_CHUNK_SIZE`, `TORCH_INDEX_URL`,
  `HSA_OVERRIDE_GFX_VERSION`, `HF_HOME`, `MIOPEN_USER_DB_PATH`,
  `TRITON_CACHE_DIR`) do nothing; both hosts log a warning when one is set.
  Instead of `ALIGN_DEVICE=cpu`, use `UNLOAD_MODELS_AFTER_JOB` or
  `Transcription__Device=Cpu`.
- **Smart Cut is off by default.** Enabled but unusable (Google mode with no
  key, or an unparseable local URL) logs a warning and behaves as off, and
  `GET /config` reports it as off. A local server that is simply not running
  leaves each hit unchanged.
- **Set the Google API key as the `GOOGLE_API_KEY` environment variable**, and
  never put it in `appsettings.json` or any committed file. It is only read under
  that exact name, and only from the environment: a key in `appsettings.json`,
  under `GOOGLE_API_KEY` or `SmartCut:GoogleApiKey`, is ignored and Smart Cut
  stays off. .NET user-secrets are not supported.

## Tests

```powershell
dotnet test FoulFilterNet.slnx
```

Run it from the repository root. The default run needs no GPU, weights, network
or LLM; 43 tests are skipped unless opted in:

- `RUN_GPU_TESTS=1` — 18 transcription tests and 10 evaluation tests against the
  real engine and the fixtures in `tests/fixtures/media`. Needs FFmpeg and weights in the repository's
  `models/` directory (`FOULFILTER_MODEL_DIR` and `FOULFILTER_TEST_MODEL`
  override where and which; the default model is `large-v3-turbo`). They never
  download anything.
- `RUN_LIVE_LLM_TESTS=1` — 4 Smart Cut tests against a running OpenAI-compatible
  server at `LOCAL_LLM_URL` (optionally `LOCAL_LLM_MODEL`).
- `RUN_WEB_TESTS=1` — 11 tests of the yt-dlp source against the real yt-dlp and
  the real YouTube (one 19-second public video). Needs yt-dlp, Deno and the
  network; `FOULFILTER_YTDLP` and `FOULFILTER_DENO` name the executables when
  they are not on `PATH`.

All three gates accept `1`, `true` or `yes`.

The Chrome extension has its own tests, which need only Node 22 or later:

```powershell
cd extension
npm test
```

So does the review page:

```powershell
cd tests/review-page
npm test
```

> **Never pass `--nologo` to `dotnet test`.** The solution uses
> Microsoft.Testing.Platform, which forwards unrecognised arguments to the test
> executables; they reject it, and the run reports "Zero tests ran" with exit
> code 5 — it looks like broken discovery, not a bad flag.

## More

- [docs/](docs) — the porting plan, the analysis of the Python, the task
  breakdown, and the web video plan and its checklist
  ([docs/README.md](docs/README.md) is the index).
- [docs/STATUS.md](docs/STATUS.md) — the live progress ledger, and the most
  detailed record of how each part actually works and why.
- [docs/adr/](docs/adr) — the port's architecture decisions;
  [the original's docs/adr/](https://github.com/therealmichaelberna/FoulFilter/tree/main/docs/adr) — the Python's, still referenced.
- [extension/README.md](extension/README.md) — the Chrome extension: its module
  layout, the rules it follows, and its tests.
- [CONTEXT.md](CONTEXT.md) — domain vocabulary and what the .NET design changed.
- [FoulFilter](https://github.com/therealmichaelberna/FoulFilter/tree/main) — the original Python application.
