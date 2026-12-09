import { describe, expect, it, vi } from 'vitest';

vi.mock('../telemetry/connection', () => ({ getClient: () => ({ onMedia: () => () => {}, send: () => true }), onClientCreated: () => {} }));

import { currentPositionMs, formatTime, LevelHistory, peakToDots } from './mediaStore';
import { deckPressMessage, mediaCommand, parseServerMessage, subscribeMessage, volumeCommand, type MediaMessage } from '../telemetry/protocol';

const media = (over: Partial<MediaMessage> = {}): MediaMessage => ({
  v: 1, type: 'media', available: true, source: 'spotify', sourceName: 'Spotify', title: 'Song', artist: 'Artist', album: 'Album',
  status: 'playing', positionMs: 60_000, durationMs: 200_000, canPlayPause: true, canNext: true, canPrevious: true, canSeek: true,
  canShuffle: true, canRepeat: true, shuffle: false, repeat: 'none', artId: 'a0123', ...over,
});

describe('level meter scale', () => {
  it('maps peaks to dots relative to the recent maximum, 15 dB range', () => {
    expect(peakToDots(0, 1)).toBe(0);
    expect(peakToDots(Number.NaN, 1)).toBe(0);
    expect(peakToDots(0.0005, 0.02)).toBe(0); // silence stays dark
    expect(peakToDots(1, 1)).toBe(8); // at the reference: full
    expect(peakToDots(0.5, 1)).toBe(5); // −6 dB below it
    expect(peakToDots(0.25, 1)).toBe(2); // −12 dB
    expect(peakToDots(0.17, 1)).toBe(0); // −15 dB: bottom
    // A quiet output (master at low volume) uses the full height too.
    expect(peakToDots(0.05, 0.05)).toBe(8);
    expect(peakToDots(0.025, 0.05)).toBe(5);
    // Tiny reference is clamped: near-silence isn't amplified to full scale.
    expect(peakToDots(0.002, 0.002)).toBeLessThan(4);
  });

  it('tracks a decaying reference per meter', () => {
    const h = new LevelHistory(4);
    h.push(0.8, { spotify: 0.9 });
    expect(h.reference('master')).toBeCloseTo(0.8);
    for (let i = 0; i < 130; i++) h.push(0.1, { spotify: 0.9 });
    expect(h.reference('master')).toBeLessThan(0.45); // ~10 s later: about half
    expect(h.reference('spotify')).toBeCloseTo(0.9);
  });
});

describe('position', () => {
  it('extrapolates while playing, holds while paused, never passes the end', () => {
    expect(currentPositionMs(media(), 1000, 3500)).toBe(62_500);
    expect(currentPositionMs(media({ status: 'paused' }), 1000, 3500)).toBe(60_000);
    expect(currentPositionMs(media({ positionMs: 199_000 }), 0, 10_000)).toBe(200_000);
    expect(currentPositionMs(media({ positionMs: null }), 0, 1)).toBeNull();
    expect(currentPositionMs(null, 0, 1)).toBeNull();
  });

  it('formats times', () => {
    expect(formatTime(0)).toBe('0:00');
    expect(formatTime(214_900)).toBe('3:34');
    expect(formatTime(3_725_000)).toBe('1:02:05');
    expect(formatTime(null)).toBe('–:––');
  });
});

describe('LevelHistory', () => {
  it('keeps the last N samples per meter, oldest first, zero for silent apps', () => {
    const h = new LevelHistory(3);
    h.push(0.1, { spotify: 0.5 });
    h.push(0.2, { spotify: 0.6 });
    h.push(0.3, {}); // spotify stopped
    h.push(0.4, { discord: 0.9 });
    const out = new Float32Array(3);
    expect([...h.read('master', out)].map((v) => +v.toFixed(1))).toEqual([0.2, 0.3, 0.4]);
    expect([...h.read('spotify', out)].map((v) => +v.toFixed(1))).toEqual([0.6, 0, 0]);
    expect([...h.read('discord', out)].map((v) => +v.toFixed(1))).toEqual([0, 0, 0.9]);
    expect([...h.read('unknown', out)]).toEqual([0, 0, 0]);
  });
});

describe('media protocol', () => {
  it('accepts valid media frames and rejects malformed ones', () => {
    expect(parseServerMessage(JSON.stringify(media()))?.type).toBe('media');
    expect(parseServerMessage(JSON.stringify(media({ status: 'exploding' as never })))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ ...media(), canSeek: 'yes' }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'audio', master: { name: 'Speakers', volume: 50, muted: false }, apps: [{ id: 'spotify', name: 'Spotify', volume: 60, muted: false, active: true, hasIcon: true }] }))?.type).toBe('audio');
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'audio', master: null, apps: [{ id: 'x' }] }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'levels', ts: 1, master: 0.5, apps: { spotify: 0.2 } }))?.type).toBe('levels');
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'levels', ts: 1, master: 0.5, apps: { spotify: 'loud' } }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'helper', connected: false, version: null }))?.type).toBe('helper');
  });

  it('builds commands the agent accepts', () => {
    expect(JSON.parse(mediaCommand({ action: 'seek', positionMs: 1000 }))).toEqual({ v: 1, type: 'media', action: 'seek', positionMs: 1000 });
    expect(JSON.parse(volumeCommand('spotify', { muted: true }))).toEqual({ v: 1, type: 'volume', target: 'spotify', muted: true });
    expect(JSON.parse(subscribeMessage(true))).toEqual({ v: 1, type: 'subscribe', levels: true });
    expect(JSON.parse(deckPressMessage('discord'))).toEqual({ v: 1, type: 'deck', button: 'discord' });
  });

  it('validates deck frames', () => {
    const button = { id: 'mic', label: 'Microphone', icon: 'mic', hasImage: false, color: null, active: true };
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'deck', buttons: [button] }))?.type).toBe('deck');
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'deck', buttons: [{ ...button, active: 'yes' }] }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'deck', buttons: 'x' }))).toBeNull();
  });
});
