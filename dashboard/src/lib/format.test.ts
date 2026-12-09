import { describe, expect, it } from 'vitest';
import { fmtBytes, fmtRate, shortHwName } from './format';

describe('formatters', () => {
  it('render null as null so the UI can show a reason instead of 0', () => {
    expect(fmtRate(null)).toBeNull();
    expect(fmtBytes(null)).toBeNull();
  });

  it('picks sensible units', () => {
    expect(fmtRate(0)).toBe('0 KB/s');
    expect(fmtRate(512 * 1024)).toBe('512 KB/s');
    expect(fmtRate(12.5 * 1024 * 1024)).toBe('12.5 MB/s');
    expect(fmtBytes(3.2 * 1024 ** 3)).toBe('3.2 GB');
  });
});

describe('shortHwName', () => {
  it('drops vendor prefixes and marketing suffixes', () => {
    expect(shortHwName('AMD Ryzen 9 7900X 12-Core Processor')).toBe('Ryzen 9 7900X');
    expect(shortHwName('NVIDIA GeForce RTX 4070 SUPER')).toBe('RTX 4070 SUPER');
    expect(shortHwName('Intel(R) Core(TM) i7-12700K')).toBe('Core i7-12700K');
    expect(shortHwName('AMD Radeon RX 7800 XT')).toBe('RX 7800 XT');
    expect(shortHwName(null)).toBeNull();
    expect(shortHwName('   ')).toBeNull();
  });
});
