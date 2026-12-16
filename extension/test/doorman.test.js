// doorman.js: the HTTP client for Doorman, the launcher (D04). A fake fetch
// stands in for Doorman; every call resolves to a value, never rejects.

import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { DOORMAN_TIMEOUT_MS, createDoormanClient, parseDoormanState } from '../src/doorman.js';

const STATE = Object.freeze({
  desired: 'on',
  container: 'running',
  ready: true,
  detail: null,
  idleStopAt: '2026-12-16T10:53:07.76458Z',
});

/** A Response-like answer. */
const respond = (body, status = 200) => ({
  ok: status >= 200 && status < 300,
  status,
  statusText: 'x',
  text: async () => (typeof body === 'string' ? body : JSON.stringify(body)),
});

/** A client over a fake fetch that records its calls and answers with `answer(url, init)`. */
function clientWith(answer = () => respond(STATE), options = {}) {
  const calls = [];
  const fetch = async (url, init) => {
    calls.push({ url, init });
    return answer(url, init);
  };
  return { calls, client: createDoormanClient({ baseUrl: 'http://localhost:8001/', fetch, ...options }) };
}

describe('doorman: parseDoormanState', () => {
  it('takes a full state', () => {
    assert.deepEqual(parseDoormanState(STATE), STATE);
  });

  it('copies only the known fields', () => {
    assert.equal('extra' in parseDoormanState({ ...STATE, extra: 1 }), false);
  });

  it('refuses an unknown desired', () => {
    assert.equal(parseDoormanState({ ...STATE, desired: 'maybe' }), null);
  });

  it('refuses an unknown container state', () => {
    assert.equal(parseDoormanState({ ...STATE, container: 'paused' }), null);
  });

  it('refuses a ready that is not a boolean', () => {
    assert.equal(parseDoormanState({ ...STATE, ready: 'yes' }), null);
  });

  it('reads a missing detail as null', () => {
    const { detail, ...rest } = STATE;
    assert.equal(parseDoormanState(rest).detail, null);
  });

  it('reads a missing idleStopAt as null', () => {
    const { idleStopAt, ...rest } = STATE;
    assert.equal(parseDoormanState(rest).idleStopAt, null);
  });

  it('reads an unparseable idleStopAt as null', () => {
    assert.equal(parseDoormanState({ ...STATE, idleStopAt: 'soon' }).idleStopAt, null);
  });

  it('reads a non-string detail as null', () => {
    assert.equal(parseDoormanState({ ...STATE, detail: 5 }).detail, null);
  });

  it('refuses a non-object', () => {
    assert.equal(parseDoormanState('on'), null);
  });

  it('accepts every container state of the contract', () => {
    for (const container of ['running', 'starting', 'stopped', 'missing', 'error']) {
      assert.equal(parseDoormanState({ ...STATE, container }).container, container);
    }
  });
});

describe('doorman: requests', () => {
  it('reads GET /state', async () => {
    const { client, calls } = clientWith();
    await client.state();
    assert.deepEqual([calls[0].url, calls[0].init.method], ['http://localhost:8001/state', 'GET']);
  });

  it('switches on with POST /on', async () => {
    const { client, calls } = clientWith();
    await client.on();
    assert.deepEqual([calls[0].url, calls[0].init.method], ['http://localhost:8001/on', 'POST']);
  });

  it('switches off with POST /off', async () => {
    const { client, calls } = clientWith();
    await client.off();
    assert.deepEqual([calls[0].url, calls[0].init.method], ['http://localhost:8001/off', 'POST']);
  });

  it('sends no body (Doorman takes none)', async () => {
    const { client, calls } = clientWith();
    await client.on();
    assert.equal(calls[0].init.body, undefined);
  });

  it('asks for JSON', async () => {
    const { client, calls } = clientWith();
    await client.state();
    assert.equal(calls[0].init.headers.Accept, 'application/json');
  });

  it('can be aborted (a timeout signal)', async () => {
    const { client, calls } = clientWith();
    await client.state();
    assert.ok(calls[0].init.signal instanceof AbortSignal);
  });

  it('allows a slow stop: the timeout is at least 20 s', () => {
    assert.ok(DOORMAN_TIMEOUT_MS >= 20_000);
  });
});

describe('doorman: answers', () => {
  it('hands back the state', async () => {
    const { client } = clientWith();
    assert.deepEqual(await client.state(), { ok: true, state: STATE });
  });

  it('is unreachable when fetch rejects', async () => {
    const { client } = clientWith(() => {
      throw new TypeError('Failed to fetch');
    });
    assert.equal((await client.on()).error.kind, 'unreachable');
  });

  it('names the address when unreachable', async () => {
    const { client } = clientWith(() => {
      throw new TypeError('Failed to fetch');
    });
    assert.match((await client.state()).error.detail, /localhost:8001/);
  });

  it('is http for a 403 (a web page origin)', async () => {
    const { client } = clientWith(() => respond('', 403));
    assert.deepEqual([(await client.on()).error.kind, (await client.on()).error.status], ['http', 403]);
  });

  it('is bad_response for a body that is not JSON', async () => {
    const { client } = clientWith(() => respond('<html>'));
    assert.equal((await client.state()).error.kind, 'bad_response');
  });

  it('is bad_response for JSON of another shape (not Doorman on that port)', async () => {
    const { client } = clientWith(() => respond({ status: 'ok' }));
    assert.equal((await client.state()).error.kind, 'bad_response');
  });

  it('is a timeout when nothing answers in time', async () => {
    let fire;
    const { client } = clientWith(
      (url, init) =>
        new Promise((resolve, reject) => init.signal.addEventListener('abort', () => reject(new Error('aborted')))),
      { setTimeout: (fn) => ((fire = fn), 1), clearTimeout: () => {} },
    );
    const pending = client.off();
    fire();
    assert.equal((await pending).error.kind, 'timeout');
  });

  it('never rejects', async () => {
    const { client } = clientWith(() => Promise.reject(new Error('x')));
    await assert.doesNotReject(client.state());
  });
});
