// Pure OLED-protection logic (no React, no DOM) so it can be unit-tested.

export type OledState = 'active' | 'dim';

export interface OledTiming {
  dimAfterSec: number; // 0 = never
}

/** Which state the screen should be in after `idleMs` without a touch. */
export function stateFor(idleMs: number, t: OledTiming): OledState {
  const s = idleMs / 1000;
  if (t.dimAfterSec > 0 && s >= t.dimAfterSec) return 'dim';
  return 'active';
}

/** Milliseconds until the next state change, or null if none is scheduled. */
export function msUntilNextChange(idleMs: number, t: OledTiming): number | null {
  if (t.dimAfterSec <= 0) return null;
  const ms = t.dimAfterSec * 1000 - idleMs;
  return ms > 0 ? ms : null;
}

/**
 * Pixel-shift orbit: small offsets (max 2 px) visited in turn, so static edges, text and
 * borders never sit on exactly the same pixels for long. Starts and returns to (0, 0).
 */
export const SHIFT_ORBIT: readonly (readonly [number, number])[] = [
  [0, 0], [1, 0], [2, 1], [1, 2], [0, 1], [-1, 2], [-2, 1], [-1, 0],
  [-2, -1], [-1, -2], [0, -1], [1, -2], [2, -1],
];

export function shiftAt(nowMs: number, stepMinutes: number): readonly [number, number] {
  const step = Math.floor(nowMs / (Math.max(1, stepMinutes) * 60_000));
  return SHIFT_ORBIT[step % SHIFT_ORBIT.length]!;
}
