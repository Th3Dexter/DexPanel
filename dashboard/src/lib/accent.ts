/**
 * The accent colour: one of the presets or any colour the user picks. A picked colour is kept as
 * "#rrggbb" and only brightened if it would vanish on the black background.
 */
export const ACCENT_PRESETS = {
  cyan: { name: 'Sky', color: '#5ac8fa' },
  indigo: { name: 'Indigo', color: '#7d7aff' },
  purple: { name: 'Purple', color: '#bf5af2' },
  mint: { name: 'Mint', color: '#63e6e2' },
  green: { name: 'Green', color: '#30d158' },
  white: { name: 'White', color: '#ebebeb' },
} as const;

export type AccentPreset = keyof typeof ACCENT_PRESETS;
export type Accent = AccentPreset | `#${string}`;
export const ACCENT_PRESET_IDS = Object.keys(ACCENT_PRESETS) as AccentPreset[];

export function isHexColor(v: unknown): v is `#${string}` {
  return typeof v === 'string' && /^#[0-9a-fA-F]{6}$/.test(v);
}

export function isAccent(v: unknown): v is Accent {
  return isHexColor(v) || (typeof v === 'string' && Object.hasOwn(ACCENT_PRESETS, v));
}

function rgb(hex: string): [number, number, number] {
  const n = parseInt(hex.slice(1), 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}

function toHex([r, g, b]: [number, number, number]): `#${string}` {
  return `#${[r, g, b]
    .map((c) =>
      Math.round(Math.min(255, Math.max(0, c)))
        .toString(16)
        .padStart(2, '0'),
    )
    .join('')}`;
}

/** WCAG relative luminance, 0 (black) … 1 (white). */
export function luminance(hex: string): number {
  const lin = (c: number) => {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  };
  const [r, g, b] = rgb(hex).map(lin) as [number, number, number];
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

/** Hue in degrees, or null for greys. */
export function hue(hex: string): number | null {
  const [r, g, b] = rgb(hex).map((c) => c / 255) as [number, number, number];
  const max = Math.max(r, g, b);
  const min = Math.min(r, g, b);
  if (max - min < 0.08) return null;
  const d = max - min;
  const h = max === r ? ((g - b) / d) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return (h * 60 + 360) % 360;
}

/** Red, orange and yellow accents look like the warning colours. */
export function looksLikeWarning(hex: string): boolean {
  const h = hue(hex);
  return h !== null && (h < 60 || h >= 335);
}

/** The colour to draw with: dark picks are lifted towards white until they read on black. */
export function accentColor(a: Accent): string {
  const hex = isHexColor(a) ? a : (Object.hasOwn(ACCENT_PRESETS, a) ? ACCENT_PRESETS[a as AccentPreset] : ACCENT_PRESETS.cyan).color;
  let c = rgb(hex);
  for (let i = 0; i < 20 && luminance(toHex(c)) < 0.18; i++) c = c.map((v) => v + (255 - v) * 0.15) as [number, number, number];
  return toHex(c);
}

/** Text on an accent-coloured surface (selected buttons): black on light accents, white on dark. */
export function onAccent(color: string): string {
  return luminance(color) > 0.35 ? '#000000' : '#ffffff';
}
