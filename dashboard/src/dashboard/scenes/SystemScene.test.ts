import { describe, expect, it } from 'vitest';
import { processRows } from './SystemScene';
import { elapsed, isProtected } from '../ProcessActions';
import { endProcessMessage, parseServerMessage, type ProcessesTelemetry } from '../../telemetry/protocol';

const p: ProcessesTelemetry = {
  count: 200,
  byCpu: [
    { name: 'cs2', instances: 1, cpuPct: 12, memoryMB: 4000 },
    { name: 'chrome', instances: 20, cpuPct: 4, memoryMB: 2400 },
  ],
  byMemory: [
    { name: 'cs2', instances: 1, cpuPct: 12, memoryMB: 4000 },
    { name: 'chrome', instances: 20, cpuPct: 4, memoryMB: 2400 },
  ],
};

describe('processRows', () => {
  it('pins apps that do not respond on top, once', () => {
    const rows = processRows(p, 'cpu', [{ name: 'Chrome', title: 'x', since: 5 }]);
    expect(rows.map((r) => r.name)).toEqual(['Chrome', 'cs2']);
    expect(rows[0]!.hungSince).toBe(5);
    expect(rows[0]!.instances).toBe(20);
  });

  it('shows a hung app even when it is not among the busiest', () => {
    const rows = processRows(p, 'memory', [{ name: 'notepad', title: 'x', since: 1 }]);
    expect(rows[0]).toMatchObject({ name: 'notepad', cpuPct: null, memoryMB: null });
    expect(rows).toHaveLength(3);
  });
});

describe('ending apps', () => {
  it('never offers Windows or DexPanel', () => {
    expect(isProtected('csrss')).toBe(true);
    expect(isProtected('Explorer')).toBe(true);
    expect(isProtected('DexPanel.Agent')).toBe(true);
    expect(isProtected('chrome')).toBe(false);
  });

  it('builds the request and reads the replies', () => {
    expect(JSON.parse(endProcessMessage('chrome'))).toEqual({ v: 1, type: 'endProcess', target: 'chrome' });
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'hung', apps: [{ name: 'a', title: 'b', since: 1 }] }))).not.toBeNull();
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'hung', apps: [{ name: 'a' }] }))).toBeNull();
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'endProcessResult', name: 'a', ended: 1, error: null }))).not.toBeNull();
    expect(parseServerMessage(JSON.stringify({ v: 1, type: 'endProcessResult', name: 'a', ended: '1', error: null }))).toBeNull();
  });

  it('formats how long an app has hung', () => {
    expect(elapsed(0, 14_000)).toBe('14 s');
    expect(elapsed(0, 150_000)).toBe('2 min');
  });
});
