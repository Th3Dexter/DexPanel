// Dashboard configuration.
//
// Three layers, later wins:
//   1. built-in defaults (below)
//   2. dashboard.json next to the agent's agent.json (served by GET /api/dashboard-config)
//   3. changes made on the phone in Settings (stored on the phone)
// Every layer is validated key by key: an unknown key or a bad value is ignored, never fatal.

import { isAccent, type Accent } from '../lib/accent';
import { sanitizeLayout, type LayoutItem } from '../lib/overviewLayout';

export type { Accent };

/** A page of tiles the user made. */
export interface CustomPage {
  /** "c" + up to 8 letters/digits; never reused for another page. */
  id: string;
  name: string;
  layout: LayoutItem[];
}

export const MAX_CUSTOM_PAGES = 8;
export const MAX_PAGE_NAME = 24;
const CUSTOM_ID = /^c[a-z0-9]{1,8}$/;

export function sanitizeCustomPages(input: unknown): CustomPage[] | undefined {
  if (!Array.isArray(input)) return undefined;
  const out: CustomPage[] = [];
  for (const raw of input) {
    if (typeof raw !== 'object' || raw === null) continue;
    const { id, name, layout } = raw as Record<string, unknown>;
    if (typeof id !== 'string' || !CUSTOM_ID.test(id) || out.some((p) => p.id === id)) continue;
    const clean = typeof name === 'string' ? name.trim().slice(0, MAX_PAGE_NAME) : '';
    out.push({ id, name: clean || 'My page', layout: sanitizeLayout(layout) ?? [] });
    if (out.length === MAX_CUSTOM_PAGES) break;
  }
  return out;
}

/** Every page id in swipe order: the saved order first (known ids only), then the rest in default order. */
export function orderedPageIds(cfg: Pick<DashboardConfig, 'pageOrder' | 'customPages'>): string[] {
  const known = ['overview', ...SCENE_IDS, ...cfg.customPages.map((p) => p.id)];
  const ordered = cfg.pageOrder.filter((id, i, a) => known.includes(id) && a.indexOf(id) === i);
  return [...ordered, ...known.filter((id) => !ordered.includes(id))];
}
export type UiSize = 'small' | 'auto' | 'large';
/** Animated background behind the tiles: Background 1 (flowing contour lines), Background 2 (soft glow), or none. */
export type Backdrop = 'off' | 'lines' | 'aurora';
export type SceneId = 'performance' | 'media' | 'deck' | 'calendar' | 'devices' | 'system' | 'pc';
/** Page shown when the app opens: the one last used, or a fixed one. */
export type StartScene = 'last' | 'overview' | SceneId;
export const SCENE_IDS: readonly SceneId[] = ['performance', 'media', 'deck', 'calendar', 'devices', 'system', 'pc'];

export interface DashboardConfig {
  /** Colour of normal-state rings, bars and graph lines. Warnings stay amber/red. */
  accent: Accent;
  /** How often the UI redraws while active, ms (telemetry may arrive faster). */
  refreshMs: number;
  /** History graph length, minutes. */
  historyMinutes: number;
  /** Numbers, rings and bars glide to new values instead of jumping. */
  animateValues: boolean;
  scenes: Record<SceneId, boolean>;
  startScene: StartScene;
  /** Animated background: soft colour glow, flowing lines, or none. */
  backdrop: Backdrop;
  /** The background follows the PC: livelier under load, warmer when hot, pulsing with music. */
  backdropReactive: boolean;
  /** How large the app is drawn on this screen (it scales to the screen; this nudges it). */
  uiSize: UiSize;
  /** Your own pages of tiles (Settings → Pages → Add page; hold the page to edit its tiles). */
  customPages: CustomPage[];
  /** Swipe order of all pages by id (built-in and custom); missing ones follow in the default order. */
  pageOrder: string[];
  oled: {
    /** Seconds without touch before dimming. 0 = never. */
    dimAfterSec: number;
    /** How dark dim mode is, 0–100 (% of light removed; 100 = black). */
    dimLevel: number;
    pixelShift: boolean;
    /** Minutes between pixel-shift steps. */
    pixelShiftMinutes: number;
    reducedMotion: boolean;
    /** UI redraw interval while dimmed, ms. */
    idleRefreshMs: number;
    /** Ask iOS to keep the display on (Screen Wake Lock; needs HTTPS). */
    keepScreenOn: boolean;
  };
}

export const DEFAULT_CONFIG: DashboardConfig = {
  accent: 'cyan',
  refreshMs: 1000,
  historyMinutes: 5,
  animateValues: true,
  scenes: { performance: true, media: true, deck: true, calendar: true, devices: true, system: true, pc: true },
  startScene: 'last',
  uiSize: 'auto',
  backdrop: 'lines',
  backdropReactive: true,
  customPages: [],
  pageOrder: [],
  oled: {
    dimAfterSec: 60,
    dimLevel: 60,
    pixelShift: true,
    pixelShiftMinutes: 2,
    reducedMotion: true,
    idleRefreshMs: 5000,
    keepScreenOn: true,
  },
};

type Obj = Record<string, unknown>;
const isObj = (x: unknown): x is Obj => typeof x === 'object' && x !== null && !Array.isArray(x);

function num(v: unknown, min: number, max: number): number | undefined {
  return typeof v === 'number' && Number.isFinite(v) && v >= min && v <= max ? v : undefined;
}
function bool(v: unknown): boolean | undefined {
  return typeof v === 'boolean' ? v : undefined;
}
function oneOf<T extends string>(v: unknown, options: readonly T[]): T | undefined {
  return typeof v === 'string' && (options as readonly string[]).includes(v) ? (v as T) : undefined;
}

/** A sparse, validated subset of DashboardConfig. */
export type ConfigPatch = {
  accent?: Accent;
  refreshMs?: number;
  historyMinutes?: number;
  animateValues?: boolean;
  scenes?: Partial<Record<SceneId, boolean>>;
  startScene?: StartScene;
  uiSize?: UiSize;
  backdrop?: Backdrop;
  backdropReactive?: boolean;
  customPages?: CustomPage[];
  pageOrder?: string[];
  oled?: Partial<DashboardConfig['oled']>;
};

/** Keeps only known keys with valid values. Never throws. */
export function sanitize(input: unknown): ConfigPatch {
  if (!isObj(input)) return {};
  const out: ConfigPatch = {};
  const set = <K extends keyof ConfigPatch>(k: K, v: ConfigPatch[K] | undefined) => {
    if (v !== undefined) out[k] = v;
  };

  set(
    'accent',
    isAccent(input.accent) ? (input.accent.startsWith('#') ? (input.accent.toLowerCase() as Accent) : input.accent) : undefined,
  );
  set('refreshMs', num(input.refreshMs, 500, 10_000));
  set('historyMinutes', num(input.historyMinutes, 1, 60));
  set('animateValues', bool(input.animateValues));
  set('startScene', oneOf(input.startScene, ['last', 'overview', ...SCENE_IDS] as const));
  set('customPages', sanitizeCustomPages(input.customPages));
  if (Array.isArray(input.pageOrder))
    out.pageOrder = input.pageOrder.filter((x): x is string => typeof x === 'string' && x.length <= 16).slice(0, 32);
  set('uiSize', oneOf(input.uiSize, ['small', 'auto', 'large'] as const));
  set('backdrop', oneOf(input.backdrop, ['off', 'aurora', 'lines'] as const));
  set('backdropReactive', bool(input.backdropReactive));

  if (isObj(input.scenes)) {
    const s: Partial<Record<SceneId, boolean>> = {};
    for (const k of SCENE_IDS) {
      const v = bool(input.scenes[k]);
      if (v !== undefined) s[k] = v;
    }
    if (Object.keys(s).length) out.scenes = s;
  }

  if (isObj(input.oled)) {
    const i = input.oled;
    const o: Partial<DashboardConfig['oled']> = {};
    const put = <K extends keyof DashboardConfig['oled']>(k: K, v: DashboardConfig['oled'][K] | undefined) => {
      if (v !== undefined) o[k] = v;
    };
    put('dimAfterSec', num(i.dimAfterSec, 0, 3600));
    put('dimLevel', num(i.dimLevel, 0, 100));
    put('pixelShift', bool(i.pixelShift));
    put('pixelShiftMinutes', num(i.pixelShiftMinutes, 1, 60));
    put('reducedMotion', bool(i.reducedMotion));
    put('idleRefreshMs', num(i.idleRefreshMs, 1000, 60_000));
    put('keepScreenOn', bool(i.keepScreenOn));
    if (Object.keys(o).length) out.oled = o;
  }
  return out;
}

export function merge(base: DashboardConfig, patch: ConfigPatch): DashboardConfig {
  return {
    ...base,
    ...(patch.accent !== undefined && { accent: patch.accent }),
    ...(patch.refreshMs !== undefined && { refreshMs: patch.refreshMs }),
    ...(patch.historyMinutes !== undefined && { historyMinutes: patch.historyMinutes }),
    ...(patch.animateValues !== undefined && { animateValues: patch.animateValues }),
    ...(patch.startScene !== undefined && { startScene: patch.startScene }),
    ...(patch.customPages !== undefined && { customPages: patch.customPages }),
    ...(patch.pageOrder !== undefined && { pageOrder: patch.pageOrder }),
    ...(patch.uiSize !== undefined && { uiSize: patch.uiSize }),
    ...(patch.backdrop !== undefined && { backdrop: patch.backdrop }),
    ...(patch.backdropReactive !== undefined && { backdropReactive: patch.backdropReactive }),
    scenes: { ...base.scenes, ...patch.scenes },
    oled: { ...base.oled, ...patch.oled },
  };
}

/** The phone's own overrides, merged over (defaults + agent file). */
export function resolve(serverJson: unknown, localJson: unknown): DashboardConfig {
  return merge(merge(DEFAULT_CONFIG, sanitize(serverJson)), sanitize(localJson));
}

/** Deep-merges a change into the stored local overrides. */
export function addOverride(local: ConfigPatch, change: ConfigPatch): ConfigPatch {
  return {
    ...local,
    ...change,
    ...((local.scenes || change.scenes) && { scenes: { ...local.scenes, ...change.scenes } }),
    ...((local.oled || change.oled) && { oled: { ...local.oled, ...change.oled } }),
  };
}

// ── store ──

const LOCAL_KEY = 'dexpanel.config';

class ConfigStore {
  private server: unknown = null;
  private local: ConfigPatch;
  private value: DashboardConfig;
  private readonly listeners = new Set<() => void>();

  constructor() {
    this.local = sanitize(readLocal());
    this.value = resolve(null, this.local);
  }

  get = (): DashboardConfig => this.value;

  subscribe = (l: () => void): (() => void) => {
    this.listeners.add(l);
    return () => this.listeners.delete(l);
  };

  /** Agent-provided defaults (dashboard.json). */
  setServer(json: unknown): void {
    this.server = json;
    this.recompute();
  }

  update(change: ConfigPatch): void {
    this.local = sanitize(addOverride(this.local, change));
    writeLocal(this.local);
    this.recompute();
  }

  /** Forget the phone's changes (back to agent file + defaults). */
  resetLocal(): void {
    this.local = {};
    writeLocal(this.local);
    this.recompute();
  }

  private recompute(): void {
    this.value = resolve(this.server, this.local);
    for (const l of this.listeners) l();
  }
}

function readLocal(): unknown {
  try {
    const raw = localStorage.getItem(LOCAL_KEY);
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}
function writeLocal(v: ConfigPatch): void {
  try {
    localStorage.setItem(LOCAL_KEY, JSON.stringify(v));
  } catch {
    /* storage unavailable: settings last until reload */
  }
}

let store: ConfigStore | null = null;
export function configStore(): ConfigStore {
  store ??= new ConfigStore();
  return store;
}
