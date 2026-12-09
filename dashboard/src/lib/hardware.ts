import type { HardwareReport, HwGame, HwSeverity } from '../telemetry/protocol';

/** Wording and colours shared by the PC page and its tiles (the DexPanel app on the PC uses the same). */

export function setupVerdict(score: number): string {
  if (score >= 90) return 'Excellent setup';
  if (score >= 75) return 'Good setup';
  if (score >= 50) return 'Needs attention';
  return 'Needs work';
}

export function scoreColor(score: number | null): string {
  if (score === null) return 'var(--color-faint)';
  if (score >= 85) return 'var(--color-ok)';
  if (score >= 60) return 'var(--color-warn)';
  return 'var(--color-crit)';
}

export const severityColor: Record<HwSeverity, string> = {
  bad: 'var(--color-crit)',
  warn: 'var(--color-warn)',
  info: 'var(--color-sky)',
  good: 'var(--color-ok)',
};

/** "2 things to fix · 1 tip", or that all is well. */
export function setupSummary(r: HardwareReport): string {
  const fix = r.findings.filter((f) => f.severity === 'bad' || f.severity === 'warn').length;
  const tips = r.findings.filter((f) => f.severity === 'info').length;
  if (fix === 0 && tips === 0) return 'Everything checked looks right';
  const parts = [fix ? `${fix} ${fix === 1 ? 'thing' : 'things'} to fix` : '', tips ? `${tips} ${tips === 1 ? 'tip' : 'tips'}` : ''];
  return parts.filter(Boolean).join(' · ');
}

const RATING = { excellent: 'Excellent', good: 'Good', ok: 'OK', poor: 'Poor' } as const;
export const ratingText = (g: HwGame): string => (g.rating ? RATING[g.rating] : 'No FPS');

export function ratingColor(g: HwGame): string {
  switch (g.rating) {
    case 'excellent':
    case 'good':
      return 'var(--color-ok)';
    case 'ok':
      return 'var(--color-warn)';
    case 'poor':
      return 'var(--color-crit)';
    default:
      return 'var(--color-faint)';
  }
}

/** What limited the game, in a few words. */
export function gameVerdict(g: HwGame): string {
  switch (g.verdict) {
    case 'gpu':
      return 'Graphics card is the limit — as it should be';
    case 'cpu':
      return 'Processor holds it back';
    case 'headroom':
      return 'Runs below what the PC can do';
    case 'mixed':
      return 'Mixed: GPU, CPU and FPS cap';
    default:
      return `Testing · ${Math.floor(g.minutes)} of ${g.testMinutes} min`;
  }
}

/** FPS against the monitor: green when it keeps up, amber when low, red when poor. */
export function fpsColor(fps: number | null, refreshHz: number | null): string {
  if (fps === null) return 'var(--color-faint)';
  const target = Math.min(144, Math.max(60, refreshHz ?? 60));
  if (fps >= target * 0.9) return 'var(--color-ok)';
  if (fps >= 50) return 'var(--color-text)';
  if (fps >= 30) return 'var(--color-warn)';
  return 'var(--color-crit)';
}

export const fmtFps = (fps: number | null) => (fps === null ? '—' : String(Math.round(fps)));

/** The most recently played game test. */
export const latestGame = (r: HardwareReport | null): HwGame | null => r?.games?.[0] ?? null;
