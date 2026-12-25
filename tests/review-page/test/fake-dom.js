// Just enough of a document to drive review.js: a tree, listeners, attributes and focus.
// innerHTML and its kin throw, which is how every page test also checks that nothing
// from a flag is ever read as markup.

class FakeText {
  parentNode = null;
  constructor(text) {
    this.textContent = String(text);
  }
}

export class FakeElement extends EventTarget {
  childNodes = [];
  parentNode = null;
  style = {};
  hidden = false;
  disabled = false;
  open = false;
  value = '';
  title = '';
  type = '';
  className = '';
  clientWidth = 1000;
  scrolled = 0;
  #attributes = new Map();

  constructor(tagName, document) {
    super();
    this.tagName = tagName.toUpperCase();
    this.ownerDocument = document;
  }
  setAttribute(name, value) {
    this.#attributes.set(name, String(value));
  }
  getAttribute(name) {
    return this.#attributes.get(name) ?? null;
  }
  set href(value) {
    this.setAttribute('href', value);
  }
  get href() {
    return this.getAttribute('href') ?? '';
  }
  set innerHTML(_) {
    throw new Error('innerHTML must never be used here');
  }
  set outerHTML(_) {
    throw new Error('outerHTML must never be used here');
  }
  insertAdjacentHTML() {
    throw new Error('insertAdjacentHTML must never be used here');
  }
  get firstChild() {
    return this.childNodes[0] ?? null;
  }
  get nextSibling() {
    const all = this.parentNode?.childNodes ?? [];
    return all[all.indexOf(this) + 1] ?? null;
  }
  insertBefore(node, place) {
    node.parentNode?.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
    node.parentNode = this;
    const at = place ? this.childNodes.indexOf(place) : this.childNodes.length;
    this.childNodes.splice(at, 0, node);
  }
  append(...nodes) {
    for (const node of nodes) {
      this.insertBefore(typeof node === 'object' ? node : new FakeText(node), null);
    }
  }
  remove() {
    this.parentNode?.childNodes.splice(this.parentNode.childNodes.indexOf(this), 1);
    this.parentNode = null;
  }
  replaceChildren(...nodes) {
    for (const child of this.childNodes) child.parentNode = null;
    this.childNodes = [];
    this.append(...nodes);
  }
  get textContent() {
    return this.childNodes.map((child) => child.textContent).join('');
  }
  set textContent(text) {
    this.replaceChildren(String(text));
  }
  contains(node) {
    for (let at = node; at; at = at.parentNode) if (at === this) return true;
    return false;
  }
  *walk() {
    for (const child of this.childNodes) {
      if (!(child instanceof FakeElement)) continue;
      yield child;
      yield* child.walk();
    }
  }
  get shown() {
    for (let at = this; at; at = at.parentNode) if (at.hidden) return false;
    return true;
  }
  focus() {
    this.ownerDocument.activeElement = this;
    this.dispatchEvent(new Event('focus'));
  }
  select() {}
  scrollIntoView() {
    this.scrolled++;
  }
  setPointerCapture() {}
  getBoundingClientRect() {
    return { left: 0, top: 0 };
  }
  getContext() {
    return { clearRect() {}, fillRect() {} };
  }
}

export class FakeDocument extends EventTarget {
  activeElement = null;
  visibilityState = 'visible';
  createElement(tagName) {
    return new FakeElement(tagName, this);
  }
  querySelector() {
    return null;
  }
}

export class FakeWindow extends EventTarget {
  devicePixelRatio = 1;
  timers = [];
  copied = null;
  navigator = { clipboard: { writeText: async (text) => void (this.copied = text) } };
  #hash = '';
  location = ((window) => ({
    get hash() {
      return window.#hash;
    },
    set hash(value) {
      window.#hash = value && !value.startsWith('#') ? `#${value}` : value;
      window.dispatchEvent(new Event('hashchange'));
    },
  }))(this);
  setTimeout(run, wait) {
    this.timers.push({ run, wait });
    return this.timers.length;
  }
  clearTimeout(id) {
    if (id) this.timers[id - 1].run = null;
  }
  requestAnimationFrame() {}
}

/** An event with the members review.js reads. */
export const event = (type, members = {}) =>
  Object.assign(new Event(type, { cancelable: true }), members);
