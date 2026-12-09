import { describe, expect, it } from 'vitest';
import { pagerPositions } from './Pager';

describe('pagerPositions', () => {
  it('wraps the scene list with a clone of the last scene in front and the first behind', () => {
    expect(pagerPositions(4)).toEqual([3, 0, 1, 2, 3, 0]);
  });
});
