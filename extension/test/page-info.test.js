import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { CHANNEL_SELECTOR, WATCH_SELECTOR, createPageInfo, videoTitle } from '../src/page-info.js';

const A = 'YwARwww5aFo';
const B = 'jNQXAC9IVRw';

/** YouTube's page: `shown` is the video its body is about. */
function page({ title = 'A video - YouTube', shown = A, channel = '\n  Some channel ' } = {}) {
  const doc = {
    title,
    shown,
    querySelector(selector) {
      if (selector === WATCH_SELECTOR) return doc.shown === null ? null : { getAttribute: () => doc.shown };
      if (selector === CHANNEL_SELECTOR) return channel === null ? null : { textContent: channel };
      return null;
    },
  };
  return doc;
}

describe('videoTitle', () => {
  for (const [title, expected] of [
    ['Me at the zoo - YouTube', 'Me at the zoo'],
    ['(3) Me at the zoo - YouTube', 'Me at the zoo'],
    ['(99+) Me at the zoo - YouTube', 'Me at the zoo'],
    ['A - YouTube - YouTube', 'A - YouTube'],
    ['1999 (3) take two - YouTube', '1999 (3) take two'],
    ['YouTube', null],
    ['(3) YouTube', null],
    ['', null],
    [undefined, null],
  ]) {
    it(`reads ${JSON.stringify(title)}`, () => assert.equal(videoTitle(title), expected));
  }

  it('is capped at what the server keeps', () => {
    assert.equal(videoTitle('x'.repeat(400)).length, 300);
  });
});

describe('page info', () => {
  it('reads the title and the channel', () => {
    assert.deepEqual(createPageInfo({ document: page() }).read(A), { title: 'A video', channel: 'Some channel' });
  });

  it('has no channel when the page shows none', () => {
    assert.equal(createPageInfo({ document: page({ channel: null }) }).read(A).channel, null);
  });

  it('says nothing while the page is still about another video', () => {
    assert.deepEqual(createPageInfo({ document: page({ shown: A }) }).read(B), { title: null, channel: null });
  });

  it('says nothing while the tab still has the title of the video just left', () => {
    const document = page();
    const info = createPageInfo({ document });
    info.left(A);
    document.shown = B;
    assert.deepEqual(info.read(B), { title: null, channel: null });
  });

  it('reads the new title once it is there', () => {
    const document = page();
    const info = createPageInfo({ document });
    info.left(A);
    Object.assign(document, { shown: B, title: 'Another - YouTube' });
    assert.equal(info.read(B).title, 'Another');
  });

  it('believes the title after a return to the same video', () => {
    const info = createPageInfo({ document: page() });
    info.left(A);
    assert.equal(info.read(A).title, 'A video');
  });

  it('works on a page without the watch element, as the harness', () => {
    assert.equal(createPageInfo({ document: page({ shown: null }) }).read(A).title, 'A video');
  });
});
