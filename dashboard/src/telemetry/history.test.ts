import { describe, expect, it } from 'vitest';
import { HistoryBuffer } from './history';
import type { TelemetryMessage } from './protocol';

const frame = (seq: number, cpu: number | null, down: number | null = null): TelemetryMessage => ({
  v: 1,
  type: 'telemetry',
  seq,
  ts: seq * 1000,
  systemUptimeSeconds: 1,
  cpu: cpu === null ? null : { name: null, loadPct: cpu, tempC: null, clockMHz: null, maxClockMHz: null, powerW: null, cores: [] },
  gpu: null,
  ram: null,
  storage: null,
  network: down === null ? null : { adapters: [], downloadBps: down, uploadBps: null, totalReceivedBytes: null, totalSentBytes: null },
  processes: null,
});

describe('HistoryBuffer', () => {
  it('keeps points oldest to newest and keeps nulls as gaps', () => {
    const h = new HistoryBuffer(10);
    h.push(frame(1, 10));
    h.push(frame(2, null));
    h.push(frame(3, 30, 500));
    const pts = h.points();
    expect(pts.map((p) => p.cpu)).toEqual([10, null, 30]);
    expect(pts.map((p) => p.down)).toEqual([null, null, 500]);
    expect(pts.map((p) => p.gpu)).toEqual([null, null, null]);
  });

  it('is bounded: wraps around and drops the oldest', () => {
    const h = new HistoryBuffer(3);
    for (let s = 1; s <= 5; s++) h.push(frame(s, s));
    expect(h.length).toBe(3);
    expect(h.points().map((p) => p.cpu)).toEqual([3, 4, 5]);
    expect(h.tail('cpu', 2)).toEqual([4, 5]);
  });

  it('ignores duplicate frames and notifies subscribers on change', () => {
    const h = new HistoryBuffer(5);
    let calls = 0;
    h.subscribe(() => calls++);
    h.push(frame(1, 1));
    h.push(frame(1, 1));
    expect(h.length).toBe(1);
    expect(calls).toBe(1);
  });
});
