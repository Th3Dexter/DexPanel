import { describe, expect, it } from 'vitest';
import { cpuTempLimit, gpuTempLimits } from './tempLimits';
import { cpuTempLevel, gpuTempLevel } from './thresholds';

describe('cpuTempLimit', () => {
  it.each([
    ['AMD Ryzen 9 7900X 12-Core Processor', 95, true],
    ['AMD Ryzen 7 7800X3D 8-Core Processor', 89, true],
    ['AMD Ryzen 7 9800X3D 8-Core Processor', 95, true],
    ['AMD Ryzen 9 9950X 16-Core Processor', 95, true],
    ['AMD Ryzen 7 5800X3D 8-Core Processor', 90, true],
    ['AMD Ryzen 5 5600X 6-Core Processor', 95, true],
    ['AMD Ryzen 9 5900X 12-Core Processor', 90, false],
    ['AMD Ryzen 7 7840HS w/ Radeon 780M Graphics', 100, false],
    ['Intel(R) Core(TM) Ultra 9 285K', 105, true],
    ['13th Gen Intel(R) Core(TM) i5-13600K', 100, false],
    [null, 95, false],
  ])('%s → %i °C', (name, maxC, exact) => {
    expect(cpuTempLimit(name)).toEqual({ maxC, exact });
  });
});

describe('gpuTempLimits', () => {
  it('knows NVIDIA generations and models', () => {
    expect(gpuTempLimits('NVIDIA GeForce RTX 4070').core).toEqual({ maxC: 90, exact: true });
    expect(gpuTempLimits('NVIDIA GeForce RTX 3080').core).toEqual({ maxC: 93, exact: true });
    expect(gpuTempLimits('NVIDIA GeForce RTX 5070 Ti').core).toEqual({ maxC: 88, exact: true });
    expect(gpuTempLimits('NVIDIA GeForce RTX 5070').core).toEqual({ maxC: 85, exact: true });
  });
  it('rates AMD by the hot spot', () => {
    expect(gpuTempLimits('AMD Radeon RX 7900 XTX').hotspot).toEqual({ maxC: 110, exact: true });
  });
});

describe('levels follow the chip', () => {
  it('turns amber 10 °C below the limit and red right at it', () => {
    expect(cpuTempLevel(84, 'AMD Ryzen 9 7900X')).toBe('normal');
    expect(cpuTempLevel(85, 'AMD Ryzen 9 7900X')).toBe('warn');
    expect(cpuTempLevel(87, 'AMD Ryzen 7 7800X3D')).toBe('crit');
    expect(cpuTempLevel(94, 'Intel(R) Core(TM) Ultra 9 285K')).toBe('normal');
    expect(gpuTempLevel(86, 'NVIDIA GeForce RTX 4070')).toBe('crit');
  });
});
