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
