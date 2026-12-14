import { describe, expect, it } from 'vitest';
import { FREE_CELL, getCompletedCellSet, getCompletedLines } from './lines';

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
});
