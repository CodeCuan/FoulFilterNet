// Which cuts the viewer really heard around a flag (F04). Pure.
//
// A flag's `cuts` are believed: the review shows them as what was cut. The
// Hits held at the click are not always that. After "Play now" a stretch can
// play before it has been heard, and its Hit arrive a second later, just
// before the viewer clicks Flag because of it. Sending that Hit would record
// the swear they heard as one that was cut.
//
// So the playhead is followed: every stretch really played is remembered as
// open wherever no Hit in force covered it at the time. Behind the flag, a
// Hit counts only where it was not played open; ahead of it, the Hits in
// force are what the player is about to cut. A stretch played again is judged
// by the last time. "In force" is the caller's to say: none while the censor
// is open (switched off) or the page's audio could not be routed.

import { FLAG_CUTS_MAX, FLAG_LABEL_MAX } from './protocol.js';

/**
 * @typedef {import('./api-client.js').Hit} Hit
 * @typedef {[number, number]} Span
 */

/** How far either side of a flag its cuts are sent, seconds: what the server keeps. */
export const KEPT_SECONDS = 60;


/** A sliver this short is the rounding of a playhead, not a cut. */
const SLIVER_SECONDS = 0.02;

/**
 * `span` without the parts in `holes`.
 *
 * @param {Span} span
 * @param {Iterable<Readonly<Span>>} holes
 * @returns {Span[]}
 */
function subtract(span, holes) {
  /** @type {Span[]} */
  let left = [span];
  for (const [from, to] of holes) {
    left = left.flatMap(([a, b]) => {
      if (to <= a || from >= b) return [/** @type {Span} */ ([a, b])];
      /** @type {Span[]} */
      const parts = [];
      if (from > a) parts.push([a, from]);
      if (to < b) parts.push([to, b]);
      return parts;
    });
  }
  return left;
}

/** Follows one video's playhead. */
export function createPlayedCuts() {
  /** Stretches played with nothing cutting them, ascending and apart. @type {Span[]} */
  let open = [];
  /** @type {{ position: number, inForce: ReadonlyArray<Hit> } | null} */
  let last = null;

  return {
    /** Another video. */
    reset() {
      open = [];
      last = null;
    },

    /** The playhead is about to jump, or what sounds is not the video. */
    interrupt() {
      last = null;
    },

    /**
     * The playhead is at `position`, with these Hits in force from now on.
     *
     * @param {number} position
     * @param {ReadonlyArray<Hit>} inForce
     */
    at(position, inForce) {
      if (!Number.isFinite(position)) return;
      if (last !== null && position > last.position) {
        /** @type {Span} */
        const played = [last.position, position];
        const heard = subtract(played, last.inForce.map((hit) => /** @type {Span} */ ([hit.start, hit.end])));
        const others = open.flatMap((span) => subtract(span, [played]));
        /** @type {Span[]} */
        const merged = [];
        for (const span of [...others, ...heard].sort((a, b) => a[0] - b[0])) {
          const before = merged.at(-1);
          if (before && span[0] <= before[1]) before[1] = Math.max(before[1], span[1]);
          else merged.push([...span]);
        }
        open = merged;
      }
      last = { position, inForce };
    },

    /**
     * The cuts to send with a flag at `position`.
     *
     * @param {ReadonlyArray<Hit>} inForce
     * @param {number} position
     * @returns {Hit[]}
     */
    around(inForce, position) {
      const heardOpen = open.filter((span) => span[0] < position).map(([a, b]) => /** @type {Span} */ ([a, Math.min(b, position)]));
      const away = (/** @type {Hit} */ cut) => Math.max(cut.start - position, position - cut.end, 0);
      return inForce
        .filter((hit) => hit.end >= position - KEPT_SECONDS && hit.start <= position + KEPT_SECONDS)
        .flatMap((hit) => {
          const parts = subtract([hit.start, hit.end], heardOpen);
          // Untouched, sliver or not, it goes as the server wrote it.
          return parts.length === 1 && parts[0][0] === hit.start && parts[0][1] === hit.end
            ? [hit]
            : parts.filter(([a, b]) => b - a >= SLIVER_SECONDS).map(([start, end]) => ({ start, end, phrase: hit.phrase }));
        })
        .sort((a, b) => away(a) - away(b))
        .slice(0, FLAG_CUTS_MAX)
        .sort((a, b) => a.start - b.start)
        .map(({ start, end, phrase }) => ({ start, end, phrase: phrase.slice(0, FLAG_LABEL_MAX) }));
    },
  };
}
