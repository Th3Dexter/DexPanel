/**
 * The Overview's "health" score: how much room the CPU and GPU have before their own temperature
 * limit (see tempLimits.ts), with a small deduction when memory is nearly full. 100 = plenty of
 * room; it falls as the hotter chip nears its limit.
 */
import { cpuTempLimit, gpuTempLimits } from './tempLimits';

export interface HealthInput {
  cpuTemp: number | null;
  cpuName: string | null;
  gpuTemp: number | null;
  gpuHotspot: number | null;
  gpuName: string | null;
  ramPct: number | null;
}

export type HealthTone = 'ok' | 'warn' | 'crit';

export interface Health {
  /** 0–100, or null with no temperatures at all. */
  score: number | null;
  label: string;
  tone: HealthTone;
  /** Degrees left before the closest limit. */
  headroomC: number | null;
  /** Which chip is closest to its limit. */
  limitedBy: 'CPU' | 'GPU' | null;
}

/** Full marks from this much room upward. */
const COMFORT_C = 25;

export function chipHeadroom(i: HealthInput): { cpu: number | null; gpu: number | null } {
  const cpu = i.cpuTemp === null ? null : cpuTempLimit(i.cpuName).maxC - i.cpuTemp;
  const g = gpuTempLimits(i.gpuName);
  const core = i.gpuTemp === null || !g.core ? null : g.core.maxC - i.gpuTemp;
  const hot = i.gpuHotspot === null || !g.hotspot ? null : g.hotspot.maxC - i.gpuHotspot;
  const gpu = core === null ? hot : hot === null ? core : Math.min(core, hot);
  return { cpu, gpu };
}

export function health(i: HealthInput): Health {
  const { cpu, gpu } = chipHeadroom(i);
  if (cpu === null && gpu === null) return { score: null, label: 'No temperatures', tone: 'ok', headroomC: null, limitedBy: null };
  const limitedBy = gpu === null || (cpu !== null && cpu <= gpu) ? 'CPU' : 'GPU';
  const headroom = Math.round(limitedBy === 'CPU' ? cpu! : gpu!);
  let score = 30 + (70 * Math.min(COMFORT_C, Math.max(0, headroom))) / COMFORT_C;
  if (i.ramPct !== null && i.ramPct > 90) score -= (i.ramPct - 90) * 1.5;
  score = Math.round(Math.max(0, Math.min(100, score)));
  const [label, tone]: [string, HealthTone] =
    score >= 85 ? ['Excellent', 'ok'] : score >= 70 ? ['Good', 'ok'] : score >= 50 ? ['Warm', 'warn'] : ['Hot', 'crit'];
  return { score, label, tone, headroomC: headroom, limitedBy };
}

export type Trend = 'rising' | 'falling' | 'stable';

/** Last ~10 s against the 30 s before that (1 point per second); ±2 °C counts as a change. */
export function trend(values: readonly (number | null)[]): Trend | null {
  const nums = (a: readonly (number | null)[]) => a.filter((v): v is number => v !== null);
  const avg = (a: number[]) => a.reduce((s, v) => s + v, 0) / a.length;
  const recent = nums(values.slice(-10));
  const before = nums(values.slice(-40, -10));
  if (recent.length < 3 || before.length < 5) return null;
  const d = avg(recent) - avg(before);
  return d >= 2 ? 'rising' : d <= -2 ? 'falling' : 'stable';
}

/** Highest and average of the readings, ignoring gaps. */
export function peakAvg(values: readonly (number | null)[]): { peak: number | null; avg: number | null } {
  let peak = -Infinity;
  let sum = 0;
  let n = 0;
  for (const v of values) {
    if (v === null) continue;
    peak = Math.max(peak, v);
    sum += v;
    n++;
  }
  return n === 0 ? { peak: null, avg: null } : { peak, avg: sum / n };
}
