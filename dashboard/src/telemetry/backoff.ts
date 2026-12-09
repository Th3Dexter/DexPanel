/**
 * Reconnect delay: exponential from 500 ms, capped at 10 s, with ±20 % jitter so a phone and a
 * browser tab never retry in lockstep.
 */
export function reconnectDelay(attempt: number, random: () => number = Math.random): number {
  const base = Math.min(10_000, 500 * 2 ** Math.max(0, attempt));
  const jitter = 1 + (random() * 0.4 - 0.2);
  return Math.round(base * jitter);
}
