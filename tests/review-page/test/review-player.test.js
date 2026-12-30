import { beforeEach, describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { createPlayer } from '../../../src/FoulFilterNet.Web/wwwroot/review-player.js';

class FakeContext {
  currentTime = 10;
  outputLatency = 0.05;
  state = 'suspended';
  sources = [];
  gains = [];
  async resume() {
    this.state = 'running';
  }
  async decodeAudioData(bytes) {
    return { bytes };
  }
  createBufferSource() {
    const source = {
      playbackRate: { value: 1 },
      connect() {}, disconnect() {}, stopped: false,
      start(...when) { this.started = when; },
      stop() { this.stopped = true; },
    };
    this.sources.push(source);
    return source;
  }
  createGain() {
    const calls = [];
    const gain = {
      calls,
      connect() {}, disconnect() {},
      gain: {
        cancelScheduledValues: () => calls.splice(0),
        setValueAtTime: (value, time) => calls.push(['set', value, time]),
        linearRampToValueAtTime: (value, time) => calls.push(['ramp', value, time]),
      },
    };
    this.gains.push(gain);
    return gain;
  }
}

describe('the player', () => {
  let context;
  let ended;
  let player;
  beforeEach(async () => {
    context = new FakeContext();
    ended = [];
    player = createPlayer({ createContext: () => context, onEnded: (at) => ended.push(at) });
    player.load(await player.decode('bytes'));
    await player.play(20, 24, [{ start: 21, end: 22 }]);
  });

  it('plays the range asked for', () => assert.deepEqual(context.sources[0].started, [10.02, 20, 4]));
  it('closes the gain where the mute is', () => {
    const [set, ...ramps] = context.gains[0].calls;
    assert.deepEqual(set, ['set', 1, 10.02]);
    const silent = ramps.filter(([, value]) => value === 0).map(([, , time]) => time);
    assert.ok(Math.abs(silent[0] - 11.023) < 1e-9 && Math.abs(silent[1] - 12.017) < 1e-9, String(silent));
  });
  it('says what is being heard, not what is being mixed', () => {
    context.currentTime = 11.07;
    assert.ok(Math.abs(player.position() - 21) < 1e-9);
  });
  it('changes what is muted without starting again', () => {
    context.currentTime = 11.52;
    player.setMuted([]);
    assert.deepEqual(context.gains[0].calls, [['set', 1, 11.52]]);
    assert.equal(context.sources.length, 1);
  });
  it('reports a range that played out', () => {
    context.sources[0].onended();
    assert.deepEqual([ended, player.playing], [[24], false]);
  });
  it('does not report one that was stopped', () => {
    player.stop();
    assert.deepEqual([ended, player.playing, context.sources[0].stopped], [[], false, true]);
  });
  describe('at half speed', () => {
    beforeEach(async () => {
      player.stop();
      player.setRate(0.5);
      await player.play(20, 24, [{ start: 21, end: 22 }]);
    });
    it('slows the sound', () => assert.equal(context.sources[1].playbackRate.value, 0.5));
    it('says where in the clip it is, not how long it has played', () => {
      context.currentTime = 12.07;
      assert.ok(Math.abs(player.position() - 21) < 1e-9, String(player.position()));
    });
    it('closes the gain when the mute is reached, which is later', () => {
      const silent = context.gains[1].calls.filter(([, value]) => value === 0).map(([, , time]) => time);
      assert.ok(Math.abs(silent[0] - 12.026) < 1e-9 && Math.abs(silent[1] - 14.014) < 1e-9, String(silent));
    });
  });
  it('changes speed where it is, without starting again', () => {
    context.currentTime = 11.02;
    player.setRate(0.5);
    context.currentTime = 13.07;
    assert.equal(context.sources.length, 1);
    assert.equal(context.sources[0].playbackRate.value, 0.5);
    assert.ok(Math.abs(player.position() - 22) < 1e-9, String(player.position()));
  });
  it('moves the mutes still to come when the speed changes', () => {
    context.currentTime = 10.52;
    player.setRate(0.5);
    const silent = context.gains[0].calls.filter(([, value]) => value === 0).map(([, , time]) => time);
    assert.ok(Math.abs(silent[0] - 11.526) < 1e-9, String(silent));
  });
  it('drops a play overtaken while the browser was still being asked', async () => {
    context.state = 'suspended';
    const asked = player.play(20, 21, []);
    player.stop();
    await asked;
    assert.equal(player.playing, false);
  });
});
