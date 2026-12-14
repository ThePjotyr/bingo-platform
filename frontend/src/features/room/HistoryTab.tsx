import { useEffect, useState } from 'react';
import { api } from '../../api/client';
import type { PlayerCardView, SessionDetail, SessionListItem } from '../../api/types';
import { BingoCard } from '../../components/BingoCard';

export function HistoryTab({ roomId }: { roomId: number }) {
  const [sessions, setSessions] = useState<SessionListItem[]>([]);
  const [selected, setSelected] = useState<SessionDetail | null>(null);
  const [playerCard, setPlayerCard] = useState<PlayerCardView | null>(null);

  useEffect(() => {
    api.listSessions(roomId).then(setSessions);
  }, [roomId]);

  const openSessionDetail = async (sessionId: number) => {
    setPlayerCard(null);
    const detail = await api.getSessionDetail(sessionId);
    setSelected(detail);
  };

  const inspectPlayer = async (sessionId: number, userId: number) => {
    const view = await api.getPlayerCard(sessionId, userId);
    setPlayerCard(view);
  };

  return (
    <div className="stack">
      <div className="card stack">
        <h3 style={{ margin: 0 }}>Session History</h3>
        {sessions.length === 0 ? (
          <p className="muted" style={{ margin: 0 }}>No sessions yet.</p>
        ) : (
          <table className="table">
            <thead>
              <tr>
                <th>Session</th>
                <th>Status</th>
                <th>Date</th>
                <th>Winner</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {sessions.map((s) => (
                <tr key={s.id}>
                  <td><strong>{s.title}</strong></td>
                  <td><span className={`badge ${s.status === 'Open' ? 'badge-open' : ''}`}>{s.status}</span></td>
                  <td className="muted">{new Date(s.openedAt ?? s.startsAt).toLocaleString()}</td>
                  <td>{s.winner ?? '—'}</td>
                  <td>
                    <button type="button" className="btn btn-sm" onClick={() => openSessionDetail(s.id)}>
                      View
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {selected && (
        <div className="card stack">
          <div className="space-between">
            <h4 style={{ margin: 0 }}>{selected.session.title} ({selected.session.status})</h4>
            <button type="button" className="btn btn-sm" onClick={() => setSelected(null)}>Close</button>
          </div>
          <div className="play-layout">
            <div className="stack">
              <table className="table">
                <thead>
                  <tr>
                    <th>#</th>
                    <th>Player</th>
                    <th>Lines</th>
                    <th>Pts</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  {selected.standings.map((st) => (
                    <tr key={st.userId}>
                      <td>{st.rank}</td>
                      <td>{st.displayName}</td>
                      <td>{st.lines}</td>
                      <td><strong>{st.points}</strong></td>
                      <td>
                        {selected.session.status === 'Closed' && (
                          <button
                            type="button"
                            className="btn btn-sm"
                            onClick={() => inspectPlayer(selected.session.id, st.userId)}
                          >
                            Card
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div>
              {playerCard ? (
                <div className="stack">
                  <strong>{playerCard.displayName}&apos;s Card</strong>
                  <BingoCard
                    boardSize={selected.session.boardSize}
                    layout={playerCard.layout}
                    entries={selected.entries}
                    marks={playerCard.marks}
                    interactive={false}
                  />
                </div>
              ) : selected.myCard ? (
                <div className="stack">
                  <strong>Your Card</strong>
                  <BingoCard
                    boardSize={selected.session.boardSize}
                    layout={selected.myCard}
                    entries={selected.entries}
                    marks={selected.myMarks}
                    interactive={false}
                  />
                </div>
              ) : null}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
