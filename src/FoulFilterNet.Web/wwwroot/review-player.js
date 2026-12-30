// Plays the review page's clip: Web Audio over one decoded buffer, with "as cut" and
// "as marked" done as gain automation, so that switching between them is instant and
// an edge falls on its sample. An <audio> element can do neither.

import { gainSchedule } from './review-model.js';

/** Time to get a start and its gain scheduled before the first sample is due, seconds. */
const LEAD = 0.02;

/**
 * @param {{ createContext: () => AudioContext, onEnded: (at: number) => void }} options
 *   `onEnded` is called when a range plays out, not when it is stopped.
 */
export function createPlayer({ createContext, onEnded }) {
  let context = null;
  let buffer = null;
  let playing = null;
  let spans = [];
  /** Seconds of clip to a second of listening. The voice drops with it: an edge stays on its sample. */
  let rate = 1;
  /** Changes whenever a play still waiting for the browser's leave should be dropped. */
  let turn = 0;

  const ensure = () => (context ??= createContext());

  /** Clip time now reaching the speakers, which is later than what is being mixed. */
  function position() {
    if (!playing) return null;
    const late = context.outputLatency || context.baseLatency || 0;
    const at = playing.from + (context.currentTime - playing.startedAt - late) * rate;
    return Math.min(Math.max(at, playing.from), playing.to);
  }

  function schedule() {
    const { gain, startedAt, from, to } = playing;
    const now = Math.max(context.currentTime, startedAt);
    const at = from + (now - startedAt) * rate;
    const { initial, points } = gainSchedule(spans, at, to);
    gain.gain.cancelScheduledValues(0);
    gain.gain.setValueAtTime(initial, now);
    for (const point of points) {
      gain.gain.linearRampToValueAtTime(point.value, startedAt + (point.time - from) / rate);
    }
  }

  function stop() {
    if (!playing) return null;
    const at = position();
    const { source, gain } = playing;
    playing = null;
    source.onended = null;
    source.stop();
    source.disconnect();
    gain.disconnect();
    return at;
  }

  return {
    /** Decodes a clip and holds it; the samples are for drawing. */
    async decode(bytes) {
      return ensure().decodeAudioData(bytes);
    },
    load(decoded) {
      turn++;
      stop();
      buffer = decoded;
    },
    async play(from, to, muted) {
      if (!buffer) return;
      stop();
      spans = muted;
      const mine = ++turn;
      // Browsers hold a context back until the user has done something on the page.
      if (context.state === 'suspended') await context.resume();
      if (turn !== mine) return;
      const source = context.createBufferSource();
      const gain = context.createGain();
      source.buffer = buffer;
      source.playbackRate.value = rate;
      source.connect(gain);
      gain.connect(context.destination);
      playing = { source, gain, from, to, startedAt: context.currentTime + LEAD };
      schedule();
      source.onended = () => {
        if (playing?.source !== source) return;
        stop();
        onEnded(to);
      };
      source.start(playing.startedAt, from, to - from);
    },
    /** Changes what is muted without a break in what is playing. */
    setMuted(muted) {
      spans = muted;
      if (playing) schedule();
    },
    /** Changes the speed, of what is playing too, from where it is. */
    setRate(next) {
      if (playing) {
        const now = Math.max(context.currentTime, playing.startedAt);
        playing.from += (now - playing.startedAt) * rate;
        playing.startedAt = now;
        playing.source.playbackRate.value = next;
      }
      rate = next;
      if (playing) schedule();
    },
    /** Stops, and says where it was; null when nothing was playing. */
    stop() {
      turn++;
      return stop();
    },
    position,
    get playing() {
      return playing !== null;
    },
  };
}
