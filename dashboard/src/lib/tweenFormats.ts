import { fmtMemMB, fmtRate } from './format';

// Stable (module-level) formatters for animated numbers: they receive in-between values.
export const f1 = (n: number) => n.toFixed(1);
export const fTemp = (n: number) => `${Math.round(n)} °C`;
export const fPct = (n: number) => `${Math.round(n)} %`;
export const fPct1 = (n: number) => `${n.toFixed(1)} %`;
export const fRate = (n: number) => fmtRate(Math.max(0, n)) ?? '';
export const fMem = (n: number) => fmtMemMB(Math.max(0, n));
