// player-switch.js against a tiny fake document, as overlay.test.js: elements
// are EventTargets with children, attributes, a style that records
// setProperty, and a shadow root. Just enough to drive the adapter.

import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { BELOW_SELECTOR, SWITCH_HOST_ID, createPlayerSwitch } from '../src/player-switch.js';

class FakeStyle {
  values = new Map();
  setProperty(name, value, priority) {
    this.values.set(name, { value, priority });
  }
  removeProperty(name) {
    this.values.delete(name);
  }
  get(name) {
    return this.values.get(name)?.value;
  }
}

class FakeNode extends EventTarget {
  children = [];
  parentNode = null;
  #adopt(node) {
    node.parentNode?.children.splice(node.parentNode.children.indexOf(node), 1);
    node.parentNode = this;
  }
  append(...nodes) {
    for (const node of nodes) {
      this.#adopt(node);
      this.children.push(node);
    }
  }
  prepend(...nodes) {
    for (const node of [...nodes].reverse()) {
      this.#adopt(node);
      this.children.unshift(node);
    }
  }
  get firstChild() {
    return this.children[0] ?? null;
  }
  *walk() {
    for (const child of this.children) {
      yield child;
      yield* child.walk();
      if (child.shadow) yield* child.shadow.walk();
    }
  }
}

class FakeElement extends FakeNode {
  id = '';
  type = '';
  hidden = false;
  textContent = '';
  title = '';
  style = new FakeStyle();
  attributes = new Map();
  shadow = null;
  shadowMode = null;
  /** Selectors this element answers to in querySelector. */
  selectors = [];

  constructor(tagName) {
    super();
    this.tagName = tagName.toUpperCase();
  }
  setAttribute(name, value) {
    this.attributes.set(name, String(value));
  }
  getAttribute(name) {
    return this.attributes.get(name) ?? null;
  }
  attachShadow({ mode }) {
    this.shadowMode = mode;
    this.shadow = new FakeNode();
    return this.shadow;
  }
  querySelector(selector) {
    return [...this.walk()].find((e) => e.selectors.includes(selector)) ?? null;
  }
  remove() {
    if (!this.parentNode) return;
    this.parentNode.children.splice(this.parentNode.children.indexOf(this), 1);
    this.parentNode = null;
  }
}

class FakeDocument {
  body = new FakeElement('body');
  createElement(tag) {
    return new FakeElement(tag);
  }
  getElementById(id) {
    return [...this.body.walk()].find((e) => e.id === id) ?? null;
  }
}

const ON = Object.freeze({ visible: true, enabled: true });
const OFF = Object.freeze({ visible: true, enabled: false });
const HIDDEN = Object.freeze({ visible: false, enabled: true });

function setup() {
  const document = new FakeDocument();
  const below = new FakeElement('div');
  below.id = 'below';
  const metadata = new FakeElement('ytd-watch-metadata');
  const title = new FakeElement('div');
  title.id = 'title';
  metadata.append(title);
  below.append(metadata);
  document.body.append(below);
  const toggles = [];
  const sw = createPlayerSwitch({ document, onToggle: (enabled) => toggles.push(enabled) });
  const inside = () => [...sw.host.shadow.walk()];
  const button = () => inside().find((e) => e.tagName === 'BUTTON');
  const click = () => {
    const event = new Event('click', { bubbles: true, cancelable: true });
    button().dispatchEvent(event);
    return event;
  };
  return { document, below, title, toggles, sw, inside, button, click };
}

describe('player switch: placement', () => {
  it('looks under the player on a watch page', () => {
    assert.equal(BELOW_SELECTOR, 'ytd-watch-flexy #below');
  });

  it('is not in the page until rendered', () => {
    assert.equal(setup().sw.host.parentNode, null);
  });

  it('goes first under the player, above the title', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(s.below.firstChild, s.sw.host);
  });

  it('has a findable id', () => {
    assert.equal(setup().sw.host.id, SWITCH_HOST_ID);
  });

  it('uses a closed shadow root', () => {
    assert.equal(setup().sw.host.shadowMode, 'closed');
  });

  it('does not duplicate itself over many renders', () => {
    const s = setup();
    for (let i = 0; i < 5; i++) s.sw.render(ON, s.below);
    assert.equal(s.below.children.filter((c) => c.id === SWITCH_HOST_ID).length, 1);
  });

  it('removes a switch left behind by an earlier content script', () => {
    const s = setup();
    const stale = createPlayerSwitch({ document: s.document, onToggle: () => {} });
    stale.render(ON, s.below);
    s.sw.render(ON, s.below);
    assert.deepEqual(
      s.below.children.filter((c) => c.id === SWITCH_HOST_ID),
      [s.sw.host],
    );
  });

  it('puts itself back when YouTube takes it out', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    s.sw.host.remove();
    s.sw.render(ON, s.below);
    assert.equal(s.below.firstChild, s.sw.host);
  });

  it('moves to a new container when YouTube replaces it', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    const next = new FakeElement('div');
    s.sw.render(ON, next);
    assert.deepEqual([next.firstChild, s.below.children.includes(s.sw.host)], [s.sw.host, false]);
  });

  it('leaves the page when there is nowhere to go', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    s.sw.render(ON, null);
    assert.equal(s.sw.host.parentNode, null);
  });

  it('is hidden when the model says so', () => {
    const s = setup();
    s.sw.render(HIDDEN, s.below);
    assert.equal(s.sw.host.style.get('display'), 'none');
  });

  it('is shown when the model says so', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(s.sw.host.style.get('display'), 'flex');
  });
});

describe('player switch: a row of its own above the title', () => {
  it('stays in the flow, so it moves with YouTube at every width', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(s.sw.host.style.get('position'), 'static');
  });

  it('sits at the left, where the title starts', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(s.sw.host.style.get('justify-content'), 'flex-start');
  });

  it('keeps a little space between itself and the title', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.ok(parseInt(s.sw.host.style.get('margin-bottom'), 10) > 0);
  });

  it('leaves the title alone', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(s.title.style.values.size, 0);
  });
});

describe('player switch: the status dot (D07)', () => {
  const dot = (s) => s.inside().find((e) => e.attributes.get('data-part') === 'status');

  it('has a dot', () => {
    assert.ok(dot(setup()));
  });

  it('colours the dot by status', () => {
    const s = setup();
    s.sw.render({ ...ON, status: 'catching-up' }, s.below);
    assert.equal(dot(s).style.get('background'), '#e37400');
  });

  it('follows the status across renders', () => {
    const s = setup();
    s.sw.render({ ...ON, status: 'catching-up' }, s.below);
    s.sw.render({ ...ON, status: 'filtering' }, s.below);
    assert.equal(dot(s).style.get('background'), '#188038');
  });

  it('says what the status means in its tooltip', () => {
    const s = setup();
    s.sw.render({ ...ON, status: 'catching-up' }, s.below);
    assert.match(dot(s).title, /catching up/i);
  });

  it('puts the status in the switch tooltip too', () => {
    const s = setup();
    s.sw.render({ ...ON, status: 'catching-up' }, s.below);
    assert.match(s.button().title, /catching up/i);
  });

  it('is idle without a status', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(dot(s).style.get('background'), '#5f6368');
  });
});

describe('player switch: the swear count (D08)', () => {
  const count = (s) => s.inside().find((e) => e.attributes.get('data-part') === 'count');
  const FOUND = Object.freeze({ ...ON, status: 'filtering', count: { found: 12, played: 3, complete: false } });

  it('has a count', () => {
    assert.ok(count(setup()));
  });

  it('comes after the dot', () => {
    const parts = setup().sw.host.shadow.children.map((e) => e.attributes.get('data-part'));
    assert.deepEqual(parts.slice(-2), ['status', 'count']);
  });

  it('is hidden without a count', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(count(s).style.get('display'), 'none');
  });

  it('shows the number found', () => {
    const s = setup();
    s.sw.render(FOUND, s.below);
    assert.equal(count(s).textContent, '12');
  });

  it('is shown with a count', () => {
    const s = setup();
    s.sw.render(FOUND, s.below);
    assert.equal(count(s).style.get('display'), 'inline-block');
  });

  it('shows zero rather than hiding', () => {
    const s = setup();
    s.sw.render({ ...FOUND, count: { found: 0, played: 0, complete: false } }, s.below);
    assert.equal(count(s).textContent, '0');
  });

  it('follows the count across renders', () => {
    const s = setup();
    s.sw.render(FOUND, s.below);
    s.sw.render({ ...FOUND, count: { found: 13, played: 3, complete: false } }, s.below);
    assert.equal(count(s).textContent, '13');
  });

  it('hides again when the count goes away', () => {
    const s = setup();
    s.sw.render(FOUND, s.below);
    s.sw.render({ ...OFF, status: 'off' }, s.below);
    assert.equal(count(s).style.get('display'), 'none');
  });

  it('says what it counts in its tooltip', () => {
    const s = setup();
    s.sw.render(FOUND, s.below);
    assert.match(count(s).title, /12 swears found so far.*3 already censored/);
  });

  it('says the same to assistive technology', () => {
    const s = setup();
    s.sw.render(FOUND, s.below);
    assert.equal(count(s).getAttribute('aria-label'), count(s).title);
  });

  it('does not announce every new swear', () => {
    assert.equal(count(setup()).getAttribute('aria-live'), 'off');
  });

  it('takes its colours from YouTube, so it follows light and dark', () => {
    const c = count(setup());
    assert.deepEqual([c.style.get('color'), c.style.get('background')].map((v) => v.includes('var(--yt-spec-')), [true, true]);
  });

  it('keeps its digits from jiggling as the count changes', () => {
    assert.equal(count(setup()).style.get('font-variant-numeric'), 'tabular-nums');
  });
});

describe('player switch: what it shows', () => {
  it('is a switch to assistive technology', () => {
    assert.equal(setup().button().getAttribute('role'), 'switch');
  });

  it('is checked when on', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(s.button().getAttribute('aria-checked'), 'true');
  });

  it('is unchecked when off', () => {
    const s = setup();
    s.sw.render(OFF, s.below);
    assert.equal(s.button().getAttribute('aria-checked'), 'false');
  });

  it('says FoulFilter and its state', () => {
    const s = setup();
    s.sw.render(OFF, s.below);
    const text = s.inside().map((e) => e.textContent).join(' ');
    assert.match(text, /FoulFilter.*Off/);
  });

  it('follows the state across renders', () => {
    const s = setup();
    s.sw.render(OFF, s.below);
    s.sw.render(ON, s.below);
    assert.equal(s.button().getAttribute('aria-checked'), 'true');
  });

  it('has a tooltip saying what a click does', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.match(s.button().title, /turn .*off/i);
  });

  it('takes its colours from YouTube, so it follows light and dark', () => {
    const s = setup();
    const colours = s.inside().flatMap((e) => [e.style.get('color'), e.style.get('background')]).filter(Boolean);
    assert.ok(colours.some((c) => c.includes('var(--yt-spec-')));
  });

  it('sets every style through the CSSOM as important', () => {
    const s = setup();
    const all = [s.sw.host, ...s.inside()].flatMap((e) => [...e.style.values.values()]);
    assert.ok(all.every((v) => v.priority === 'important'));
  });
});

describe('player switch: clicks', () => {
  it('asks to turn it off when on', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    s.click();
    assert.deepEqual(s.toggles, [false]);
  });

  it('asks to turn it on when off', () => {
    const s = setup();
    s.sw.render(OFF, s.below);
    s.click();
    assert.deepEqual(s.toggles, [true]);
  });

  it('keeps the click from YouTube', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    assert.equal(s.click().defaultPrevented, true);
  });

  it('does nothing once destroyed', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    s.sw.destroy();
    s.click();
    assert.deepEqual(s.toggles, []);
  });

  it('leaves the page when destroyed', () => {
    const s = setup();
    s.sw.render(ON, s.below);
    s.sw.destroy();
    assert.equal(s.sw.host.parentNode, null);
  });

  it('stays out once destroyed', () => {
    const s = setup();
    s.sw.destroy();
    s.sw.render(ON, s.below);
    assert.equal(s.sw.host.parentNode, null);
  });
});

describe('player switch: the rest of the row (F04)', () => {
  /** A row holding a note box, in a page that says what has the focus. */
  function row() {
    const s = setup();
    const note = new FakeElement('input');
    note.focuses = 0;
    note.focus = () => note.focuses++;
    let mutated = null;
    const removed = [];
    let pressElsewhere = null;
    s.document.addEventListener = (type, listener) => (pressElsewhere = listener);
    class Observer {
      constructor(callback) {
        mutated = callback;
      }
      observe() {}
      disconnect() {}
    }
    const sw = createPlayerSwitch({
      document: s.document,
      onToggle: () => {},
      trailing: note,
      onRemoved: () => removed.push(1),
      MutationObserver: Observer,
    });
    Object.defineProperty(sw.host, 'isConnected', { get: () => sw.host.parentNode !== null });
    s.document.activeElement = s.document.body;
    sw.render(ON, s.below);
    const focusNote = () => {
      sw.host.shadow.activeElement = note;
      sw.host.dispatchEvent(new Event('focusin'));
    };
    return { ...s, sw, note, removed, focusNote, pressElsewhere, mutate: () => mutated([]) };
  }

  it('puts what follows the count last', () => {
    const r = row();
    assert.equal(r.sw.host.shadow.children.at(-1), r.note);
  });

  it('wraps where it is narrow', () => {
    assert.equal(row().sw.host.style.get('flex-wrap'), 'wrap');
  });

  for (const type of ['keydown', 'keypress', 'keyup']) {
    it(`keeps every ${type} from YouTube, and lets it work`, () => {
      const r = row();
      const event = new Event(type, { bubbles: true, cancelable: true });
      let stopped = false;
      event.stopPropagation = () => (stopped = true);
      r.sw.host.dispatchEvent(event);
      assert.deepEqual([stopped, event.defaultPrevented], [true, false]);
    });
  }

  it('gives the focus back when the page took the row out', () => {
    const r = row();
    r.focusNote();
    r.sw.host.remove();
    r.sw.host.shadow.activeElement = null;
    r.sw.render(ON, r.below);
    assert.equal(r.note.focuses, 1);
  });

  it('does not take the focus from where the user has gone', () => {
    const r = row();
    r.focusNote();
    r.sw.host.remove();
    r.sw.host.shadow.activeElement = null;
    r.document.activeElement = new FakeElement('input');
    r.sw.render(ON, r.below);
    assert.equal(r.note.focuses, 0);
  });

  it('gives it back when the page moved something around the row', () => {
    const r = row();
    r.focusNote();
    r.sw.host.shadow.activeElement = null;
    r.sw.host.dispatchEvent(new Event('focusout'));
    r.sw.render(ON, r.below);
    assert.equal(r.note.focuses, 1);
  });

  for (const [how, leave] of [
    ['to another element', (r) => r.sw.host.dispatchEvent(Object.assign(new Event('focusout'), { relatedTarget: {} }))],
    ['by a press elsewhere', (r) => r.pressElsewhere({ target: r.below })],
  ]) {
    it(`forgets the focus once the user goes ${how}`, () => {
      const r = row();
      r.focusNote();
      r.sw.host.shadow.activeElement = null;
      leave(r);
      r.sw.render(ON, r.below);
      assert.equal(r.note.focuses, 0);
    });
  }

  it('gives the focus back when the page moved the row', () => {
    const r = row();
    r.focusNote();
    r.sw.host.shadow.activeElement = null;
    r.sw.host.dispatchEvent(new Event('focusout'));
    r.mutate();
    assert.equal(r.note.focuses, 1);
  });

  it('does not bring the focus back to a part that is hidden now', () => {
    const r = row();
    r.focusNote();
    r.sw.host.shadow.activeElement = null;
    r.note.getClientRects = () => [];
    r.sw.render(ON, r.below);
    assert.equal(r.note.focuses, 0);
  });

  it('says at once when the page takes it out, and not for other changes', () => {
    const r = row();
    r.mutate();
    r.sw.host.remove();
    r.mutate();
    assert.equal(r.removed.length, 1);
  });
});
