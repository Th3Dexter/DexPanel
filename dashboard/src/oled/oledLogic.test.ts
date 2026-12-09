import { describe, expect, it } from 'vitest';
import { msUntilNextChange, SHIFT_ORBIT, shiftAt, stateFor } from './oledLogic';

const t = { dimAfterSec: 60 };

describe('OLED state', () => {
  it('goes active → dim with the default timing', () => {
    expect(stateFor(0, t)).toBe('active');
    expect(stateFor(59_999, t)).toBe('active');
    expect(stateFor(60_000, t)).toBe('dim');
    expect(stateFor(60 * 60_000, t)).toBe('dim');
  });

  it('0 means never', () => {
    expect(stateFor(10 * 60_000, { dimAfterSec: 0 })).toBe('active');
    expect(msUntilNextChange(0, { dimAfterSec: 0 })).toBeNull();
  });

  it('schedules exactly the next change', () => {
    expect(msUntilNextChange(0, t)).toBe(60_000);
    expect(msUntilNextChange(61_000, t)).toBeNull();
  });
});

describe('pixel shift', () => {
  it('never moves more than 2 px and starts at the origin', () => {
    expect(SHIFT_ORBIT[0]).toEqual([0, 0]);
    for (const [x, y] of SHIFT_ORBIT) expect(Math.max(Math.abs(x), Math.abs(y))).toBeLessThanOrEqual(2);
  });

  it('steps once per interval and cycles', () => {
    expect(shiftAt(0, 2)).toEqual(SHIFT_ORBIT[0]);
    expect(shiftAt(2 * 60_000, 2)).toEqual(SHIFT_ORBIT[1]);
    expect(shiftAt(2 * 60_000 * SHIFT_ORBIT.length, 2)).toEqual(SHIFT_ORBIT[0]);
  });
});
