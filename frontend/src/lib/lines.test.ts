import { describe, expect, it } from 'vitest';
import { FREE_CELL, getCompletedCellSet, getCompletedLines, getNearBingoCellSet } from './lines';

describe('lines', () => {
  it('detects row and diagonal with free center', () => {
    const layout = [
      0, 1, 2,
      3, FREE_CELL, 4,
      5, 6, 7,
    ];
    const marked = new Set([0, 1, 2, 7]);
    const lines = getCompletedLines(3, layout, marked);
    expect(lines.map((l) => l.key)).toEqual(['r0', 'd0']);

    const cells = getCompletedCellSet(3, layout, marked);
    expect([...cells].sort((a, b) => a - b)).toEqual([0, 1, 2, 4, 8]);
  });

  it('detects cells 1 tile away from bingo and excludes blocked or completed lines', () => {
    const layout = [
      0, 1, 2,
      3, FREE_CELL, 4,
      5, 6, 7,
    ];
    // r0 is complete (0, 1, 2).
    // c0 has 0 and 3 -> cell 6 (entry 5) is 1 away.
    // c1 has 1 and FREE -> cell 7 (entry 6) is 1 away.
    // d0 has 0 and FREE -> cell 8 (entry 7) is 1 away.
    // r1 has 3 and FREE -> cell 5 (entry 4) is 1 away.
    const marked = new Set([0, 1, 2, 3]);
    const near = getNearBingoCellSet(3, layout, marked);
    expect([...near].sort((a, b) => a - b)).toEqual([5, 6, 7, 8]);

    // If entry 5 (cell 6) is blocked (e.g. locked by another player), it should be excluded.
    const nearWithBlocked = getNearBingoCellSet(3, layout, marked, new Set([5]));
    expect([...nearWithBlocked].sort((a, b) => a - b)).toEqual([5, 7, 8]);
  });
});
