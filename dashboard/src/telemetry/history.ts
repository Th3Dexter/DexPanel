import type { TelemetryMessage } from './protocol';

export const SERIES = ['cpu', 'gpu', 'ram', 'cpuTemp', 'gpuTemp', 'down', 'up'] as const;
export type SeriesKey = (typeof SERIES)[number];

/** One chart-ready point. Missing readings stay null so charts show a gap, not a fake 0. */
export type HistoryPoint = { t: number } & Record<SeriesKey, number | null>;

/**
 * Bounded in-memory history (no persistence in v1). Fixed-size ring buffers of Float64Array:
 * pushing a frame allocates nothing, and memory stays constant however long the app runs.
 * NaN marks "no reading".
 */
export class HistoryBuffer {
  private readonly times: Float64Array;
  private readonly data: Record<SeriesKey, Float64Array>;
  private head = 0; // next write position
  private size = 0;
  private lastSeq = -1;
  private lastTs = -1;
  private readonly listeners = new Set<() => void>();
  private version = 0;

  constructor(readonly capacity: number) {
    this.times = new Float64Array(capacity);
    this.data = Object.fromEntries(SERIES.map((k) => [k, new Float64Array(capacity)])) as Record<SeriesKey, Float64Array>;
  }

  push(f: TelemetryMessage): void {
    if (f.seq === this.lastSeq && f.ts === this.lastTs) return; // duplicate frame
    this.lastSeq = f.seq;
    this.lastTs = f.ts;

    const i = this.head;
    this.times[i] = f.ts;
    this.set('cpu', i, f.cpu?.loadPct);
    this.set('gpu', i, f.gpu?.loadPct);
    this.set('ram', i, f.ram?.loadPct);
    this.set('cpuTemp', i, f.cpu?.tempC);
    this.set('gpuTemp', i, f.gpu?.tempC);
    this.set('down', i, f.network?.downloadBps);
    this.set('up', i, f.network?.uploadBps);

    this.head = (this.head + 1) % this.capacity;
    this.size = Math.min(this.size + 1, this.capacity);
    this.version++;
    for (const l of this.listeners) l();
  }

  clear(): void {
    this.head = 0;
    this.size = 0;
    this.version++;
    for (const l of this.listeners) l();
  }

  get length(): number {
    return this.size;
  }

  /** Changes whenever data changes; cheap snapshot for useSyncExternalStore. */
  getVersion = (): number => this.version;

  subscribe = (l: () => void): (() => void) => {
    this.listeners.add(l);
    return () => this.listeners.delete(l);
  };

  /** Oldest → newest. Allocates; call only for visible charts. */
  points(): HistoryPoint[] {
    const out: HistoryPoint[] = new Array(this.size);
    const start = (this.head - this.size + this.capacity) % this.capacity;
    for (let n = 0; n < this.size; n++) {
      const i = (start + n) % this.capacity;
      const p = { t: this.times[i]! } as HistoryPoint;
      for (const k of SERIES) {
        const v = this.data[k][i]!;
        p[k] = Number.isNaN(v) ? null : v;
      }
      out[n] = p;
    }
    return out;
  }

  /** Last `count` values of one series, oldest → newest (for sparklines). */
  tail(key: SeriesKey, count: number): (number | null)[] {
    const n = Math.min(count, this.size);
    const out: (number | null)[] = new Array(n);
    for (let j = 0; j < n; j++) {
      const i = (this.head - n + j + this.capacity) % this.capacity;
      const v = this.data[key][i]!;
      out[j] = Number.isNaN(v) ? null : v;
    }
    return out;
  }

  private set(key: SeriesKey, i: number, v: number | null | undefined): void {
    this.data[key][i] = v === null || v === undefined ? Number.NaN : v;
  }
}
