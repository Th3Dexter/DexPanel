/**
 * Colour carries meaning only. Neutral (white) unless a value needs attention.
 * Temperatures are judged against the chip's own limit (see tempLimits.ts): amber within 10 °C
 * of it, red right at it, where the chip starts slowing itself down.
 */
import { cpuTempLimit, gpuTempLimits } from './tempLimits';

export type Level = 'normal' | 'warn' | 'crit';

const level = (v: number | null, warn: number, crit: number): Level =>
  v === null ? 'normal' : v >= crit ? 'crit' : v >= warn ? 'warn' : 'normal';

export const loadLevel = (pct: number | null) => level(pct, 85, 95);

export const cpuTempLevel = (c: number | null, cpuName?: string | null) => {
  const max = cpuTempLimit(cpuName).maxC;
  return level(c, max - 10, max - 2);
};

export const gpuTempLevel = (c: number | null, gpuName?: string | null) => {
  const max = gpuTempLimits(gpuName).core?.maxC ?? 90;
  return level(c, max - 10, max - 4);
};

export const gpuHotspotLevel = (c: number | null, gpuName?: string | null) => {
  const max = gpuTempLimits(gpuName).hotspot?.maxC;
  return max === undefined ? level(c, 95, 105) : level(c, max - 10, max - 4);
};

export const diskFullLevel = (pct: number | null) => level(pct, 85, 95);

export const levelText: Record<Level, string> = { normal: 'text-text', warn: 'text-warn', crit: 'text-crit' };
export const levelBg: Record<Level, string> = { normal: 'bg-accent/80', warn: 'bg-warn', crit: 'bg-crit' };
const levelRank: Record<Level, number> = { normal: 0, warn: 1, crit: 2 };
/** The more severe of two levels. */
export const worstLevel = (a: Level, b: Level): Level => (levelRank[a] >= levelRank[b] ? a : b);
