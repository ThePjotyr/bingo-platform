import type { MarkItem, RoomMode, SessionDetail, SessionEntryItem } from '../api/types';
import { FREE_CELL, getCompletedCellSet } from '../lib/lines';

interface BingoCardProps {
  boardSize: number;
  layout: number[];
  entries: SessionEntryItem[];
  marks: MarkItem[];
  interactive: boolean;
  mode?: RoomMode;
  currentUserId?: number;
  claims?: SessionDetail['claims'];
  onToggle?: (entryIndex: number, currentlyMarked: boolean) => void;
}

export function BingoCard({
  boardSize,
  layout,
  entries,
  marks,
  interactive,
  mode = 'Classic',
  currentUserId,
  claims = [],
  onToggle,
}: BingoCardProps) {
  const entryMap = new Map(entries.map((e) => [e.index, e]));
  const markMap = new Map(marks.map((m) => [m.entryIndex, m]));
  const claimMap = new Map(claims.map((c) => [c.entryIndex, c]));

  const validMarked = new Set<number>();
  if (mode === 'Coop') {
    for (const c of claims) {
      const entry = entryMap.get(c.entryIndex);
      if (entry && !entry.rejected) {
        validMarked.add(c.entryIndex);
      }
    }
  } else {
    for (const m of marks) {
      const entry = entryMap.get(m.entryIndex);
      if (!m.rejected && entry && !entry.rejected) {
        validMarked.add(m.entryIndex);
      }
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
        const claim = claimMap.get(entryIndex);
        const isClaimedByOther = Boolean(
          (mode === 'Lockout' || mode === 'Coop') &&
          claim &&
          currentUserId !== undefined &&
          claim.userId !== currentUserId,
        );

        const isRejected = Boolean(entry?.rejected || mark?.rejected);
        const isMarked = mode === 'Coop'
          ? Boolean((mark && !isRejected) || isClaimedByOther)
          : Boolean(mark && !isRejected);
        const isLockedOther = mode === 'Lockout' && isClaimedByOther && !isRejected;
        const isLineHit = lineCells.has(cellIndex);

        const classes = [
          'bingo-cell',
          isMarked ? 'marked' : '',
          isLockedOther ? 'locked-other' : '',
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
            disabled={!interactive || isRejected || isClaimedByOther}
            title={entry?.text ?? ''}
            onClick={() => onToggle?.(entryIndex, Boolean(mark && !isRejected))}
          >
            <span>{entry?.text ?? `#${entryIndex}`}</span>
            {claim && (mode === 'Lockout' || mode === 'Coop') && !isRejected && (
              <span className="cell-owner">{claim.displayName}</span>
            )}
          </button>
        );
      })}
    </div>
  );
}
