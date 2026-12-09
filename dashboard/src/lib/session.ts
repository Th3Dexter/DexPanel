import { useSyncExternalStore } from 'react';
import { onClientCreated } from '../telemetry/connection';

/** Highest readings since the app opened, or since the user last reset them (Overview → Session). */
export interface SessionPeaks {
  since: number;
  cpuTemp: number | null;
  gpuTemp: number | null;
  cpuLoad: number | null;
  ramPct: number | null;
}

const empty = (): SessionPeaks => ({ since: Date.now(), cpuTemp: null, gpuTemp: null, cpuLoad: null, ramPct: null });
let state = empty();
const listeners = new Set<() => void>();
const emit = () => listeners.forEach((l) => l());
const max = (a: number | null, b: number | null | undefined) => (b == null ? a : a === null ? b : Math.max(a, b));

onClientCreated((c) =>
  c.subscribeTelemetry(() => {
    const t = c.getTelemetry();
    if (!t) return;
    const next: SessionPeaks = {
      since: state.since,
      cpuTemp: max(state.cpuTemp, t.cpu?.tempC),
      gpuTemp: max(state.gpuTemp, t.gpu?.tempC),
      cpuLoad: max(state.cpuLoad, t.cpu?.loadPct),
      ramPct: max(state.ramPct, t.ram?.loadPct),
    };
    if (
      next.cpuTemp !== state.cpuTemp ||
      next.gpuTemp !== state.gpuTemp ||
      next.cpuLoad !== state.cpuLoad ||
      next.ramPct !== state.ramPct
    ) {
      state = next;
      emit();
    }
  }),
);

export function resetSession(): void {
  state = empty();
  emit();
}

export function useSession(): SessionPeaks {
  return useSyncExternalStore(
    (l) => {
      listeners.add(l);
      return () => listeners.delete(l);
    },
    () => state,
  );
}
