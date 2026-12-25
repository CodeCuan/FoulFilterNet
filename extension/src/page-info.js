// The title and channel YouTube's page shows for a video (F04). Adapter over
// an injected document.
//
// YouTube changes `location` first and the rest of the page later: on
// 2026-12-25 `document.title`, the channel and `ytd-watch-flexy[video-id]`
// named the previous video until 0.9 s after yt-navigate-finish, and for good
// when the page stalled; the three changed together. A
// flag saved then would carry the wrong name, so what cannot be shown to be
// about this video is null: the server knows the title of most videos itself.

import { FLAG_LABEL_MAX } from './protocol.js';

/** The watch page's root; its `video-id` says which video the page around it is about. */
export const WATCH_SELECTOR = 'ytd-watch-flexy';

/** The channel's name under the title. */
export const CHANNEL_SELECTOR = 'ytd-watch-metadata ytd-channel-name a';

/** @param {unknown} text @returns {string | null} */
function label(text) {
  const tidy = typeof text === 'string' ? text.replace(/\s+/g, ' ').trim().slice(0, FLAG_LABEL_MAX) : '';
  return tidy === '' ? null : tidy;
}

/**
 * The video's title from the tab's: without the count of notifications
 * before it and the site's name after it.
 *
 * @param {unknown} title
 * @returns {string | null}
 */
export function videoTitle(title) {
  const tidy = label(title);
  if (tidy === null || tidy === 'YouTube') return null;
  return label(tidy.replace(/^\(\d+\+?\)\s+/, '').replace(/ - YouTube$/, '').replace(/^YouTube$/, ''));
}

/** @param {{ document: Document }} dependencies */
export function createPageInfo({ document }) {
  /** @type {{ videoId: string, title: string | null } | null} */
  let previous = null;

  return {
    /**
     * The page is leaving this video.
     *
     * @param {string} videoId
     */
    left(videoId) {
      previous = { videoId, title: videoTitle(document.title) };
    },

    /**
     * @param {string} videoId
     * @returns {{ title: string | null, channel: string | null }}
     */
    read(videoId) {
      const shown = document.querySelector(WATCH_SELECTOR)?.getAttribute?.('video-id');
      if (shown && shown !== videoId) return { title: null, channel: null };
      const title = videoTitle(document.title);
      if (previous !== null && previous.videoId !== videoId && previous.title === title) return { title: null, channel: null };
      return { title, channel: label(document.querySelector(CHANNEL_SELECTOR)?.textContent) };
    },
  };
}
