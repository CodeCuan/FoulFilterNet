# 06 — On/off toggle, the container, and Doorman

The service is heavy: large-v3-turbo holds GPU memory for as long as it runs.
The user wants it off unless they are watching something, switched from Chrome,
and the extension silent when it is off.

## Shape

```
Chrome extension ──toggle──▶ Doorman (always on, :8001) ──Docker API──▶ foulfilternet container (:8000, GPU)
        └──────────── watch / config calls, as today ─────────────────────▶
```

- **The toggle** lives in the extension: a switch under the YouTube player
  (bottom right) and the same switch in a toolbar popup, kept in step through
  `chrome.storage`. Off means the extension does not call the service at all
  and shows no failure. If the under-player switch proves too fragile against
  YouTube's DOM, the toolbar popup alone is acceptable.
- **foulfilternet** is this repository in a Linux image with CUDA, FFmpeg,
  yt-dlp and Deno. The weights and the per-user data directory (Bad Words List,
  transcript cache) are bind-mounted, never baked in. Its compose file creates
  it with `restart: "no"` so it only runs when asked to.
- **Doorman** is a separate repository, `F:\SourceCode\Doorman`, and a second,
  small image. `restart: unless-stopped`, Docker socket mounted. It starts and
  stops the `foulfilternet` container by name, reports state, and stops it after
  **1 hour idle**. Docker Desktop set to start at sign-in makes Doorman start
  with Windows.

This reverses "Container dropped" in STATUS for a different reason than T32
had: not portability, but being able to switch the GPU-holding service on and
off. Running natively still works and stays documented.

## Contracts

**Doorman HTTP** (port 8001, `localhost` only):

| | |
|---|---|
| `GET /state` | `{ "desired": "on"\|"off", "container": "running"\|"starting"\|"stopped"\|"missing"\|"error", "ready": bool, "detail": string\|null, "idleStopAt": iso8601\|null }` — `ready` is true once FF's `/health` answers |
| `POST /on` | Start the container (idempotent). Returns the state |
| `POST /off` | Stop the container (idempotent). Returns the state |

`desired` survives a Doorman restart (a small file in a volume). After an idle
stop, `desired` becomes `off` so the toggle reads Off.

**Idle** is decided from FF, not guessed from CPU: FF gains
`GET /activity` → `{ "lastRequestUtc": iso8601, "busy": bool }`, where `busy` is
a running job or a live Watch Session. Doorman polls it; idle means not busy and
no request (other than `/health` and `/activity`) for `Doorman:IdleTimeout`
(default `01:00:00`). FF's `AllowedHosts` is localhost-only, so Doorman calls it
with a `Host: localhost` header over the compose network.

## Tasks

| Task | Repo | What |
|---|---|---|
| D01 | FF `extension/` | Enabled setting; toolbar popup with switch and status; switch under the player; when off, no service calls, no overlay errors, badge `OFF` |
| D02 | FF | `Dockerfile`, `.dockerignore`, `docker-compose.yml`; `/activity` endpoint; image built and GPU inference proven inside it; README section; STATUS note revising "Container dropped" |
| D03 | Doorman | New repo, git init. .NET 10 minimal API over the Docker Engine socket (no SDK package needed); `/state`, `/on`, `/off`, idle stop; tests; `Dockerfile` + compose; README |
| D04 | FF `extension/` | Toggle drives Doorman: On → `POST /on`, show *Starting…* until `ready`, then filter; Off → `POST /off`. Reads `/state` so an idle stop shows as Off. Doorman URL in options; host permission for `localhost:8001`. Doorman unreachable → toggle still works as D01, with a one-line note in the popup only |
| D05 | both | Docker Desktop at sign-in, Doorman up after a restart, end-to-end: toggle On from YouTube → filtered video → toggle Off → GPU memory freed |
