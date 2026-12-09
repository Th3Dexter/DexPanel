import { describe, expect, it } from 'vitest';
import { addOverride, DEFAULT_CONFIG, resolve, sanitize } from './dashboardConfig';

describe('dashboard config', () => {
  it('defaults match the specification', () => {
    expect(DEFAULT_CONFIG.oled.dimAfterSec).toBe(60);
    expect(DEFAULT_CONFIG.startScene).toBe('last');
    expect(DEFAULT_CONFIG.oled.reducedMotion).toBe(true);
    expect(DEFAULT_CONFIG.oled.pixelShift).toBe(true);
  });

  it('ignores unknown keys and invalid values instead of failing', () => {
    const p = sanitize({
      accent: 'pink',
      refreshMs: 5,
      nonsense: 1,
      startScene: 'deck',
      oled: { dimAfterSec: '60', dimLevel: 40, saverAfterSec: 300 },
    });
    expect(p).toEqual({ startScene: 'deck', oled: { dimLevel: 40 } });
    expect(sanitize('not an object')).toEqual({});
    expect(sanitize(null)).toEqual({});
  });

  it('layers: defaults ← agent dashboard.json ← phone overrides', () => {
    const c = resolve(
      { accent: 'cyan', oled: { dimAfterSec: 30, dimLevel: 80 } },
      { oled: { dimAfterSec: 120 }, scenes: { performance: false } },
    );
    expect(c.accent).toBe('cyan'); // from agent file
    expect(c.oled.dimAfterSec).toBe(120); // phone wins
    expect(c.oled.dimLevel).toBe(80); // agent file
    expect(c.oled.pixelShift).toBe(true); // default
    expect(c.scenes).toEqual({ performance: false, media: true, deck: true, calendar: true, devices: true, system: true, pc: true });
  });

  it('merges nested overrides without dropping earlier ones', () => {
    const a = addOverride({ oled: { dimAfterSec: 30 } }, { oled: { pixelShift: false } });
    expect(a).toEqual({ oled: { dimAfterSec: 30, pixelShift: false } });
  });
});

describe('custom pages', () => {
  it('keeps valid pages, trims names and drops bad ids and duplicates', async () => {
    const { sanitizeCustomPages } = await import('./dashboardConfig');
    const pages = sanitizeCustomPages([
      { id: 'c1', name: '  Gaming  ', layout: [{ id: 'cpu', x: 0, y: 0, size: 'L' }] },
      { id: 'c1', name: 'dup', layout: [] },
      { id: 'X!', name: 'bad id', layout: [] },
      { id: 'c2', name: '', layout: 'junk' },
    ]);
    expect(pages).toEqual([
      { id: 'c1', name: 'Gaming', layout: [{ id: 'cpu', x: 0, y: 0, size: 'L' }] },
      { id: 'c2', name: 'My page', layout: [] },
    ]);
  });

  it('orders pages: saved order first, unknown ids dropped, the rest appended', async () => {
    const { orderedPageIds } = await import('./dashboardConfig');
    const order = orderedPageIds({ pageOrder: ['c1', 'system', 'gone', 'overview'], customPages: [{ id: 'c1', name: 'x', layout: [] }] });
    expect(order).toEqual(['c1', 'system', 'overview', 'performance', 'media', 'deck', 'calendar', 'devices', 'pc']);
  });
});
