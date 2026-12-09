import { reconnectDelay } from './backoff';
import { authMessage, parseServerMessage, pongMessage, type HelloMessage, type MediaServerMessage, type TelemetryMessage } from './protocol';

export type ConnectionStatus =
  | 'unpaired' // no token stored yet
  | 'connecting' // first attempt in progress
  | 'connected' // authenticated, hello received
  | 'reconnecting' // waiting for / performing a retry
  | 'offline' // device reports no network; waiting for it to return
  | 'unauthorized' // token rejected; needs re-pairing (no automatic retries)
  | 'replaced'; // another window of this device took over the session

export interface ConnectionState {
  status: ConnectionStatus;
  hello: HelloMessage | null;
  connectedAt: number | null;
  lastMessageAt: number | null;
  attempt: number;
  nextRetryAt: number | null;
  lastError: string | null;
}

/** Minimal WebSocket surface the client uses (lets tests inject a fake). */
export interface SocketLike {
  readonly readyState: number;
  onopen: ((ev: unknown) => void) | null;
  onmessage: ((ev: { data: unknown }) => void) | null;
  onclose: ((ev: { code: number; reason: string }) => void) | null;
  onerror: ((ev: unknown) => void) | null;
  send(data: string): void;
  close(code?: number, reason?: string): void;
}

export interface Environment {
  createSocket(url: string): SocketLike;
  isOnline(): boolean;
  /** Subscribe to 'online' / 'visible' events; returns an unsubscribe function. */
  onResume(listener: () => void): () => void;
  now(): number;
}

export interface ClientOptions {
  url: string;
  clientId: string;
  getToken: () => string | null;
  env: Environment;
}

const AUTH_TIMEOUT_MS = 10_000;
const DEFAULT_HEARTBEAT_S = 10;
const WATCHDOG_TICK_MS = 1_000;
const CLOSING = 2;

const INITIAL: ConnectionState = {
  status: 'connecting',
  hello: null,
  connectedAt: null,
  lastMessageAt: null,
  attempt: 0,
  nextRetryAt: null,
  lastError: null,
};

/**
 * Owns the single WebSocket to the agent: authentication, heartbeat replies, staleness watchdog
 * and reconnection (backoff + immediate retry when the app returns to foreground or the network
 * comes back). Exposes an immutable state snapshot for useSyncExternalStore.
 */
export class TelemetryClient {
  private state: ConnectionState = INITIAL;
  private readonly listeners = new Set<() => void>();
  private telemetry: TelemetryMessage | null = null;
  private readonly telemetryListeners = new Set<() => void>();
  private readonly mediaListeners = new Set<(m: MediaServerMessage | { type: 'connected' }) => void>();
  private socket: SocketLike | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | null = null;
  private watchdog: ReturnType<typeof setInterval> | null = null;
  private openedAt = 0;
  private unsubscribeResume: (() => void) | null = null;
  private running = false;

  constructor(private readonly opts: ClientOptions) {}

  // ── store interface ──
  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  getSnapshot = (): ConnectionState => this.state;

  /** Telemetry has its own subscription so 1 Hz frames never re-render connection UI. */
  subscribeTelemetry = (listener: () => void): (() => void) => {
    this.telemetryListeners.add(listener);
    return () => this.telemetryListeners.delete(listener);
  };

  getTelemetry = (): TelemetryMessage | null => this.telemetry;

  /** Media/audio/levels/helper frames, plus a 'connected' event after every (re)connect. */
  onMedia(listener: (m: MediaServerMessage | { type: 'connected' }) => void): () => void {
    this.mediaListeners.add(listener);
    return () => this.mediaListeners.delete(listener);
  }

  /** Sends a pre-serialized command while connected; returns false otherwise. */
  send(data: string): boolean {
    const ws = this.socket;
    if (!ws || ws.readyState !== 1 || this.state.status !== 'connected') return false;
    ws.send(data);
    return true;
  }

  // ── lifecycle ──
  start(): void {
    if (this.running) return;
    this.running = true;
    this.unsubscribeResume = this.opts.env.onResume(() => this.handleResume());
    this.watchdog = setInterval(() => this.checkStale(), WATCHDOG_TICK_MS);
    this.connect();
  }

  stop(): void {
    this.running = false;
    this.unsubscribeResume?.();
    this.unsubscribeResume = null;
    if (this.watchdog) clearInterval(this.watchdog);
    this.watchdog = null;
    this.clearRetry();
    this.dropSocket(1000, 'client stopped');
  }

  /** Call after a new token was stored (pairing). Resets an 'unauthorized' state. */
  reconnectNow(): void {
    this.clearRetry();
    this.dropSocket(1000, 'manual reconnect');
    this.set({ attempt: 0, lastError: null, status: 'connecting' });
    this.connect();
  }

  // ── internals ──
  private connect(): void {
    if (!this.running) return;
    if (this.socket) return; // exactly one socket at a time — no duplicates

    if (!this.opts.getToken()) {
      this.set({ status: 'unpaired', hello: null, nextRetryAt: null });
      return;
    }
    if (!this.opts.env.isOnline()) {
      this.set({ status: 'offline', nextRetryAt: null });
      return;
    }

    let ws: SocketLike;
    try {
      ws = this.opts.env.createSocket(this.opts.url);
    } catch (err) {
      this.set({ lastError: err instanceof Error ? err.message : 'Could not open connection.' });
      this.scheduleReconnect();
      return;
    }

    this.socket = ws;
    this.openedAt = this.opts.env.now();
    this.set({ status: this.state.attempt === 0 ? 'connecting' : 'reconnecting', nextRetryAt: null });

    ws.onopen = () => {
      const token = this.opts.getToken();
      if (!token) {
        this.dropSocket(1000, 'no token');
        this.set({ status: 'unpaired' });
        return;
      }
      ws.send(authMessage(token, this.opts.clientId));
    };

    ws.onmessage = (ev) => {
      if (ws !== this.socket) return;
      const msg = parseServerMessage(ev.data);
      if (!msg) return; // ignore malformed frames rather than trusting them
      const now = this.opts.env.now();

      switch (msg.type) {
        case 'hello':
          this.set({ status: 'connected', hello: msg, connectedAt: now, lastMessageAt: now, attempt: 0, lastError: null });
          for (const l of this.mediaListeners) l({ type: 'connected' });
          break;
        case 'ping':
          this.state = { ...this.state, lastMessageAt: now }; // no re-render for heartbeats
          ws.send(pongMessage(msg.ts));
          break;
        case 'telemetry':
          this.state = { ...this.state, lastMessageAt: now };
          if (this.telemetry && msg.seq <= this.telemetry.seq && msg.ts <= this.telemetry.ts) break; // stale/duplicate
          this.telemetry = msg;
          for (const l of this.telemetryListeners) l();
          break;
        case 'media':
        case 'audio':
        case 'levels':
        case 'helper':
        case 'deck':
        case 'devices':
        case 'notifications':
        case 'calendar':
        case 'hung':
        case 'endProcessResult':
        case 'hwReport':
          this.state = { ...this.state, lastMessageAt: now };
          for (const l of this.mediaListeners) l(msg);
          break;
        case 'error':
          if (msg.code === 'auth_failed' || msg.code === 'auth_required' || msg.code === 'rate_limited') {
            this.set({ status: 'unauthorized', lastError: msg.message });
          } else if (msg.code === 'replaced') {
            this.set({ status: 'replaced', lastError: msg.message });
          } else {
            this.set({ lastError: msg.message });
          }
          break;
      }
    };

    ws.onerror = () => {
      /* onclose always follows; handled there */
    };

    ws.onclose = (ev) => {
      if (ws !== this.socket) return;
      this.socket = null;
      const terminal = this.state.status === 'unauthorized' || this.state.status === 'replaced';
      if (terminal || !this.running) return;
      if (!this.state.lastError && ev.code !== 1000) this.set({ lastError: `Connection closed (${ev.code}).` });
      this.scheduleReconnect();
    };
  }

  private scheduleReconnect(): void {
    if (!this.running || this.retryTimer) return;
    if (!this.opts.env.isOnline()) {
      this.set({ status: 'offline', nextRetryAt: null });
      return; // resumes on the 'online' event
    }
    const delay = reconnectDelay(this.state.attempt);
    this.set({ status: 'reconnecting', attempt: this.state.attempt + 1, nextRetryAt: this.opts.env.now() + delay });
    this.retryTimer = setTimeout(() => {
      this.retryTimer = null;
      this.connect();
    }, delay);
  }

  /** App returned to foreground or network came back: don't wait for the backoff timer. */
  private handleResume(): void {
    if (!this.running) return;
    const s = this.state.status;
    if (s === 'unauthorized' || s === 'replaced' || s === 'unpaired') return;
    if (s === 'connected') {
      this.checkStale();
      return;
    }
    if (this.socket) return; // attempt already in flight
    this.clearRetry();
    this.connect();
  }

  /** Detects silently dead sockets (common after iOS suspends the page or Wi-Fi drops). */
  private checkStale(): void {
    if (!this.socket || this.socket.readyState >= CLOSING) return;
    const now = this.opts.env.now();

    if (this.state.status !== 'connected') {
      if (now - this.openedAt > AUTH_TIMEOUT_MS) this.failSocket('Agent did not respond.');
      return;
    }

    const heartbeatMs = (this.state.hello?.heartbeatIntervalSeconds ?? DEFAULT_HEARTBEAT_S) * 1000;
    const last = this.state.lastMessageAt ?? now;
    if (now - last > heartbeatMs * 2.5) this.failSocket('Connection lost (no heartbeat).');
  }

  private failSocket(reason: string): void {
    this.dropSocket(4000, 'stale');
    this.set({ lastError: reason });
    this.scheduleReconnect();
  }

  private dropSocket(code: number, reason: string): void {
    const ws = this.socket;
    this.socket = null; // detach first so its onclose is ignored
    if (!ws) return;
    ws.onopen = ws.onmessage = ws.onclose = ws.onerror = null;
    try {
      ws.close(code, reason);
    } catch {
      /* already closed */
    }
  }

  private clearRetry(): void {
    if (this.retryTimer) clearTimeout(this.retryTimer);
    this.retryTimer = null;
  }

  private set(patch: Partial<ConnectionState>): void {
    const next = { ...this.state, ...patch };
    if (next.status !== 'connected' && patch.status) next.connectedAt = null;
    this.state = next;
    for (const l of this.listeners) l();
  }
}

/** Browser implementation of the client environment. */
export const browserEnvironment: Environment = {
  createSocket: (url) => new WebSocket(url) as unknown as SocketLike,
  isOnline: () => navigator.onLine,
  onResume: (listener) => {
    const onVisible = () => {
      if (document.visibilityState === 'visible') listener();
    };
    window.addEventListener('online', listener);
    window.addEventListener('pageshow', listener);
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      window.removeEventListener('online', listener);
      window.removeEventListener('pageshow', listener);
      document.removeEventListener('visibilitychange', onVisible);
    };
  },
  now: () => Date.now(),
};

/** ws(s)://<same host>/ws — the agent serves the dashboard, so the socket is always same-origin. */
export const defaultSocketUrl = () =>
  `${window.location.protocol === 'https:' ? 'wss' : 'ws'}://${window.location.host}/ws`;
