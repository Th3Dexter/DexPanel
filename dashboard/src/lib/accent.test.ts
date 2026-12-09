import { describe, expect, it } from 'vitest';
import { sanitize } from '../config/dashboardConfig';
import { accentColor, isAccent, looksLikeWarning, luminance, onAccent } from './accent';

describe('accent colour', () => {
  it('accepts the presets and any #rrggbb colour, nothing else', () => {
    expect(isAccent('cyan')).toBe(true);
    expect(isAccent('mint')).toBe(true);
    expect(isAccent('#12ABef')).toBe(true);
    expect(isAccent('pink')).toBe(false);
    expect(isAccent('#123')).toBe(false);
    expect(isAccent('red; background: url(x)')).toBe(false);
    expect(sanitize({ accent: '#12ABef' })).toEqual({ accent: '#12abef' });
    expect(sanitize({ accent: 'toString' })).toEqual({});
  });

  it('keeps picked colours, but lifts ones too dark to see on black', () => {
    expect(accentColor('cyan')).toBe('#5ac8fa');
    expect(accentColor('#ff8800')).toBe('#ff8800');
    const navy = accentColor('#000080');
    expect(navy).not.toBe('#000080');
    expect(luminance(navy)).toBeGreaterThanOrEqual(0.18);
  });

  it('puts readable text on accent-coloured buttons', () => {
    expect(onAccent('#5ac8fa')).toBe('#000000');
    expect(onAccent(accentColor('#3a1d8f'))).toBe('#ffffff');
  });

  it('warns that red and orange accents look like warnings', () => {
    expect(looksLikeWarning('#ff3b30')).toBe(true);
    expect(looksLikeWarning('#ff9500')).toBe(true);
    expect(looksLikeWarning('#5ac8fa')).toBe(false);
    expect(looksLikeWarning('#808080')).toBe(false);
  });
});
