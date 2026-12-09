import { describe, expect, it } from 'vitest';
import { health, peakAvg, trend } from './health';

const base = { cpuName: 'AMD Ryzen 7 7800X3D 8-Core Processor', gpuName: 'NVIDIA GeForce RTX 4070', gpuHotspot: null, ramPct: 40 };

describe('health', () => {
  it('is excellent with plenty of room and names the tighter chip', () => {
    const h = health({ ...base, cpuTemp: 60, gpuTemp: 55 }); // 7800X3D limit 89 → 29 left; 4070 limit 90 → 35 left
    expect(h).toMatchObject({ score: 100, label: 'Excellent', tone: 'ok', headroomC: 29, limitedBy: 'CPU' });
  });

  it('falls as a chip nears its own limit', () => {
    expect(health({ ...base, cpuTemp: 79, gpuTemp: 50 })).toMatchObject({ headroomC: 10, label: 'Warm', tone: 'warn' }); // 30 + 28 = 58
    expect(health({ ...base, cpuTemp: 88, gpuTemp: 50 })).toMatchObject({ label: 'Hot', tone: 'crit' });
  });

  it('takes off a little when memory is nearly full', () => {
    expect(health({ ...base, cpuTemp: 50, gpuTemp: 50, ramPct: 98 }).score).toBe(88);
  });

  it('works with one chip, and says so with none', () => {
    expect(health({ ...base, cpuTemp: null, gpuTemp: 70 })).toMatchObject({ limitedBy: 'GPU', headroomC: 20 });
    expect(health({ ...base, cpuTemp: null, gpuTemp: null }).score).toBeNull();
  });
});

describe('trend', () => {
  const flat = Array<number>(40).fill(60);
  it('needs enough points', () => expect(trend([60, 61])).toBeNull());
  it('reads rising, falling and stable', () => {
    expect(trend([...flat.slice(0, 30), ...Array<number>(10).fill(64)])).toBe('rising');
    expect(trend([...flat.slice(0, 30), ...Array<number>(10).fill(57)])).toBe('falling');
    expect(trend(flat)).toBe('stable');
  });
});

describe('peakAvg', () => {
  it('ignores gaps', () => expect(peakAvg([50, null, 70, 60])).toEqual({ peak: 70, avg: 60 }));
  it('is empty without readings', () => expect(peakAvg([null])).toEqual({ peak: null, avg: null }));
});
