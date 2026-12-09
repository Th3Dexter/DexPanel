/** "3d 4h", "4h 12m", "12m 5s", "5s" */
export function formatDuration(totalSeconds: number): string {
  const s = Math.max(0, Math.floor(totalSeconds));
  const d = Math.floor(s / 86_400);
  const h = Math.floor((s % 86_400) / 3_600);
  const m = Math.floor((s % 3_600) / 60);
  const sec = s % 60;
  if (d > 0) return `${d}d ${h}h`;
  if (h > 0) return `${h}h ${m}m`;
  if (m > 0) return `${m}m ${sec}s`;
  return `${sec}s`;
}

// ── metric formatting: null always renders as an explicit placeholder, never as 0 ──
const fixed = (v: number, digits: number) => v.toFixed(digits);


/** Bytes per second as KB/s, MB/s or GB/s (binary units, like Task Manager). */
export function fmtRate(bps: number | null): string | null {
  if (bps === null) return null;
  if (bps < 1024 * 1024) return `${fixed(bps / 1024, 0)} KB/s`;
  if (bps < 1024 * 1024 * 1024) return `${fixed(bps / 1024 / 1024, 1)} MB/s`;
  return `${fixed(bps / 1024 / 1024 / 1024, 2)} GB/s`;
}

/** Byte totals as MB, GB or TB. */
export function fmtBytes(bytes: number | null): string | null {
  if (bytes === null) return null;
  const gb = bytes / 1024 ** 3;
  if (gb < 1) return `${fixed(bytes / 1024 ** 2, 0)} MB`;
  if (gb < 1024) return `${fixed(gb, 1)} GB`;
  return `${fixed(gb / 1024, 2)} TB`;
}

export function fmtGBValue(gb: number | null): string | null {
  if (gb === null) return null;
  return gb >= 1024 ? `${fixed(gb / 1024, 2)} TB` : `${fixed(gb, 0)} GB`;
}

/** Process memory: "512 MB" below 1 GB, "2.4 GB" above. */
export const fmtMemMB = (mb: number) => (mb < 1024 ? `${fixed(mb, 0)} MB` : `${fixed(mb / 1024, 1)} GB`);

/**
 * Short hardware name for tight spaces: drops vendor prefixes and marketing suffixes.
 * "AMD Ryzen 9 7900X 12-Core Processor" → "Ryzen 9 7900X", "NVIDIA GeForce RTX 4070 SUPER" → "RTX 4070 SUPER".
 */
export function shortHwName(name: string | null | undefined): string | null {
  if (!name) return null;
  const s = name
    .replace(/\((?:R|TM)\)|®|™/gi, '')
    .replace(/^(?:AMD|Intel|NVIDIA|Advanced Micro Devices,? Inc\.?)\s+/i, '')
    .replace(/^(?:GeForce|Radeon(?=\s+RX))\s+/i, '')
    .replace(/\s+\d+-Core Processor$/i, '')
    .replace(/\s+(?:Processor|CPU|Graphics)$/i, '')
    .replace(/\s+CPU\s+@\s+[\d.]+\s*GHz$/i, '')
    .replace(/\s{2,}/g, ' ')
    .trim();
  return s || null;
}
