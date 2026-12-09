import { describe, expect, it } from 'vitest';
import { batteryTone } from './DevicesScene';

describe('batteryTone', () => {
  it('is red when nearly empty, amber when low', () => {
    expect(batteryTone(5)).toBe('crit');
    expect(batteryTone(15)).toBe('crit');
    expect(batteryTone(30)).toBe('warn');
    expect(batteryTone(31)).toBe('ok');
  });
});
