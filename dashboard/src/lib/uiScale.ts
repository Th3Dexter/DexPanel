import { useSyncExternalStore } from 'react';
import type { UiSize } from '../config/dashboardConfig';

/**
 * The whole app is designed for an iPhone 12 (844 × 390 CSS px in landscape, 390 wide in
 * portrait) and scaled to the screen it runs on: bigger phones, tablets and monitors get the
 * same layout, larger, instead of empty space; smaller phones get it a little smaller instead of
 * cramped. Landscape keeps at least the design's width and height (so nothing gets squeezed);
 * extra height on squarer screens (tablets) goes to the tiles. `size` is the user's preference
 * (Settings → Look → Size).
 */
export const BASE_LANDSCAPE = { w: 844, h: 390 };
export const BASE_PORTRAIT_W = 390;
export const MIN_SCALE = 0.78;
export const MAX_SCALE = 2.2;

const SIZE_FACTOR: Record<UiSize, number> = { small: 0.9, auto: 1, large: 1.12 };

export function computeScale(width: number, height: number, size: UiSize = 'auto'): number {
  if (!(width > 0 && height > 0)) return 1;
  const base = width >= height ? Math.min(width / BASE_LANDSCAPE.w, height / BASE_LANDSCAPE.h) : width / BASE_PORTRAIT_W;
  const s = base * SIZE_FACTOR[size];
  // Round so text stays crisp and tiny resizes (the iOS toolbar) don't re-layout everything.
  return Math.round(Math.min(MAX_SCALE, Math.max(MIN_SCALE, s)) * 50) / 50;
}

// The current scale, for code that turns screen pixels into layout pixels (dragging).
let current = 1;
const listeners = new Set<() => void>();

export function setUiScale(s: number): void {
  if (s === current) return;
  current = s;
  listeners.forEach((l) => l());
}

export const uiScale = () => current;

export function useUiScale(): number {
  return useSyncExternalStore(
    (l) => {
      listeners.add(l);
      return () => listeners.delete(l);
    },
    () => current,
  );
}

/** Overlays (dialogs, banners) are portalled here so they scale with the app. */
export const portalRoot = (): HTMLElement => document.getElementById('scale-root') ?? document.body;
