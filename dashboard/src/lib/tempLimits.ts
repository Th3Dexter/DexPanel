/**
 * Temperature limits of the actual CPU and GPU, from their model names. Every chip has its own
 * maximum operating temperature (where it starts to slow itself down to stay safe): a Ryzen 7 7800X3D
 * at 89 °C, a Ryzen 9 9950X at 95 °C, an Intel Core Ultra at 105 °C. Running close to it under full
 * load is normal by design, so colours are judged against the chip's own limit instead of one
 * number for all.
 *
 * Sources: the manufacturers' spec pages ("Max. Operating Temperature (Tjmax)" at AMD, "Max
 * Operating Temperature" at Intel, "Maximum GPU Temperature" at NVIDIA). `exact` is false where
 * the value is the family's usual limit rather than this model's published one.
 */
export interface TempLimit {
  /** Maximum operating temperature, °C. */
  maxC: number;
  exact: boolean;
}

export interface GpuTempLimits {
  /** Core (edge) temperature limit; null when the maker publishes none. */
  core: TempLimit | null;
  /** Hot spot / junction limit; null when the maker publishes none. */
  hotspot: TempLimit | null;
}

const exact = (maxC: number): TempLimit => ({ maxC, exact: true });
const typical = (maxC: number): TempLimit => ({ maxC, exact: false });

/** AMD desktop models whose limit differs from their family's. */
const AMD_MODELS: Record<string, number> = {
  '7950X3D': 89,
  '7900X3D': 89,
  '7800X3D': 89,
  '7600X3D': 89,
  '5800X3D': 90,
  '5700X3D': 90,
  '5600X3D': 90,
  '5600X': 95,
};

export function cpuTempLimit(name: string | null | undefined): TempLimit {
  const n = (name ?? '').toUpperCase();

  if (n.includes('RYZEN') || n.includes('THREADRIPPER')) {
    if (n.includes('THREADRIPPER')) return typical(95);
    const m = /\b(\d{4})([A-Z0-9]*)\b/.exec(n.replace(/RYZEN \d+ (PRO )?/, ''));
    if (!m) return typical(95);
    const [, digits, suffix] = m as unknown as [string, string, string];
    const model = digits + suffix;
    if (AMD_MODELS[model] !== undefined) return exact(AMD_MODELS[model]!);
    // Laptop chips (H, HS, HX, U suffixes) are allowed to run hotter.
    if (/^(H|HS|HX|U)/.test(suffix)) return typical(100);
    switch (digits[0]) {
      case '9':
        return exact(95); // Ryzen 9000, X3D included
      case '8':
        return typical(95);
      case '7':
        return exact(suffix.includes('X3D') ? 89 : 95);
      case '5':
        return typical(90); // 105 W parts 90 °C; some 65 W parts allow 95 °C
      default:
        return typical(95);
    }
  }

  if (n.includes('INTEL') || n.includes('CORE')) {
    if (n.includes('ULTRA')) return exact(105); // Core Ultra (Arrow Lake): 105 °C
    return typical(100); // Core i3/i5/i7/i9: 100 °C
  }

  return typical(95);
}

/** NVIDIA's published maximum GPU temperatures where they differ from the generation's. */
const NVIDIA_MODELS: [RegExp, number][] = [
  [/RTX 5090/, 90],
  [/RTX 5080/, 88],
  [/RTX 5070 TI/, 88],
  [/RTX 5070/, 85],
  [/RTX 5060 TI/, 87],
  [/RTX 5060/, 89],
  [/RTX 3090 TI/, 92],
];

export function gpuTempLimits(name: string | null | undefined): GpuTempLimits {
  const n = (name ?? '').toUpperCase();
  if (n.includes('NVIDIA') || n.includes('GEFORCE') || n.includes('RTX') || n.includes('GTX')) {
    for (const [re, max] of NVIDIA_MODELS) if (re.test(n)) return { core: exact(max), hotspot: null };
    if (/RTX 40\d0/.test(n)) return { core: exact(90), hotspot: null };
    if (/RTX 30\d0/.test(n)) return { core: exact(93), hotspot: null };
    if (/RTX 50\d0/.test(n)) return { core: typical(88), hotspot: null };
    return { core: typical(90), hotspot: null };
  }
  if (n.includes('RADEON') || n.includes('AMD')) {
    // AMD rates the junction (hot spot) at 110 °C; the core (edge) reads lower.
    return { core: typical(100), hotspot: exact(110) };
  }
  if (n.includes('ARC') || n.includes('INTEL')) return { core: typical(100), hotspot: null };
  return { core: typical(90), hotspot: null };
}
