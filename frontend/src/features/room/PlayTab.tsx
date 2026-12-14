import { useEffect, useState, type FormEvent } from 'react';
import { api, ApiError } from '../../api/client';
import type { RoomDetail, SessionDetail, UpcomingOccurrence } from '../../api/types';
import { BingoCard } from '../../components/BingoCard';
import { useAuthStore } from '../../store/authStore';

interface PlayTabProps {
  room: RoomDetail;
  session: SessionDetail | null;
  upcoming: UpcomingOccurrence[];
  bingoBanner: string | null;
  isGm: boolean;
  onRefresh: () => Promise<void>;
}

export function PlayTab({ room, session, upcoming, bingoBanner, isGm, onRefresh }: PlayTabProps) {
  const currentUser = useAuthStore((s) => s.user);
  const [error, setError] = useState<string | null>(null);
  const [nowMs, setNowMs] = useState(() => Date.now());
  const [suggestText, setSuggestText] = useState('');
  const [suggestMsg, setSuggestMsg] = useState<string | null>(null);

  useEffect(() => {
    const id = window.setInterval(() => setNowMs(Date.now()), 30_000);
    return () => window.clearInterval(id);
  }, []);

  const handleToggle = async (entryIndex: number, currentlyMarked: boolean) => {
    if (!session) return;
    setError(null);
    try {
      if (currentlyMarked) {
        await api.unmarkCell(session.session.id, entryIndex);
      } else {
        await api.markCell(session.session.id, entryIndex);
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

  const closesAtMs = session.session.closesAt ? new Date(session.session.closesAt).getTime() : null;
  const minsLeft = closesAtMs ? Math.max(0, Math.round((closesAtMs - nowMs) / 60_000)) : null;

  return (
    <div className="stack">
      {error && <div className="error-box">{error}</div>}
      {bingoBanner && <div className="banner-bingo">{bingoBanner}</div>}

      <div className="card space-between">
        <div>
          <strong style={{ fontSize: '1.1rem' }}>{session.session.title}</strong>
          <span className="badge badge-open" style={{ marginLeft: '0.6rem' }}>Open</span>
          <span className="badge badge-accent" style={{ marginLeft: '0.4rem' }}>{session.session.mode}</span>
          {minsLeft !== null && (
            <span className="muted" style={{ marginLeft: '0.75rem', fontSize: '0.88rem' }}>
              Closes in {Math.floor(minsLeft / 60)}h {minsLeft % 60}m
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
          {session.myCard && (
            <BingoCard
              boardSize={session.session.boardSize}
              layout={session.myCard}
              entries={session.entries}
              marks={session.myMarks}
              interactive={session.session.status === 'Open'}
              mode={session.session.mode}
              claims={session.claims}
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
