import { describe, expect, it } from 'vitest';
import {
  addable,
  canPlace,
  DEFAULT_LAYOUT,
  freeSlots,
  moveTile,
  nextSize,
  readingOrder,
  sanitizeLayout,
  type LayoutItem,
} from './overviewLayout';

describe('overview layout', () => {
  it('default fills the grid exactly', () => {
    expect(sanitizeLayout(DEFAULT_LAYOUT)).toEqual(DEFAULT_LAYOUT);
    expect(freeSlots(DEFAULT_LAYOUT)).toEqual([]);
  });

  it('drops unknown, oversized, overlapping and duplicate tiles', () => {
    const l = sanitizeLayout([
      { id: 'cpu', x: 0, y: 0, size: 'L' },
      { id: 'gpu', x: 1, y: 1, size: 'S' }, // overlaps cpu
      { id: 'cpu', x: 2, y: 0, size: 'S' }, // twice
      { id: 'cooling', x: 2, y: 0, size: 'T' }, // size not allowed
      { id: 'nope', x: 3, y: 0, size: 'S' },
      { id: 'memory', x: 3, y: 1, size: 'W' }, // outside the grid
      { id: 'session', x: 2, y: 0, size: 'W' },
      'junk',
    ]);
    expect(l).toEqual([
      { id: 'cpu', x: 0, y: 0, size: 'L' },
      { id: 'session', x: 2, y: 0, size: 'W' },
    ]);
    expect(sanitizeLayout('x')).toBeUndefined();
  });

  it('resizes to the next size that fits', () => {
    const l: LayoutItem[] = [
      { id: 'cpu', x: 0, y: 0, size: 'S' },
      { id: 'gpu', x: 1, y: 0, size: 'S' },
    ];
    expect(nextSize(l, l[0]!)).toBe('T'); // W would hit the GPU
    expect(nextSize(l, { ...l[0]!, size: 'T' })).toBe('S');
  });

  it('moves into free space, swaps with a tile of the same size, refuses otherwise', () => {
    expect(moveTile(DEFAULT_LAYOUT, 'cooling', 3, 1)).toEqual(
      DEFAULT_LAYOUT.map((i) => (i.id === 'cooling' ? { ...i, y: 1 } : i.id === 'memory' ? { ...i, y: 0 } : i)),
    );
    expect(moveTile(DEFAULT_LAYOUT, 'health', 2, 0)?.find((i) => i.id === 'gpu')).toMatchObject({ x: 0 });
    expect(moveTile(DEFAULT_LAYOUT, 'cooling', 1, 0)).toBeNull();
  });

  it('offers only missing widgets in sizes that fit', () => {
    const l = DEFAULT_LAYOUT.filter((i) => i.id !== 'memory');
    const options = addable(l, 3, 1);
    expect(options.map((o) => o.id)).toEqual(['memory', 'session', 'network', 'disks', 'media', 'setup', 'games']);
    expect(options.every((o) => o.sizes.join() === 'S')).toBe(true);
    expect(canPlace(l, { x: 3, y: 1, size: 'S' })).toBe(true);
  });

  it('reads portrait order row by row', () => {
    expect(readingOrder(DEFAULT_LAYOUT).map((i) => i.id)).toEqual(['health', 'cpu', 'gpu', 'cooling', 'memory']);
  });
});
