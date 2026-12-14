import type { MarkItem, SessionEntryItem } from '../api/types';
import { FREE_CELL, getCompletedCellSet } from '../lib/lines';

interface BingoCardProps {
  boardSize: number;
  layout: number[];
  entries: SessionEntryItem[];
  marks: MarkItem[];
  interactive: boolean;
  onToggle?: (entryIndex: number, currentlyMarked: boolean) => void;
}

export function BingoCard({ boardSize, layout, entries, marks, interactive, onToggle }: BingoCardProps) {
  const entryMap = new Map(entries.map((e) => [e.index, e]));
  const markMap = new Map(marks.map((m) => [m.entryIndex, m]));

  const validMarked = new Set<number>();
  for (const m of marks) {
    const entry = entryMap.get(m.entryIndex);
    if (!m.rejected && entry && !entry.rejected) {
      validMarked.add(m.entryIndex);
    }
  }

  const lineCells = getCompletedCellSet(boardSize, layout, validMarked);

  return (
    <div
      className="bingo-grid"
      style={{ gridTemplateColumns: `repeat(${boardSize}, minmax(0, 1fr))` }}
    >
      {layout.map((entryIndex, cellIndex) => {
        if (entryIndex === FREE_CELL) {
          return (
            <div key={cellIndex} className={`bingo-cell free ${lineCells.has(cellIndex) ? 'line-hit' : ''}`}>
              FREE
            </div>
          );
        }

        const entry = entryMap.get(entryIndex);
        const mark = markMap.get(entryIndex);
        const isRejected = Boolean(entry?.rejected || mark?.rejected);
        const isMarked = Boolean(mark && !isRejected);
        const isLineHit = lineCells.has(cellIndex);

        const classes = [
          'bingo-cell',
          isMarked ? 'marked' : '',
          isLineHit ? 'line-hit' : '',
          isRejected ? 'rejected' : '',
        ]
          .filter(Boolean)
          .join(' ');

        return (
          <button
            key={cellIndex}
            type="button"
            className={classes}
            disabled={!interactive || isRejected}
            title={entry?.text ?? ''}
            onClick={() => onToggle?.(entryIndex, isMarked)}
          >
            {entry?.text ?? `#${entryIndex}`}
          </button>
        );
      })}
    </div>
  );
}
