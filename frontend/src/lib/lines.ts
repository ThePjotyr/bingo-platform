export const FREE_CELL = -1;

export interface BoardLine {
  key: string;
  cells: number[];
}

export function getBoardLines(size: number): BoardLine[] {
  const lines: BoardLine[] = [];
  for (let r = 0; r < size; r++) {
    lines.push({
      key: `r${r}`,
      cells: Array.from({ length: size }, (_, c) => r * size + c),
    });
  }
  for (let c = 0; c < size; c++) {
    lines.push({
      key: `c${c}`,
      cells: Array.from({ length: size }, (_, r) => r * size + c),
    });
  }
  lines.push({
    key: 'd0',
    cells: Array.from({ length: size }, (_, i) => i * size + i),
  });
  lines.push({
    key: 'd1',
    cells: Array.from({ length: size }, (_, i) => i * size + (size - 1 - i)),
  });
  return lines;
}

export function getCompletedLines(size: number, layout: number[], validEntryIndexes: ReadonlySet<number>): BoardLine[] {
  return getBoardLines(size).filter((line) =>
    line.cells.every((cell) => {
      const entryIndex = layout[cell];
      return entryIndex === FREE_CELL || (entryIndex !== undefined && validEntryIndexes.has(entryIndex));
    }),
  );
}

export function getCompletedCellSet(size: number, layout: number[], validEntryIndexes: ReadonlySet<number>): Set<number> {
  const cells = new Set<number>();
  for (const line of getCompletedLines(size, layout, validEntryIndexes)) {
    for (const c of line.cells) {
      cells.add(c);
    }
  }
  return cells;
}

export function getNearBingoCellSet(
  size: number,
  layout: number[],
  validEntryIndexes: ReadonlySet<number>,
  blockedEntryIndexes: ReadonlySet<number> = new Set(),
): Set<number> {
  const near = new Set<number>();
  for (const line of getBoardLines(size)) {
    const remaining: number[] = [];
    for (const cell of line.cells) {
      const entryIndex = layout[cell];
      if (entryIndex === FREE_CELL) continue;
      if (entryIndex === undefined || !validEntryIndexes.has(entryIndex)) {
        remaining.push(cell);
      }
    }
    if (remaining.length === 1) {
      const targetCell = remaining[0];
      if (targetCell !== undefined) {
        const entryIndex = layout[targetCell];
        if (entryIndex !== undefined && !blockedEntryIndexes.has(entryIndex)) {
          near.add(targetCell);
        }
      }
    }
  }
  return near;
}
