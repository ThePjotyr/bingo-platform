import { useEffect, useRef, useState, type FormEvent } from 'react';
import { api, ApiError } from '../../api/client';
import type { RoomDetail, SessionDetail, UpcomingOccurrence } from '../../api/types';
import { BingoCard } from '../../components/BingoCard';
import { FREE_CELL, getCompletedLines, getNearBingoCellSet } from '../../lib/lines';
import { sendDesktopNotification } from '../../lib/notifications';
import { playMarkSound, playTimeWarningSound, playUnmarkSound, unlockAudio } from '../../lib/sound';
import { useAuthStore } from '../../store/authStore';

interface PlayTabProps {
  room: RoomDetail;
  session: SessionDetail | null;
  upcoming: UpcomingOccurrence[];
  bingoBanner: string | null;
  activityToast?: string | null;
  recentEntryIndex?: number | null;
  isGm: boolean;
  onRefresh: () => Promise<void>;
}

export function PlayTab({
  room,
  session,
  upcoming,
  bingoBanner,
  activityToast = null,
  recentEntryIndex = null,
  isGm,
  onRefresh,
}: PlayTabProps) {
  const currentUser = useAuthStore((s) => s.user);
  const [error, setError] = useState<string | null>(null);
  const [nowMs, setNowMs] = useState(() => Date.now());
  const [suggestText, setSuggestText] = useState('');
  const [suggestMsg, setSuggestMsg] = useState<string | null>(null);

  const closesAtMs = session?.session.closesAt ? new Date(session.session.closesAt).getTime() : null;
  const sessionId = session?.session.id ?? null;
  const prevSecsRef = useRef<{ sessionId: number | null; secs: number | null }>({ sessionId: null, secs: null });

  useEffect(() => {
    if (!closesAtMs || !sessionId) return;
    const initSecs = Math.max(0, Math.floor((closesAtMs - Date.now()) / 1000));
    prevSecsRef.current = { sessionId, secs: initSecs };

    const id = window.setInterval(() => {
      const now = Date.now();
      setNowMs(now);
      const secs = Math.max(0, Math.floor((closesAtMs - now) / 1000));
      const prev = prevSecsRef.current;
      if (prev.sessionId === sessionId && prev.secs !== null) {
        if (prev.secs > 300 && secs <= 300 && secs > 60) {
          playTimeWarningSound(false);
        } else if (prev.secs > 60 && secs <= 60 && secs > 0) {
          playTimeWarningSound(true);
          sendDesktopNotification(`${room.name} — 1 minute left!`, 'Session closes in 1 minute.', {
            tag: `timer-${sessionId}`,
          });
        }
      }
      prevSecsRef.current = { sessionId, secs };
    }, 1_000);

    return () => window.clearInterval(id);
  }, [closesAtMs, sessionId, room.name]);

  const handleToggle = async (entryIndex: number, currentlyMarked: boolean) => {
    if (!session) return;
    setError(null);
    unlockAudio();
    try {
      if (currentlyMarked) {
        await api.unmarkCell(session.session.id, entryIndex);
        playUnmarkSound();
      } else {
        await api.markCell(session.session.id, entryIndex);
        playMarkSound();
      }
      await onRefresh();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to update mark.');
    }
  };

  const handleOpenNow = async () => {
    setError(null);
    try {
      await api.createSession(room.id, { openNow: true });
      await onRefresh();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to open session.');
    }
  };

  const handleClose = async () => {
    if (!session) return;
    setError(null);
    try {
      await api.closeSession(session.session.id);
      await onRefresh();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to close session.');
    }
  };

  const handleRejectMark = async (markId: number, rejected: boolean) => {
    if (!session) return;
    setError(null);
    try {
      if (rejected) {
        await api.restoreMark(session.session.id, markId);
      } else {
        await api.rejectMark(session.session.id, markId);
      }
      await onRefresh();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to update mark.');
    }
  };

  const handleRejectEntry = async (entryIndex: number, rejected: boolean) => {
    if (!session) return;
    setError(null);
    try {
      if (rejected) {
        await api.restoreEntry(session.session.id, entryIndex);
      } else {
        await api.rejectEntry(session.session.id, entryIndex);
      }
      await onRefresh();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to update entry.');
    }
  };

  const handleSuggest = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setSuggestMsg(null);
    try {
      await api.suggestEntry(room.id, suggestText);
      setSuggestText('');
      setSuggestMsg('Suggestion submitted for GM approval.');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to submit suggestion.');
    }
  };

  if (!session) {
    const next = upcoming[0];
    return (
      <div className="stack">
        {error && <div className="error-box">{error}</div>}
        <div className="card stack">
          <div className="space-between">
            <div>
              <h3 style={{ margin: 0 }}>No session is currently open</h3>
              {next ? (
                <p className="muted" style={{ margin: '0.35rem 0 0' }}>
                  Next session: <strong>{new Date(next.startsAt).toLocaleString()}</strong>
                  {next.title ? ` (${next.title})` : ''}
                </p>
              ) : (
                <p className="muted" style={{ margin: '0.35rem 0 0' }}>
                  No upcoming session scheduled yet.
                </p>
              )}
            </div>
            {isGm && (
              <button type="button" className="btn btn-primary" onClick={handleOpenNow}>
                Open Session Now
              </button>
            )}
          </div>
        </div>

        {room.allowSuggestions && (
          <form className="card stack" onSubmit={handleSuggest}>
            <h4 style={{ margin: 0 }}>Suggest a Bingo Entry</h4>
            <div className="row">
              <input
                className="input"
                style={{ flex: 1 }}
                placeholder="e.g. Someone forgets their own spell slot"
                value={suggestText}
                onChange={(e) => setSuggestText(e.target.value)}
                required
              />
              <button type="submit" className="btn">Suggest</button>
            </div>
            {suggestMsg && <span style={{ color: 'var(--success)', fontSize: '0.88rem' }}>{suggestMsg}</span>}
          </form>
        )}
      </div>
    );
  }

  const secsLeft = closesAtMs !== null ? Math.max(0, Math.floor((closesAtMs - nowMs) / 1000)) : null;
  const countdownText = secsLeft === null
    ? null
    : secsLeft >= 3600
      ? `${Math.floor(secsLeft / 3600)}h ${Math.floor((secsLeft % 3600) / 60)}m`
      : `${String(Math.floor(secsLeft / 60)).padStart(2, '0')}:${String(secsLeft % 60).padStart(2, '0')}`;
  const isUrgentCountdown = secsLeft !== null && secsLeft <= 60;

  let boardStats: { markedCount: number; totalCells: number; lineCount: number; nearCount: number; unclaimedCount: number } | null = null;
  if (session.myCard) {
    const entryMap = new Map(session.entries.map((e) => [e.index, e]));
    const validMarked = new Set<number>();
    if (session.session.mode === 'Coop') {
      for (const c of session.claims) {
        const entry = entryMap.get(c.entryIndex);
        if (entry && !entry.rejected) validMarked.add(c.entryIndex);
      }
    } else {
      for (const m of session.myMarks) {
        const entry = entryMap.get(m.entryIndex);
        if (!m.rejected && entry && !entry.rejected) validMarked.add(m.entryIndex);
      }
    }

    const blockedEntries = new Set<number>();
    for (const e of session.entries) {
      if (e.rejected) blockedEntries.add(e.index);
    }
    if (session.session.mode === 'Lockout') {
      for (const c of session.claims) {
        if (currentUser && c.userId !== currentUser.id) blockedEntries.add(c.entryIndex);
      }
    }

    const totalCells = session.myCard.filter((idx) => idx !== FREE_CELL).length;
    const lineCount = getCompletedLines(session.session.boardSize, session.myCard, validMarked).length;
    const nearCount = session.session.status === 'Open'
      ? getNearBingoCellSet(session.session.boardSize, session.myCard, validMarked, blockedEntries).size
      : 0;
    const claimedSet = new Set(session.claims.map((c) => c.entryIndex));
    const unclaimedCount = session.myCard.filter(
      (idx) => idx !== FREE_CELL && !claimedSet.has(idx) && !entryMap.get(idx)?.rejected,
    ).length;

    boardStats = {
      markedCount: validMarked.size,
      totalCells,
      lineCount,
      nearCount,
      unclaimedCount,
    };
  }

  return (
    <div className="stack">
      {error && <div className="error-box">{error}</div>}
      {bingoBanner && <div className="banner-bingo">{bingoBanner}</div>}

      <div className="card space-between">
        <div>
          <strong style={{ fontSize: '1.1rem' }}>{session.session.title}</strong>
          <span className="badge badge-open" style={{ marginLeft: '0.6rem' }}>Open</span>
          <span className="badge badge-accent" style={{ marginLeft: '0.4rem' }}>{session.session.mode}</span>
          {session.session.mode === 'Blitz' && (
            <span className="badge" style={{ marginLeft: '0.4rem', borderColor: 'var(--accent)', color: 'var(--accent)' }}>
              ⚡ First Bingo wins!
            </span>
          )}
          {countdownText !== null && (
            <span className={`countdown-badge ${isUrgentCountdown ? 'urgent' : ''}`}>
              ⏱ {countdownText}
            </span>
          )}
        </div>
        {isGm && (
          <button type="button" className="btn btn-danger btn-sm" onClick={handleClose}>
            Close Session
          </button>
        )}
      </div>

      <div className="play-layout">
        <div className="stack">
          {activityToast && <div className="toast-activity">{activityToast}</div>}
          {boardStats && (
            <div className="board-stats">
              <span className="stat-pill">
                Marked: <strong>{boardStats.markedCount}/{boardStats.totalCells}</strong>
              </span>
              <span className="stat-pill">
                Lines: <strong>{boardStats.lineCount}</strong>
              </span>
              {boardStats.nearCount > 0 && (
                <span className="stat-pill stat-near">
                  🔥 {boardStats.nearCount} tile{boardStats.nearCount === 1 ? '' : 's'} away from Bingo!
                </span>
              )}
              {session.session.mode === 'Lockout' && (
                <span className="stat-pill">
                  Open tiles: <strong>{boardStats.unclaimedCount}</strong>
                </span>
              )}
            </div>
          )}
          {session.myCard && (
            <BingoCard
              boardSize={session.session.boardSize}
              layout={session.myCard}
              entries={session.entries}
              marks={session.myMarks}
              interactive={session.session.status === 'Open'}
              mode={session.session.mode}
              claims={session.claims}
              recentEntryIndex={recentEntryIndex}
              highlightNearBingo={session.session.status === 'Open'}
              {...(currentUser ? { currentUserId: currentUser.id } : {})}
              onToggle={handleToggle}
            />
          )}
        </div>

        <div className="stack">
          <div className="card stack">
            <h4 style={{ margin: 0 }}>Standings</h4>
            {session.standings.length === 0 ? (
              <p className="muted" style={{ margin: 0, fontSize: '0.88rem' }}>No cards dealt yet.</p>
            ) : (
              <table className="table">
                <thead>
                  <tr>
                    <th>#</th>
                    <th>Player</th>
                    <th>Marks</th>
                    <th>Lines</th>
                    <th>Pts</th>
                  </tr>
                </thead>
                <tbody>
                  {session.standings.map((s) => (
                    <tr key={s.userId}>
                      <td>{s.rank}</td>
                      <td>
                        {s.displayName}
                        {s.firstBingo && <span className="badge badge-accent" style={{ marginLeft: '0.35rem' }}>1st</span>}
                        {s.blackout && <span className="badge badge-open" style={{ marginLeft: '0.35rem' }}>Full</span>}
                      </td>
                      <td>{s.marks}</td>
                      <td>{s.lines}</td>
                      <td><strong>{s.points}</strong></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>

          <div className="card stack">
            <h4 style={{ margin: 0 }}>Live Feed</h4>
            {session.feed.length === 0 ? (
              <p className="muted" style={{ margin: 0, fontSize: '0.88rem' }}>No marks yet.</p>
            ) : (
              <div className="feed-list">
                {session.feed.map((f) => (
                  <div key={f.id} className="feed-item">
                    <div style={{ textDecoration: f.rejected ? 'line-through' : 'none', opacity: f.rejected ? 0.65 : 1 }}>
                      <strong>{f.displayName}</strong>: {f.entryText}
                    </div>
                    {isGm && (
                      <button
                        type="button"
                        className="btn btn-sm"
                        onClick={() => handleRejectMark(f.id, f.rejected)}
                      >
                        {f.rejected ? 'Restore' : 'Reject'}
                      </button>
                    )}
                  </div>
                ))}
              </div>
            )}
          </div>

          {isGm && (
            <div className="card stack">
              <h4 style={{ margin: 0 }}>GM: Session Entries</h4>
              <div className="feed-list">
                {session.entries.map((e) => (
                  <div key={e.index} className="feed-item">
                    <span style={{ textDecoration: e.rejected ? 'line-through' : 'none', opacity: e.rejected ? 0.6 : 1 }}>
                      {e.text}
                    </span>
                    <button
                      type="button"
                      className="btn btn-sm"
                      onClick={() => handleRejectEntry(e.index, e.rejected)}
                    >
                      {e.rejected ? 'Restore' : 'Reject All'}
                    </button>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
