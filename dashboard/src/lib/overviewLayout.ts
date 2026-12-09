/**
 * Tile pages (Overview and your own) use a fixed, invisible grid of 4 × 2 slots in landscape.
 * A tile covers one slot (1×1, "S"), two stacked (1×2, "T", tall), two side by side (2×1, "W",
 * wide) or four (2×2, "L", large). Every widget appears at most once per page and lists the sizes
 * it can be drawn at.
 */
export const COLS = 4;
export const ROWS = 2;

export type TileSize = 'S' | 'T' | 'W' | 'L';
export const SIZE_SLOTS: Record<TileSize, { w: number; h: number }> = {
  S: { w: 1, h: 1 },
  T: { w: 1, h: 2 },
  W: { w: 2, h: 1 },
  L: { w: 2, h: 2 },
};
/** In slots, width × height: "1×1", "1×2" … */
export const SIZE_LABEL: Record<TileSize, string> = { S: '1×1', T: '1×2', W: '2×1', L: '2×2' };

export const WIDGETS = {
  health: { title: 'Health', sizes: ['S', 'T', 'W', 'L'] },
  cpu: { title: 'CPU', sizes: ['S', 'T', 'W', 'L'] },
  gpu: { title: 'GPU', sizes: ['S', 'T', 'W', 'L'] },
  cooling: { title: 'Cooling', sizes: ['S', 'W'] },
  memory: { title: 'Memory', sizes: ['S', 'W'] },
  session: { title: 'Session peaks', sizes: ['S', 'W'] },
  network: { title: 'Network & ping', sizes: ['S', 'W'] },
  disks: { title: 'Disks', sizes: ['S', 'T', 'W'] },
  media: { title: 'Now playing', sizes: ['S', 'W'] },
  setup: { title: 'PC setup', sizes: ['S', 'T', 'W'] },
  games: { title: 'Game test', sizes: ['S', 'T', 'W'] },
} as const satisfies Record<string, { title: string; sizes: readonly TileSize[] }>;

export type WidgetId = keyof typeof WIDGETS;
export const WIDGET_IDS = Object.keys(WIDGETS) as WidgetId[];

export interface LayoutItem {
  id: WidgetId;
  x: number;
  y: number;
  size: TileSize;
}

export const DEFAULT_LAYOUT: LayoutItem[] = [
  { id: 'health', x: 0, y: 0, size: 'T' },
  { id: 'cpu', x: 1, y: 0, size: 'T' },
  { id: 'gpu', x: 2, y: 0, size: 'T' },
  { id: 'cooling', x: 3, y: 0, size: 'S' },
  { id: 'memory', x: 3, y: 1, size: 'S' },
];

export const allows = (id: WidgetId, size: TileSize) => (WIDGETS[id].sizes as readonly TileSize[]).includes(size);

function cells(item: Pick<LayoutItem, 'x' | 'y' | 'size'>): string[] {
  const { w, h } = SIZE_SLOTS[item.size];
  const out: string[] = [];
  for (let dx = 0; dx < w; dx++) for (let dy = 0; dy < h; dy++) out.push(`${item.x + dx},${item.y + dy}`);
  return out;
}

export function fits(item: Pick<LayoutItem, 'x' | 'y' | 'size'>): boolean {
  const { w, h } = SIZE_SLOTS[item.size];
  return Number.isInteger(item.x) && Number.isInteger(item.y) && item.x >= 0 && item.y >= 0 && item.x + w <= COLS && item.y + h <= ROWS;
}

/** Can `item` go there, ignoring the tile with id `except` (the one being moved or resized)? */
export function canPlace(layout: readonly LayoutItem[], item: Pick<LayoutItem, 'x' | 'y' | 'size'>, except?: WidgetId): boolean {
  if (!fits(item)) return false;
  const taken = new Set(layout.filter((i) => i.id !== except).flatMap(cells));
  return cells(item).every((c) => !taken.has(c));
}

/** Keeps only valid tiles: known widget, allowed size, inside the grid, not overlapping, once each. */
export function sanitizeLayout(input: unknown): LayoutItem[] | undefined {
  if (!Array.isArray(input)) return undefined;
  const out: LayoutItem[] = [];
  for (const raw of input) {
    if (typeof raw !== 'object' || raw === null) continue;
    const { id, x, y, size } = raw as Record<string, unknown>;
    if (typeof id !== 'string' || !(id in WIDGETS) || typeof size !== 'string' || !(size in SIZE_SLOTS)) continue;
    const item = { id: id as WidgetId, x: Number(x), y: Number(y), size: size as TileSize };
    if (!allows(item.id, item.size) || out.some((i) => i.id === item.id) || !canPlace(out, item)) continue;
    out.push(item);
  }
  return out;
}

/** Free slots (top-left corners) where a 2 × 2 tile still fits. */
export function freeSlots(layout: readonly LayoutItem[]): { x: number; y: number }[] {
  const out: { x: number; y: number }[] = [];
  for (let y = 0; y < ROWS; y++) for (let x = 0; x < COLS; x++) if (canPlace(layout, { x, y, size: 'S' })) out.push({ x, y });
  return out;
}

/** The next size of this widget (in S → T → W → L order) that fits where it is; the same if none. */
export function nextSize(layout: readonly LayoutItem[], item: LayoutItem): TileSize {
  const order = WIDGETS[item.id].sizes as readonly TileSize[];
  const start = order.indexOf(item.size);
  for (let k = 1; k < order.length; k++) {
    const size = order[(start + k) % order.length]!;
    if (canPlace(layout, { ...item, size }, item.id)) return size;
  }
  return item.size;
}

/**
 * Moves a tile so its top-left lands on (x, y). If a single tile of the same size sits exactly
 * there, the two swap places. Returns the new layout, or null when it doesn't fit.
 */
export function moveTile(layout: readonly LayoutItem[], id: WidgetId, x: number, y: number): LayoutItem[] | null {
  const item = layout.find((i) => i.id === id);
  if (!item) return null;
  const moved = { ...item, x, y };
  if (canPlace(layout, moved, id)) return layout.map((i) => (i.id === id ? moved : i));
  const other = layout.find((i) => i.id !== id && i.x === x && i.y === y && i.size === item.size);
  if (other) return layout.map((i) => (i.id === id ? moved : i.id === other.id ? { ...other, x: item.x, y: item.y } : i));
  return null;
}

/** Widgets not yet on the Overview that fit into the slot at (x, y), with the sizes that fit there. */
export function addable(layout: readonly LayoutItem[], x: number, y: number): { id: WidgetId; sizes: TileSize[] }[] {
  return WIDGET_IDS.filter((id) => !layout.some((i) => i.id === id))
    .map((id) => ({ id, sizes: (WIDGETS[id].sizes as readonly TileSize[]).filter((size) => canPlace(layout, { x, y, size })) }))
    .filter((w) => w.sizes.length > 0);
}

/** Portrait: the same tiles in reading order (top row first, left to right). */
export const readingOrder = (layout: readonly LayoutItem[]) => [...layout].sort((a, b) => a.y - b.y || a.x - b.x);
