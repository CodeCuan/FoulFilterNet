// Just enough of a document to drive an adapter: elements are EventTargets
// with children, attributes and a style that records setProperty. Events do
// not bubble; dispatch them at the element that listens.

class FakeStyle {
  values = new Map();
  setProperty(name, value, priority) {
    this.values.set(name, { value, priority });
  }
  getPropertyValue(name) {
    return this.values.get(name)?.value ?? '';
  }
}

export class FakeElement extends EventTarget {
  children = [];
  attributes = new Map();
  style = new FakeStyle();
  textContent = '';
  value = '';
  focuses = 0;
  removed = false;
  constructor(tag) {
    super();
    this.tagName = tag.toUpperCase();
  }
  setAttribute(name, value) {
    this.attributes.set(name, String(value));
  }
  getAttribute(name) {
    return this.attributes.get(name) ?? null;
  }
  append(...nodes) {
    this.children.push(...nodes);
  }
  focus() {
    this.focuses++;
  }
  remove() {
    this.removed = true;
  }
  get shown() {
    return this.style.getPropertyValue('display') !== 'none';
  }
}

export const fakeDocument = () => ({ createElement: (tag) => new FakeElement(tag) });
