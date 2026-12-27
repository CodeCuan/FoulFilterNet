-- FoulFilter for Stremio's desktop player (S01, prototype): an mpv script that
-- mutes swearing in whatever http(s) stream mpv is playing, asking the local
-- FoulFilterNet service when. See README.md beside this file.
--
-- Fail-safe by construction: while filtering, the volume filter lets through
-- only [from, to], a stretch the service has finished with, less its Hits.
-- Anything else, such as wherever a seek lands, is silent until it is known.
-- Timing is by the audio's own timestamps inside mpv's filter chain, so neither
-- polling nor output latency moves a cut.

local mp = require("mp")
local utils = require("mp.utils")

-- Overridden in mpv.conf: script-opts-append=foulfilter-english_only=no
local options = { english_only = true }
require("mp.options").read_options(options, "foulfilter")

local SERVICE = os.getenv("FOULFILTER_URL") or "http://localhost:8000"
local FILTER = "@foulfilter"
local BEAT = 1 -- seconds between heartbeats
local BYPASS_BEAT = 5 -- and while the service cannot help
local HOLD_BELOW = 2 -- pause with less than this covered ahead
local RESUME_AT = 30 -- and carry on with this much
local SPAN = 600 -- the most one filter describes
local RENEW_BELOW = 60 -- replace it with less than this left
local SETTLE = 1 -- Stremio picks the audio track just after loading

local BODY = string.format("%s/foulfilter-%d.json",
  os.getenv("TEMP") or os.getenv("TMPDIR") or "/tmp", utils.getpid())

local busy = false -- a heartbeat is in flight; they share one body file
local film -- everything known about the file playing; nil for a local file

local function say(text, seconds)
  mp.osd_message("FoulFilter: " .. text, seconds or 2)
end

-- The audio track's language if it is labelled as something other than English.
-- An unlabelled track is not foreign: silence costs less than a missed swear.
local function foreign_language()
  local language = mp.get_property("current-tracks/audio/lang")
  if not options.english_only or not language then return nil end
  local code = language:lower():match("^%a+")
  local english = code == "en" or code == "eng" or code == "english"
  -- "Undetermined", "multiple" and "uncoded" say nothing about English.
  local unknown = not code or code == "und" or code == "mul" or code == "mis"
  if english or unknown then return nil end
  return language
end

-- Balanced, because FFmpeg refuses a flat sum of 100 terms (L04).
local function any_of(hits, first, last)
  if first == last then
    return string.format("between(t,%.3f,%.3f)", hits[first][1], hits[first][2])
  end
  local middle = math.floor((first + last) / 2)
  return "(" .. any_of(hits, first, middle) .. "+" .. any_of(hits, middle + 1, last) .. ")"
end

local function set_filter(expression)
  if film.expression == expression then return end
  local ok = mp.commandv("af", "add",
    FILTER .. ":lavfi=[volume='" .. expression .. "':eval=frame]")
  if ok then
    film.expression = expression
  else
    mp.msg.error("mpv refused the volume filter")
    mp.set_property_bool("mute", true)
  end
end

local function clear_filter()
  if film.expression then mp.commandv("af", "remove", FILTER) end
  film.expression, film.from, film.to = nil, nil, nil
end

-- The covered stretch holding `position`, or nil.
local function covered(position)
  for _, span in ipairs(film.coverage) do
    if position >= span[1] and position < span[2] then return span[1], span[2] end
  end
end

local function hits_expression(from, to)
  local hits = {}
  for _, hit in ipairs(film.hits) do
    if hit["end"] > from and hit.start < to then hits[#hits + 1] = { hit.start, hit["end"] } end
  end
  local inside = string.format("between(t,%.3f,%.3f)", from, to)
  if #hits == 0 then return inside end
  return inside .. "*not(" .. any_of(hits, 1, #hits) .. ")"
end

local function update_filter(position)
  local from, to = covered(position)
  if not from then
    if not film.expression then set_filter("0") end
    return -- the filter in place already silences whatever it does not know
  end
  from, to = math.max(from, position - 10), math.min(to, position + SPAN)
  local usable = film.from and position >= film.from and position < film.to
  -- Replaced only when it is running out, since a replacement restarts the chain.
  if not usable or (film.to - position < RENEW_BELOW and to > film.to + 5) then
    film.from, film.to = from, to
  end
  set_filter(hits_expression(film.from, film.to))
end

local function hold(position)
  if not film.held then
    film.held = true
    film.was_paused = mp.get_property_bool("pause")
  end
  if not mp.get_property_bool("pause") then mp.set_property_bool("pause", true) end
  say(film.message or string.format("listening ahead (%d of %d)", film.done, film.total))
end

local function release()
  if not film.held then return end
  film.held = false
  mp.osd_message("", 0)
  -- mpv filtered a little audio ahead while it waited, as silence. Seeking to
  -- where it already is throws that away, or the first second would be lost.
  if not film.bypass and not film.foreign then
    mp.commandv("seek", mp.get_property_number("time-pos") or film.position, "absolute+exact")
  end
  if not film.was_paused then mp.set_property_bool("pause", false) end
end

local function forget()
  film.coverage, film.hits, film.session, film.revision = {}, {}, nil, nil
  film.done, film.total, film.message = 0, 0, nil
  film.from, film.to = nil, nil
end

local function follow_track()
  -- Until it settles, the track may be one Stremio is about to replace.
  if mp.get_time() < film.settled then return end
  local track = mp.get_property_number("current-tracks/audio/ff-index")
  if track ~= film.track then
    film.track = track
    forget()
    film.next_beat = 0
    set_filter("0")
  end
  local foreign = foreign_language()
  if foreign and foreign ~= film.foreign then
    film.notice = string.format("the audio is labelled '%s', not English", foreign)
    mp.msg.info("unfiltered: " .. film.notice)
  end
  film.foreign = foreign
end

local function gate()
  if not film then return end
  follow_track()
  if film.bypass or film.foreign then
    clear_filter()
    release()
    -- After the release, which wipes the message on screen.
    if film.notice then say(film.notice .. ". Playing UNFILTERED.", 8) end
    film.notice = nil
    return
  end
  local position = mp.get_property_number("time-pos") or film.position
  film.position = position
  update_filter(position)
  local _, to = covered(position)
  local ahead = to and to - position or 0
  local rest = film.duration and film.duration - position or math.huge
  -- The last window stops short of the claimed end by up to a second.
  if ahead >= math.min(film.held and RESUME_AT or HOLD_BELOW, math.max(rest - 1.5, 0)) then
    release()
  else
    hold(position)
  end
end

local function bypass(why)
  if not film.bypass then
    film.notice = why
    mp.msg.warn("unfiltered: " .. why)
  end
  film.bypass = true
end

local function understand(view)
  film.answered = true
  if view.session ~= film.session then forget() end
  film.session, film.revision = view.session, view.revision
  film.coverage = view.coverage or {}
  film.hits = view.hits or film.hits
  film.duration = view.duration
  film.done, film.total = view.windows_done or 0, view.windows_total or 0
  film.message = nil
  if view.state == "failed" or view.state == "unsupported" then
    if film.started then
      film.message = "lost the stream, trying again within a minute"
    else
      bypass(view.reason or view.state)
    end
    return
  end
  film.bypass = false
  if #film.coverage > 0 then film.started = true end
end

local function beat()
  if not film or busy then return end
  local this, track = film, film.track
  local url = SERVICE .. "/watch/stream"
  if film.session then
    url = url .. "?session=" .. film.session .. "&since=" .. string.format("%d", film.revision)
  end
  -- The link goes by a file in the user's own temp folder, deleted as soon as
  -- curl is done: a debrid addon's holds the account's key, so it stays off the
  -- command line. (mpv ignores the subprocess command's stdin_data on Windows.)
  local body = BODY
  local file = io.open(body, "wb")
  if not file then
    mp.msg.error("cannot write " .. body)
    return
  end
  file:write(utils.format_json({
    url = film.url,
    audio_stream = track and math.floor(track) or nil,
    position = math.max(mp.get_property_number("time-pos") or 0, 0),
  }))
  file:close()
  busy = true
  mp.command_native_async({
    name = "subprocess",
    playback_only = false,
    capture_stdout = true,
    capture_stderr = true,
    args = {
      "curl", "--silent", "--show-error", "--fail", "--max-time", "5", "--noproxy", "*",
      "--header", "Content-Type: application/json", "--data-binary", "@" .. body, url,
    },
  }, function(_, result)
    os.remove(body)
    busy = false
    if this ~= film or track ~= film.track then return end
    local view = result and result.status == 0 and utils.parse_json(result.stdout) or nil
    if not view then
      mp.msg.warn("no answer: " .. ((result and result.stderr) or "curl did not run"))
    end
    if view then
      understand(view)
    elseif film.answered then
      film.message = "the service stopped answering"
    else
      bypass("the service is not running, or has streams switched off")
    end
    film.next_beat = mp.get_time() + (film.bypass and BYPASS_BEAT or BEAT)
    gate()
  end)
end

mp.add_periodic_timer(0.25, function()
  if not film then return end
  gate()
  if not film.foreign and mp.get_time() >= film.next_beat then beat() end
end)

mp.register_event("file-loaded", function()
  local url = mp.get_property("path") or ""
  if not url:match("^https?://") then return end
  local settled = mp.get_time() + SETTLE
  film = { url = url, position = 0, settled = settled, next_beat = settled }
  forget()
  film.track = mp.get_property_number("current-tracks/audio/ff-index")
  -- Compressed audio passed through to a receiver cannot be filtered.
  mp.set_property("audio-spdif", "")
  gate()
end)

mp.register_event("end-file", function()
  if not film then return end
  clear_filter()
  film = nil
end)

-- Stremio unpauses as it starts a film, and anyone may press play.
mp.observe_property("pause", "bool", function(_, paused)
  if film and film.held and not paused then gate() end
end)

-- Sooner than the timer would notice.
mp.observe_property("current-tracks/audio/ff-index", "number", gate)

mp.observe_property("audio-spdif", "string", function(_, codecs)
  if film and codecs and codecs ~= "" then mp.set_property("audio-spdif", "") end
end)
