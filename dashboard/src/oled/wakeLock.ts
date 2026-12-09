/**
 * Screen Wake Lock: asks iOS to keep the display on while DexPanel is visible.
 * Only works in a secure context (the agent's https:// address) — on plain http:// it reports
 * "unsupported" and the iOS Auto-Lock setting decides (see docs/IOS-DISPLAY-SETTINGS.md).
 */
export type WakeLockStatus = 'active' | 'released' | 'unsupported' | 'denied';

interface WakeLockSentinelLike {
  released: boolean;
  release(): Promise<void>;
  addEventListener(type: 'release', l: () => void): void;
}

export function wakeLockSupported(): boolean {
  return typeof navigator !== 'undefined' && 'wakeLock' in navigator && window.isSecureContext;
}

export class WakeLockController {
  private sentinel: WakeLockSentinelLike | null = null;
  private wanted = false;
  private status: WakeLockStatus = wakeLockSupported() ? 'released' : 'unsupported';
  private readonly listeners = new Set<() => void>();

  constructor() {
    // iOS drops the lock whenever the page is hidden; take it again when we come back.
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible' && this.wanted) void this.acquire();
    });
  }

  getStatus = (): WakeLockStatus => this.status;
  subscribe = (l: () => void): (() => void) => {
    this.listeners.add(l);
    return () => this.listeners.delete(l);
  };

  async setWanted(wanted: boolean): Promise<void> {
    this.wanted = wanted;
    if (wanted) await this.acquire();
    else await this.release();
  }

  private async acquire(): Promise<void> {
    if (!wakeLockSupported()) return this.set('unsupported');
    if (this.sentinel && !this.sentinel.released) return;
    try {
      const nav = navigator as Navigator & { wakeLock: { request(type: 'screen'): Promise<WakeLockSentinelLike> } };
      this.sentinel = await nav.wakeLock.request('screen');
      this.sentinel.addEventListener('release', () => this.set('released'));
      this.set('active');
    } catch {
      this.set('denied');
    }
  }

  private async release(): Promise<void> {
    const s = this.sentinel;
    this.sentinel = null;
    if (s && !s.released) await s.release().catch(() => {});
    if (this.status !== 'unsupported') this.set('released');
  }

  private set(s: WakeLockStatus): void {
    if (s === this.status) return;
    this.status = s;
    for (const l of this.listeners) l();
  }
}

let controller: WakeLockController | null = null;
export function wakeLock(): WakeLockController {
  controller ??= new WakeLockController();
  return controller;
}
