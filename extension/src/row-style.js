// What the parts of the row under the player share: how a style is set, and
// YouTube's colours. Pure constants and a one-line adapter.
//
// The colours are YouTube's own custom properties, which inherit through a
// shadow boundary and switch with its light and dark themes. By December 2026
// YouTube had renamed them (`--yt-sys-color-baseline--*`; the `--yt-spec-*`
// ones are gone), so each asks for the new name, then the old, then the light
// theme's value. With only the old name the row was dark grey on black.

/** @param {string} now @param {string} before @param {string} light */
const colour = (now, before, light) => `var(--yt-sys-color-baseline--${now}, var(--yt-spec-${before}, ${light}))`;

export const COLOURS = Object.freeze({
  text: colour('text-primary', 'text-primary', '#0f0f0f'),
  muted: colour('text-secondary', 'text-secondary', '#606060'),
  accent: colour('call-to-action', 'call-to-action', '#065fd4'),
  fill: colour('additive-background', 'badge-chip-background', 'rgba(0, 0, 0, 0.05)'),
  outline: colour('outline', '10-percent-layer', 'rgba(0, 0, 0, 0.1)'),
  error: colour('text-error', 'error-indicator', '#990412'),
});

export const FONT = 'Roboto, Arial, sans-serif';

/**
 * Set styles so that neither the page's rules nor a CSP can undo them.
 *
 * @param {{ style: { setProperty(name: string, value: string, priority?: string): void } }} element
 * @param {Record<string, string>} properties
 */
export function styleOf(element, properties) {
  for (const [name, value] of Object.entries(properties)) {
    element.style.setProperty(name, value, 'important');
  }
}

/**
 * A ring while the keyboard is on `element`. `all: initial` takes the
 * browser's own away, and inline styles have no `:focus-visible`.
 *
 * @param {HTMLElement} element
 */
export function ringOnFocus(element) {
  element.addEventListener('focus', () => {
    if (element.matches?.(':focus-visible')) styleOf(element, { outline: `2px solid ${COLOURS.accent}`, 'outline-offset': '1px' });
  });
  element.addEventListener('blur', () => styleOf(element, { outline: 'none' }));
}
