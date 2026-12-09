import { useEffect, useSyncExternalStore } from 'react';
import { getClient, onClientCreated } from '../telemetry/connection';
import { hwRequestMessage, type HardwareReport } from '../telemetry/protocol';

/** How often the summary is asked for while something shows it (a running game test moves on each minute). */
const REFRESH_MS = 60_000;

/**
 * The PC's hardware summary and game tests. Asked for only while a page or tile shows it, then
 * once a minute; the agent builds it on request (nothing is streamed).
 */
class HardwareStore {
  private report: HardwareReport | null = null;
  private readonly listeners = new Set<() => void>();
  private watchers = 0;
  private timer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    onClientCreated((c) =>
      c.onMedia((m) => {
        if (m.type === 'hwReport') {
          this.report = m;
          for (const l of this.listeners) l();
        } else if (m.type === 'connected' && this.watchers > 0) this.request();
      }),
    );
  }

  /** Ask now; optionally turn game testing on/off or test a game again first. */
  request(opts: { gameTesting?: boolean; retest?: string } = {}): void {
    getClient().send(hwRequestMessage(opts));
  }

  /** Something shows the summary: keep it fresh until the returned function is called. */
  watch(): () => void {
    if (++this.watchers === 1) {
      this.request();
      this.timer = setInterval(() => this.request(), REFRESH_MS);
    }
    return () => {
      if (--this.watchers === 0 && this.timer !== null) {
        clearInterval(this.timer);
        this.timer = null;
      }
    };
  }

  subscribe = (l: () => void): (() => void) => {
    this.listeners.add(l);
    return () => this.listeners.delete(l);
  };

  getSnapshot = (): HardwareReport | null => this.report;
}

export const hardwareStore = new HardwareStore();

/** The summary, kept fresh while <paramref name="active"/>. Null until the agent has answered. */
export function useHardware(active = true): HardwareReport | null {
  useEffect(() => (active ? hardwareStore.watch() : undefined), [active]);
  return useSyncExternalStore(hardwareStore.subscribe, hardwareStore.getSnapshot);
}
