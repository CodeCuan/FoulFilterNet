# FoulFilter in Stremio (prototype)

`foulfilter.lua` is an mpv script. Stremio's Windows desktop app plays through
mpv, so the script sees the link being played, sends it to the local
FoulFilterNet service (`POST /watch/stream`), and mutes each Hit by the audio's
own timestamps. It pauses while less than 2 s ahead is covered and carries on at
30 s.

## Setting up

1. Stremio 5.0.28 or later (5.0.26 cannot load an mpv config).
2. Run the service with streams on: `Watch__Streams__Enabled=true`, or
   `FOULFILTER_STREAMS=true` for the container.
3. In Stremio's player settings choose [mpv.conf](mpv.conf) as the mpv config,
   then restart Stremio.

`FOULFILTER_URL` in Stremio's environment overrides `http://localhost:8000`.

## What to know

- **If the service is not running, films play unfiltered**, with a message
  saying so for 8 s. Once filtering has begun, losing the service pauses instead.
- **English audio only.** A track labelled as another language plays
  unfiltered, without the wait, and a message says so. An unlabelled track is
  filtered. If a film's label is wrong, or to filter every language, uncomment
  the `english_only` line in [mpv.conf](mpv.conf) and restart Stremio.
- **Seeking far ahead waits.** Audio is read front to back, so a jump, or
  resuming part way through, waits for the download to get there.
- Mute only, no bleep. Audio passthrough to a receiver is turned off, because
  compressed audio cannot be muted.
- Only http(s) links the service can reach itself. A torrent played without
  debrid is at `127.0.0.1:11470`, which the container cannot reach.
- **Links are secrets**: an addon's may hold the debrid account's key. The
  service names a stream by its link's digest and scrubs FFmpeg's errors. The
  link is still on FFmpeg's command line, readable by the user's own processes.
