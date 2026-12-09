import { describe, expect, it } from 'vitest';
import { ago, eventsOn, monthGrid } from './CalendarScene';
import type { CalendarEvent } from '../../telemetry/protocol';

const ev = (id: string, start: Date, end: Date, allDay = false): CalendarEvent => ({
  id,
  title: id,
  start: start.getTime(),
  end: end.getTime(),
  allDay,
  location: null,
  calendar: null,
  color: null,
});

describe('monthGrid', () => {
  it('starts on Monday and holds whole weeks', () => {
    const dec = monthGrid(2026, 11); // December 2026 starts on a Tuesday
    expect(dec[0]!.getDate()).toBe(30); // Monday 30 November
    expect(dec.length).toBe(35);
    expect(dec[dec.length - 1]!.getDay()).toBe(0); // ends on Sunday
    expect(monthGrid(2027, 1).length).toBe(28); // February 2027 starts on Monday: 4 weeks
  });
});

describe('eventsOn', () => {
  it('finds events touching the day, all-day first', () => {
    const d = new Date(2026, 11, 5);
    const list = eventsOn(
      [
        ev('late', new Date(2026, 11, 5, 19), new Date(2026, 11, 5, 21)),
        ev('allday', new Date(2026, 11, 5), new Date(2026, 11, 6), true),
        ev('overnight', new Date(2026, 11, 4, 22), new Date(2026, 11, 5, 2)),
        ev('tomorrow', new Date(2026, 11, 6), new Date(2026, 11, 7), true),
        ev('yesterday-ends-midnight', new Date(2026, 11, 4, 20), new Date(2026, 11, 5)),
      ],
      d,
    );
    expect(list.map((e) => e.id)).toEqual(['allday', 'overnight', 'late']);
  });
});

describe('ago', () => {
  it('is short', () => {
    const now = new Date(2026, 11, 5, 15, 0).getTime();
    expect(ago(now - 10_000, now)).toBe('now');
    expect(ago(now - 5 * 60_000, now)).toBe('5 min');
    expect(ago(now - 3 * 3_600_000, now)).toBe('3 h');
    expect(ago(new Date(2026, 11, 4, 20).getTime(), now)).toBe('Yesterday');
    expect(ago(new Date(2026, 11, 1, 9).getTime(), now)).toBe('Tue 1 Dec');
  });
});
