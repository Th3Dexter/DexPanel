import { useCallback, useRef, useSyncExternalStore } from 'react';
import { TelemetryClient, browserEnvironment, defaultSocketUrl, type ConnectionState } from './client';
import { HistoryBuffer } from './history';
import type { TelemetryMessage } from './protocol';
import { clearToken, consumePairingFromLocation, getOrCreateClientId, loadToken, saveToken } from './pairing';

import { configStore } from '../config/dashboardConfig';

/** App-wide singletons: exactly one client, one socket, one history. */
let client: TelemetryClient | null = null;
const historyPoints = (minutes: number) => Math.round(minutes * 60); // 1 point per second
export let history = new HistoryBuffer(historyPoints(configStore().get().historyMinutes));

// ── UI refresh throttle ──
// Telemetry keeps flowing (history stays complete), but widgets redraw at most every
// `uiIntervalMs`: 1 s normally, slower while the OLED manager has dimmed the screen.
let uiIntervalMs = configStore().get().refreshMs;
let lastUiEmit = 0;
let uiTimer: ReturnType<typeof setTimeout> | null = null;
const uiListeners = new Set<() => void>();

function emitUi(): void {
  lastUiEmit = Date.now();
  for (const l of uiListeners) l();
}

function scheduleUi(): void {
  const wait = uiIntervalMs - (Date.now() - lastUiEmit);
  if (wait <= 20) {
    if (uiTimer) clearTimeout(uiTimer);
    uiTimer = null;
    emitUi();
  } else if (!uiTimer) {
    uiTimer = setTimeout(() => {
      uiTimer = null;
      emitUi();
    }, wait);
  }
}

const subscribeUi = (l: () => void): (() => void) => {
  uiListeners.add(l);
  return () => uiListeners.delete(l);
};

/** Called by the OLED manager (dim mode) and Settings. */
export function setUiInterval(ms: number): void {
  if (ms === uiIntervalMs) return;
  uiIntervalMs = ms;
  scheduleUi();
}

// History length follows the setting (a new length starts a fresh buffer).
configStore().subscribe(() => {
  const points = historyPoints(configStore().get().historyMinutes);
  if (points !== history.capacity) history = new HistoryBuffer(points);
});

// Modules that must see every message from the first frame on (e.g. the media store) register
// here; they are attached the moment the client is created, before it connects.
const clientInits: ((c: TelemetryClient) => void)[] = [];
export function onClientCreated(init: (c: TelemetryClient) => void): void {
  if (client) init(client);
  else clientInits.push(init);
}

export function getClient(): TelemetryClient {
  if (!client) {
    consumePairingFromLocation(localStorage);
    const c = new TelemetryClient({
      url: defaultSocketUrl(),
      clientId: getOrCreateClientId(localStorage),
      getToken: () => loadToken(localStorage),
      env: browserEnvironment,
    });
    client = c;
    for (const init of clientInits.splice(0)) init(c);
    c.subscribeTelemetry(() => {
      const t = c.getTelemetry();
      if (t) history.push(t);
      scheduleUi();
    });
    // Agent-side dashboard defaults (dashboard.json), fetched after each successful connect.
    let fetchedFor: string | null = null;
    c.subscribe(() => {
      const st = c.getSnapshot();
      if (st.status === 'connected' && st.hello && st.hello.sessionId !== fetchedFor) {
        fetchedFor = st.hello.sessionId;
        void loadServerConfig();
      }
    });
    c.start();

    // Opening a pairing link while the app is already loaded only changes the hash.
    window.addEventListener('hashchange', () => {
      if (consumePairingFromLocation(localStorage)) c.reconnectNow();
    });
  }
  return client;
}

export function useConnection(): ConnectionState {
  const c = getClient();
  return useSyncExternalStore(c.subscribe, c.getSnapshot);
}

async function loadServerConfig(): Promise<void> {
  const token = loadToken(localStorage);
  if (!token) return;
  try {
    const r = await fetch('/api/dashboard-config', { headers: { Authorization: `Bearer ${token}` }, cache: 'no-store' });
    if (r.status === 204) return configStore().setServer(null); // no dashboard.json: built-in defaults
    if (r.ok) configStore().setServer(await r.json());
  } catch {
    /* offline or invalid JSON: keep current settings */
  }
}

/** Latest telemetry frame (null until the first one arrives). Redraws at the UI refresh rate. */
/**
 * Subscribes to a slice of telemetry. The component re-renders only when the selected value
 * changes (by `isEqual`), so a widget showing a rounded temperature doesn't redraw every second.
 */
export function useTelemetrySelector<T>(
  selector: (t: TelemetryMessage | null) => T,
  isEqual: (a: T, b: T) => boolean = Object.is,
): T {
  const c = getClient();
  const cache = useRef<{ has: boolean; value: T }>({ has: false, value: undefined as T });
  const getSnapshot = useCallback(() => {
    const next = selector(c.getTelemetry());
    if (cache.current.has && isEqual(cache.current.value, next)) return cache.current.value;
    cache.current = { has: true, value: next };
    return next;
  }, [c, selector, isEqual]);
  return useSyncExternalStore(subscribeUi, getSnapshot);
}

/** Shallow equality for flat objects and arrays of primitives. */
export function shallowEqual<T>(a: T, b: T): boolean {
  if (Object.is(a, b)) return true;
  if (typeof a !== 'object' || typeof b !== 'object' || a === null || b === null) return false;
  const ka = Object.keys(a);
  const kb = Object.keys(b);
  if (ka.length !== kb.length) return false;
  for (const k of ka) {
    if (!Object.is((a as Record<string, unknown>)[k], (b as Record<string, unknown>)[k])) return false;
  }
  return true;
}

/** Re-renders when history changes, only while `active` (hidden scenes don't redraw charts). */
export function useHistoryVersion(active: boolean): number {
  const subscribe = useCallback((l: () => void) => (active ? subscribeUi(l) : () => {}), [active]);
  return useSyncExternalStore(subscribe, () => history.getVersion() * 1000 + (history.capacity % 1000));
}

/** Stores a manually entered token and reconnects. Throws on malformed tokens. */
export function pairWithToken(token: string): void {
  saveToken(localStorage, token.trim());
  getClient().reconnectNow();
}

export function unpair(): void {
  clearToken(localStorage);
  history.clear();
  getClient().reconnectNow();
}

export function retryNow(): void {
  getClient().reconnectNow();
}
