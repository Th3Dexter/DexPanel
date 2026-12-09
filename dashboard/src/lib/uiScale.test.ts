import { describe, expect, it } from 'vitest';
import { computeScale } from './uiScale';

describe('computeScale', () => {
  it('is 1 on the iPhone 12 it was designed on', () => {
    expect(computeScale(844, 390)).toBe(1);
    expect(computeScale(390, 844)).toBe(1);
  });

  it('grows on bigger screens without making the layout narrower or shorter than designed', () => {
    const ipad = computeScale(1180, 820); // limited by width
    expect(ipad).toBeCloseTo(1.4, 1);
    expect(1180 / ipad).toBeGreaterThanOrEqual(840);
    expect(computeScale(932, 430)).toBeCloseTo(1.1, 1); // iPhone Pro Max
    expect(computeScale(3840, 2160)).toBe(2.2); // capped
  });

  it('shrinks a little on small phones, never below the floor', () => {
    expect(computeScale(667, 375)).toBe(0.8);
    expect(computeScale(500, 200)).toBe(0.78);
  });

  it('follows the size preference', () => {
    expect(computeScale(844, 390, 'large')).toBe(1.12);
    expect(computeScale(844, 390, 'small')).toBe(0.9);
    expect(computeScale(0, 0)).toBe(1);
  });
});
