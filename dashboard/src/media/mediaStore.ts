import { useEffect, useState, useSyncExternalStore } from 'react';
import { getClient, onClientCreated } from '../telemetry/connection';
import { loadToken } from '../telemetry/pairing';
import {
  deckPressMessage,
  endProcessMessage,
  notificationMessage,
  type EndProcessResultMessage,
  type HungMessage,
  mediaCommand,
  subscribeMessage,
  volumeCommand,
  type AudioMessage,
  type DeckMessage,
  type DevicesMessage,
  type NotificationsMessage,
  type CalendarMessage,
  type MediaAction,
  type MediaMessage,
  type MediaServerMessage,
} from '../telemetry/protocol';

/** Columns in each level meter (time slices; newest on the right). */
export const LEVEL_COLUMNS = 20;
/** Rows (dots) in each level meter. */
export const LEVEL_ROWS = 8;
/** Dynamic range shown by a meter, below its own recent maximum. */
const RANGE_DB = 15;
/** Below this the meter is dark (silence, not "quiet music"). */
const SILENCE = 0.001;
/** The reference never drops below this, so near-silence isn't blown up to full scale. */
const MIN_REFERENCE = 0.02;
/** Per sample (~12/s): the reference halves in about 10 s after the music gets quieter. */
const REFERENCE_DECAY = 0.9945;

/**
 * Peak → lit dots, relative to the meter's recent loudest peak (like a visualiser, not a
 * calibrated meter). Loud mastered music would otherwise sit at full scale all the time, and a
 * quiet master output would barely move; this way every meter shows the rhythm.
 */
export function peakToDots(peak: number, reference: number, rows = LEVEL_ROWS): number {
  if (!(peak > SILENCE)) return 0;
  const db = 20 * Math.log10(Math.min(peak, reference) / Math.max(reference, MIN_REFERENCE));
  return Math.round(Math.max(0, Math.min(1, 1 + db / RANGE_DB)) * rows);
}

/** Playback position now, extrapolated from the last report while playing. */
export function currentPositionMs(m: MediaMessage | null, receivedAt: number, now: number): number | null {
  if (!m || m.positionMs === null) return null;
  const pos = m.positionMs + (m.status === 'playing' ? Math.max(0, now - receivedAt) : 0);
  return m.durationMs === null ? pos : Math.min(pos, m.durationMs);
}

export function formatTime(ms: number | null): string {
  if (ms === null || !Number.isFinite(ms)) return '–:––';
  const s = Math.max(0, Math.floor(ms / 1000));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const ss = String(s % 60).padStart(2, '0');
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${ss}` : `${m}:${ss}`;
}

export interface MediaState {
  /** null until the agent said whether DexPanel Companion is connected. */
  helper: boolean | null;
  media: MediaMessage | null;
  /** Local time the media frame arrived (for position extrapolation, independent of PC clock). */
  mediaAt: number;
  audio: AudioMessage | null;
  deck: DeckMessage | null;
  devices: DevicesMessage | null;
  notifications: NotificationsMessage | null;
  calendar: CalendarMessage | null;
  /** Apps that don't respond right now. */
  hung: HungMessage | null;
  /** The last answer to "end this app", for a short toast. */
  endResult: (EndProcessResultMessage & { at: number }) | null;
}

/** Ring buffers of recent peaks per meter ("master" + app ids), each with a decaying reference. */
export class LevelHistory {
  private readonly data = new Map<string, Float32Array>();
  private readonly refs = new Map<string, number>();
  private head = 0;

  constructor(readonly columns = LEVEL_COLUMNS) {}

  push(master: number, apps: Record<string, number>): void {
    this.head = (this.head + 1) % this.columns;
    const write = (key: string, v: number) => {
      let buf = this.data.get(key);
      if (!buf) this.data.set(key, (buf = new Float32Array(this.columns)));
      buf[this.head] = v;
      this.refs.set(key, Math.max(v, (this.refs.get(key) ?? 0) * REFERENCE_DECAY, MIN_REFERENCE));
    };
    write('master', master);
    for (const [k, v] of Object.entries(apps)) write(k, v);
    for (const [k, buf] of this.data) if (k !== 'master' && !(k in apps)) buf[this.head] = 0;
  }

  /** Oldest → newest. */
  read(key: string, out: Float32Array): Float32Array {
    const buf = this.data.get(key);
    for (let i = 0; i < this.columns; i++) out[i] = buf ? buf[(this.head + 1 + i) % this.columns]! : 0;
    return out;
  }

  /** The newest level relative to the recent peak, 0…1. */
  latest(key: string): number {
    const v = this.data.get(key)?.[this.head] ?? 0;
    return Math.min(1, v / this.reference(key));
  }

  /** The meter's recent loudest peak (what fills all dots). */
  reference(key: string): number {
    return this.refs.get(key) ?? MIN_REFERENCE;
  }

  clear(): void {
    this.data.clear();
    this.refs.clear();
  }
}

class MediaStore {
  private state: MediaState = {
    helper: null,
    media: null,
    mediaAt: 0,
    audio: null,
    deck: null,
    devices: null,
    notifications: null,
    calendar: null,
    hung: null,
    endResult: null,
  };
  private readonly listeners = new Set<() => void>();
  private readonly levelListeners = new Set<() => void>();
  private levelsWanted = 0;
  readonly levels = new LevelHistory();

  constructor() {
    // Listen from the very first frame: the agent sends media state right after connecting.
    onClientCreated((c) => c.onMedia((m) => this.receive(m)));
  }

  private receive(m: MediaServerMessage | { type: 'connected' }): void {
    switch (m.type) {
      case 'connected':
        // New session: the agent forgot our subscription.
        if (this.levelsWanted > 0) getClient().send(subscribeMessage(true));
        return;
      case 'helper':
        this.set(
          m.connected
            ? { helper: true }
            : { helper: false, media: null, audio: null, deck: null, devices: null, notifications: null, calendar: null, hung: null },
        );
        if (!m.connected) this.levels.clear();
        return;
      case 'media':
        this.set({ helper: true, media: m, mediaAt: Date.now() });
        return;
      case 'audio':
        this.set({ helper: true, audio: m });
        return;
      case 'deck':
        this.set({ helper: true, deck: m });
        return;
      case 'devices':
        this.set({ helper: true, devices: m });
        return;
      case 'notifications':
        this.set({ helper: true, notifications: m });
        return;
      case 'calendar':
        this.set({ helper: true, calendar: m });
        return;
      case 'hung':
        this.set({ helper: true, hung: m });
        return;
      case 'endProcessResult':
        this.set({ endResult: { ...m, at: Date.now() } });
        return;
      case 'levels':
        this.levels.push(m.master, m.apps);
        for (const l of this.levelListeners) l();
        return;
    }
  }

  private set(patch: Partial<MediaState>): void {
    this.state = { ...this.state, ...patch };
    for (const l of this.listeners) l();
  }

  subscribe = (l: () => void): (() => void) => {
    this.listeners.add(l);
    return () => this.listeners.delete(l);
  };

  getSnapshot = (): MediaState => this.state;

  onLevels(l: () => void): () => void {
    this.levelListeners.add(l);
    return () => this.levelListeners.delete(l);
  }

  /** Reference-counted: live levels flow while any visible Media page wants them. */
  wantLevels(on: boolean): void {
    const before = this.levelsWanted > 0;
    this.levelsWanted = Math.max(0, this.levelsWanted + (on ? 1 : -1));
    const after = this.levelsWanted > 0;
    if (before !== after) getClient().send(subscribeMessage(after));
  }

  command(a: MediaAction): void {
    getClient().send(mediaCommand(a));
    // Optimistic feedback so the button reacts instantly; the next frame confirms.
    const m = this.state.media;
    if (!m) return;
    const now = Date.now();
    if (a.action === 'playPause') {
      const pos = currentPositionMs(m, this.state.mediaAt, now);
      this.set({ media: { ...m, status: m.status === 'playing' ? 'paused' : 'playing', positionMs: pos }, mediaAt: now });
    } else if (a.action === 'seek') {
      this.set({ media: { ...m, positionMs: a.positionMs }, mediaAt: now });
    } else if (a.action === 'shuffle') {
      this.set({ media: { ...m, shuffle: a.shuffle } });
    } else if (a.action === 'repeat') {
      this.set({ media: { ...m, repeat: a.repeat } });
    }
  }

  pressDeck(id: string): void {
    getClient().send(deckPressMessage(id));
    // Toggles (microphone) flip at once; the PC's next frame confirms the real state.
    const d = this.state.deck;
    if (d?.buttons.some((b) => b.id === id && b.active !== null))
      this.set({ deck: { ...d, buttons: d.buttons.map((b) => (b.id === id && b.active !== null ? { ...b, active: !b.active } : b)) } });
  }

  /** Removes a notification at once; the PC confirms with the new list. */
  dismissNotification(id: string): void {
    getClient().send(notificationMessage(id));
    const n = this.state.notifications;
    if (n) this.set({ notifications: { ...n, items: n.items.filter((i) => i.id !== id) } });
  }

  clearNotifications(): void {
    getClient().send(notificationMessage(null));
    const n = this.state.notifications;
    if (n) this.set({ notifications: { ...n, items: [] } });
  }

  endProcess(name: string): void {
    getClient().send(endProcessMessage(name));
  }

  clearEndResult(): void {
    if (this.state.endResult) this.set({ endResult: null });
  }

  setVolume(target: string, volume: number): void {
    getClient().send(volumeCommand(target, { volume: Math.round(Math.max(0, Math.min(100, volume))) }));
  }

  setMuted(target: string, muted: boolean): void {
    getClient().send(volumeCommand(target, { muted }));
    const a = this.state.audio;
    if (!a) return;
    if (target === 'master' && a.master) this.set({ audio: { ...a, master: { ...a.master, muted } } });
    else this.set({ audio: { ...a, apps: a.apps.map((x) => (x.id === target ? { ...x, muted } : x)) } });
  }
}

export const mediaStore = new MediaStore();

export function useMediaState(): MediaState {
  return useSyncExternalStore(mediaStore.subscribe, mediaStore.getSnapshot);
}

/** Live levels while `active` (the Media page is the one on screen). */
export function useLevelsSubscription(active: boolean): void {
  useEffect(() => {
    if (!active) return;
    mediaStore.wantLevels(true);
    return () => mediaStore.wantLevels(false);
  }, [active]);
}

// ── cover art and app icons (need the pairing token, so fetched, not <img src>) ──

const imageCache = new Map<string, Promise<string | null>>();

function fetchImage(path: string): Promise<string | null> {
  let p = imageCache.get(path);
  if (!p) {
    const token = loadToken(localStorage);
    p = fetch(path, { headers: token ? { Authorization: `Bearer ${token}` } : {} })
      .then(async (r) => (r.ok ? toDataUrl(await r.blob()) : null))
      .catch(() => null);
    // Failed lookups (art not stored yet) may be retried later.
    void p.then((url) => {
      if (url === null) imageCache.delete(path);
    });
    imageCache.set(path, p);
    if (imageCache.size > 80) imageCache.delete(imageCache.keys().next().value!);
  }
  return p;
}

/** data: URL (allowed by the page's CSP everywhere; blob: URLs are not reliable in installed web apps). */
function toDataUrl(blob: Blob): Promise<string | null> {
  return new Promise((resolve) => {
    const reader = new FileReader();
    reader.onload = () => resolve(typeof reader.result === 'string' ? reader.result : null);
    reader.onerror = () => resolve(null);
    reader.readAsDataURL(blob);
  });
}

/** data: URL for an authenticated image path, or null while loading / unavailable. */
export function useAuthedImage(path: string | null): string | null {
  const [url, setUrl] = useState<{ path: string; url: string | null } | null>(null);
  useEffect(() => {
    if (!path) return;
    let alive = true;
    let tries = 0;
    const load = () =>
      void fetchImage(path).then((u) => {
        if (!alive) return;
        if (u === null && tries++ < 3)
          setTimeout(load, 700); // art can arrive just after the title
        else setUrl({ path, url: u });
      });
    load();
    return () => {
      alive = false;
    };
  }, [path]);
  return path && url?.path === path ? url.url : null;
}
