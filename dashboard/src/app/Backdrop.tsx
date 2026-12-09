import { useEffect, useRef } from 'react';
import type { Backdrop as BackdropKind } from '../config/dashboardConfig';
import { mediaStore, useMediaState } from '../media/mediaStore';
import { isDimmed } from '../oled/dimState';
import { getClient } from '../telemetry/connection';
import { cpuTempLimit, gpuTempLimits } from '../lib/tempLimits';
import { createNoise3 } from '../lib/noise';

/**
 * The animated background behind the tiles. Two looks:
 *  - "aurora": soft light in the accent colour rising from the bottom edge and glancing in from the
 *    top corners, breathing slowly (like a monitor's backlight);
 *  - "lines": contour lines of a slowly shifting landscape (a topographic map): they flow and
 *    sway, and little rings form and fade as hills rise and sink.
 * When reactive it follows the PC: it moves faster and glows stronger under load, warms towards
 * amber/red as CPU or GPU near their temperature limit, and pulses gently with music.
 * Drawn on one canvas at a low frame rate; it rests while the screen is dimmed or the app is
 * hidden, and stands still for "reduce motion" in iOS.
 */
export function Backdrop({ kind, reactive, color }: { kind: BackdropKind; reactive: boolean; color: string }) {
  const ref = useRef<HTMLCanvasElement>(null);
  const colorRef = useRef(color);
  colorRef.current = color;

  // Music: live levels flow only while something plays and the background may pulse with it.
  const { helper, media } = useMediaState();
  const playing = reactive && kind !== 'off' && helper && media?.status === 'playing';
  useEffect(() => {
    if (!playing) return;
    mediaStore.wantLevels(true);
    return () => mediaStore.wantLevels(false);
  }, [playing]);

  useEffect(() => {
    const canvas = ref.current;
    if (kind === 'off' || !canvas) return;
    const ctx = canvas.getContext('2d', { alpha: false });
    if (!ctx) return;

    const still = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false;
    // The glow is soft anyway: drawn at 1/4 size and scaled up (cheap, and the blur is free).
    const res = kind === 'aurora' ? 1 / 4 : Math.min(window.devicePixelRatio || 1, 2);
    const fps = kind === 'aurora' ? 20 : 24;
    const size = () => {
      canvas.width = Math.max(1, Math.round(window.innerWidth * res));
      canvas.height = Math.max(1, Math.round(window.innerHeight * res));
    };
    size();
    window.addEventListener('resize', size);

    const s = { t: Math.random() * 100, load: 0.2, heat: 0, beat: 0 };
    let last = 0;
    let raf = 0;
    const frame = (now: number) => {
      raf = requestAnimationFrame(frame);
      if (now - last < 1000 / fps - 2) return;
      const dt = last === 0 ? 1 / fps : Math.min(0.2, (now - last) / 1000);
      last = now;
      if (isDimmed() || document.hidden) return;

      const input = reactive ? readInputs() : { load: 0.2, heat: 0, beat: 0 };
      s.load += (input.load - s.load) * Math.min(1, dt * 0.8); // eases over a couple of seconds
      s.heat += (input.heat - s.heat) * Math.min(1, dt * 0.4);
      s.beat = input.beat > s.beat ? s.beat + (input.beat - s.beat) * Math.min(1, dt * 14) : s.beat * Math.exp(-dt * 4);
      s.t += dt * (0.35 + s.load * 1.3);

      if (kind === 'aurora') drawAurora(ctx, canvas.width, canvas.height, s, colorRef.current);
      else drawContours(ctx, canvas.width, canvas.height, s, colorRef.current, res);
      if (still) cancelAnimationFrame(raf); // one frame, then hold
    };
    raf = requestAnimationFrame(frame);
    return () => {
      cancelAnimationFrame(raf);
      window.removeEventListener('resize', size);
    };
  }, [kind, reactive]);

  if (kind === 'off') return null;
  return <canvas ref={ref} aria-hidden className="pointer-events-none fixed inset-0 size-full" />;
}

/** Load 0…1 (the busier of CPU and GPU), heat 0…1 (how near either is to its limit), beat 0…1 (music). */
function readInputs(): { load: number; heat: number; beat: number } {
  const t = getClient().getTelemetry();
  const load = Math.max(t?.cpu?.loadPct ?? 0, t?.gpu?.loadPct ?? 0) / 100;
  const near = (temp: number | null | undefined, max: number | undefined) => (temp && max ? temp / max : 0);
  const ratio = Math.max(
    near(t?.cpu?.tempC, cpuTempLimit(t?.cpu?.name).maxC),
    near(t?.gpu?.tempC, gpuTempLimits(t?.gpu?.name).core?.maxC ?? 90),
  );
  const heat = Math.min(1, Math.max(0, (ratio - 0.72) / 0.23)); // warms from ~72 % of the limit, full at ~95 %
  const m = mediaStore.getSnapshot();
  const playing = m.helper && m.media?.status === 'playing';
  const beat = playing ? mediaStore.levels.latest('master') : 0;
  return { load: Math.min(1, Math.max(0, load)), heat, beat };
}

type Rgb = [number, number, number];

function parse(color: string): Rgb {
  const m = /^#([0-9a-f]{6})$/i.exec(color.trim());
  if (!m) return [90, 200, 250];
  const n = parseInt(m[1]!, 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}

const mix = (a: Rgb, b: Rgb, t: number): Rgb => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
const rgba = (c: Rgb, a: number) => `rgba(${c[0] | 0},${c[1] | 0},${c[2] | 0},${a})`;
const AMBER: Rgb = [255, 159, 10];
const RED: Rgb = [255, 69, 58];

interface State {
  t: number;
  load: number;
  heat: number;
  beat: number;
}

/**
 * Light from the edges: a wide glow rising from the bottom, wandering slowly left and right, and a
 * fainter one glancing in from a top corner. Breathes slowly; stronger under load, warmer when hot.
 */
function drawAurora(ctx: CanvasRenderingContext2D, w: number, h: number, s: State, accent: string) {
  ctx.globalCompositeOperation = 'source-over';
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.fillStyle = '#000';
  ctx.fillRect(0, 0, w, h);
  ctx.globalCompositeOperation = 'lighter';

  const base = parse(accent);
  const warm = s.heat < 0.5 ? mix(base, AMBER, s.heat * 2) : mix(AMBER, RED, (s.heat - 0.5) * 2);
  const main = s.heat > 0.02 ? mix(base, warm, Math.min(1, s.heat * 1.4)) : base;
  const breathe = 0.82 + 0.18 * Math.sin(s.t * 0.45);
  const strength = (0.3 + s.load * 0.18 + s.beat * 0.18) * breathe;

  const glow = (cx: number, cy: number, rx: number, ry: number, c: Rgb, a: number) => {
    // An ellipse: a radial gradient in a squashed space.
    ctx.setTransform(1, 0, 0, ry / rx, 0, cy - (cy * ry) / rx);
    const g = ctx.createRadialGradient(cx, cy, 0, cx, cy, rx);
    g.addColorStop(0, rgba(c, a));
    g.addColorStop(0.35, rgba(c, a * 0.55));
    g.addColorStop(0.7, rgba(c, a * 0.15));
    g.addColorStop(1, rgba(c, 0));
    ctx.fillStyle = g;
    ctx.fillRect(cx - rx, cy - rx, rx * 2, rx * 2);
    ctx.setTransform(1, 0, 0, 1, 0, 0);
  };

  // Bottom light, drifting along the edge.
  glow(w * (0.5 + 0.22 * Math.sin(s.t * 0.11)), h * 1.04, w * 0.7, h * (0.55 + s.beat * 0.08), main, strength);
  // A second, cooler wash, out of step with the first.
  glow(w * (0.5 - 0.3 * Math.sin(s.t * 0.07 + 1.3)), h * 1.1, w * 0.55, h * 0.42, mix(main, [255, 255, 255], 0.2), strength * 0.55);
  // Faint light from a top corner, moving between the corners over minutes.
  const side = 0.5 + 0.5 * Math.sin(s.t * 0.035);
  glow(w * (0.05 + 0.9 * side), -h * 0.12, w * 0.45, h * 0.5, mix(main, [0, 0, 0], 0.25), strength * 0.45);
}

// The contour landscape: two octaves of noise plus a gentle slope, so most lines run diagonally
// (as on the reference) and the noise bends them and pinches off rings.
const noise = createNoise3(7);
const NOISE_SCALE = 0.0032; // per CSS pixel: hills a few hundred pixels across
const LEVEL = 0.105; // height between two contour lines

function height(x: number, y: number, t: number): number {
  return (
    noise(x * NOISE_SCALE, y * NOISE_SCALE, t * 0.045) * 0.95 +
    noise(x * NOISE_SCALE * 2.3 + 40, y * NOISE_SCALE * 2.3, t * 0.07) * 0.28 +
    (x * 0.55 + y * 0.85) * 0.0012 +
    t * 0.018 // the slope drifts, so the lines flow across the screen
  );
}

/** Contour lines of the landscape (marching squares); brighter with load, rippling with music. */
function drawContours(ctx: CanvasRenderingContext2D, w: number, h: number, s: State, accent: string, res: number) {
  ctx.globalCompositeOperation = 'source-over';
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.fillStyle = '#000';
  ctx.fillRect(0, 0, w, h);

  const cell = 7 * res; // device pixels per grid cell (7 CSS px)
  const cols = Math.ceil(w / cell) + 1;
  const rows = Math.ceil(h / cell) + 1;
  const t = s.t;
  const wobble = s.beat * 0.04;
  const field = new Float32Array(cols * rows);
  for (let j = 0; j < rows; j++)
    for (let i = 0; i < cols; i++) {
      const x = (i * cell) / res;
      const y = (j * cell) / res;
      field[j * cols + i] = (height(x, y, t) + wobble * Math.sin(x * 0.03 + t * 3)) / LEVEL;
    }

  const tint = mix([255, 255, 255], parse(accent), 0.12);
  const hot = s.heat < 0.5 ? mix(tint, AMBER, s.heat * 1.2) : mix(AMBER, RED, (s.heat - 0.5) * 2);
  ctx.strokeStyle = rgba(s.heat > 0.02 ? hot : tint, Math.min(0.5, 0.2 + s.load * 0.1 + s.beat * 0.16));
  ctx.lineWidth = 1.4 * res;
  ctx.lineCap = 'round';
  ctx.beginPath();

  const px: number[] = [0, 0, 0, 0];
  const py: number[] = [0, 0, 0, 0];
  for (let j = 0; j < rows - 1; j++)
    for (let i = 0; i < cols - 1; i++) {
      const a = field[j * cols + i]!; // top-left
      const b = field[j * cols + i + 1]!; // top-right
      const c = field[(j + 1) * cols + i + 1]!; // bottom-right
      const d = field[(j + 1) * cols + i]!; // bottom-left
      const lo = Math.ceil(Math.min(a, b, c, d));
      const hi = Math.floor(Math.max(a, b, c, d));
      const x0 = i * cell;
      const y0 = j * cell;
      for (let level = lo; level <= hi; level++) {
        // Where the level crosses each edge: top, right, bottom, left.
        let n = 0;
        const edge = (v1: number, v2: number, ex1: number, ey1: number, ex2: number, ey2: number) => {
          if (v1 > level !== v2 > level) {
            const f = (level - v1) / (v2 - v1);
            px[n] = x0 + (ex1 + (ex2 - ex1) * f) * cell;
            py[n] = y0 + (ey1 + (ey2 - ey1) * f) * cell;
            n++;
          }
        };
        edge(a, b, 0, 0, 1, 0);
        edge(b, c, 1, 0, 1, 1);
        edge(c, d, 1, 1, 0, 1);
        edge(d, a, 0, 1, 0, 0);
        if (n === 2) {
          ctx.moveTo(px[0]!, py[0]!);
          ctx.lineTo(px[1]!, py[1]!);
        } else if (n === 4) {
          // Saddle: the centre decides which corners belong together.
          const centre = (a + b + c + d) / 4 > level;
          const [p, q, r2, u] = centre === a > level ? [0, 1, 2, 3] : [3, 0, 1, 2];
          ctx.moveTo(px[p]!, py[p]!);
          ctx.lineTo(px[q]!, py[q]!);
          ctx.moveTo(px[r2]!, py[r2]!);
          ctx.lineTo(px[u]!, py[u]!);
        }
      }
    }
  ctx.stroke();
}
