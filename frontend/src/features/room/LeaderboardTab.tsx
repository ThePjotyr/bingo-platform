import { useEffect, useState } from 'react';
import { api } from '../../api/client';
import type { LeaderboardRow } from '../../api/types';

function Sparkline({ values }: { values: number[] }) {
  if (values.length < 2) return null;
  const max = Math.max(...values, 1);
  const w = 72;
  const h = 20;
  const pts = values
    .map((v, i) => {
      const x = (i / (values.length - 1)) * w;
      const y = h - (v / max) * (h - 4) - 2;
      return `${x.toFixed(1)},${y.toFixed(1)}`;
    })
    .join(' ');
  return (
    <svg width={w} height={h} viewBox={`0 0 ${w} ${h}`} aria-hidden="true">
      <polyline fill="none" stroke="var(--accent)" strokeWidth="2" points={pts} />
    </svg>
  );
}

export function LeaderboardTab({ roomId }: { roomId: number }) {
  const [range, setRange] = useState<'all' | '90d'>('all');
  const [rows, setRows] = useState<LeaderboardRow[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let cancelled = false;
    api.getRoomLeaderboard(roomId, range)
      .then((data) => {
        if (!cancelled) setRows(data);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [roomId, range]);

  const changeRange = (next: 'all' | '90d') => {
    setLoading(true);
    setRange(next);
  };

  return (
    <div className="stack">
      <div className="space-between">
        <h3 style={{ margin: 0 }}>Room Leaderboard</h3>
        <div className="row">
          <button type="button" className={`btn btn-sm ${range === 'all' ? 'btn-primary' : ''}`} onClick={() => changeRange('all')}>
            All time
          </button>
          <button type="button" className={`btn btn-sm ${range === '90d' ? 'btn-primary' : ''}`} onClick={() => changeRange('90d')}>
            Last 90 days
          </button>
        </div>
      </div>

      <div className="card">
        {loading ? (
          <p className="muted">Loading...</p>
        ) : rows.length === 0 ? (
          <p className="muted" style={{ margin: 0 }}>No closed sessions yet.</p>
        ) : (
          <table className="table">
            <thead>
              <tr>
                <th>#</th>
                <th>Player</th>
                <th>Points</th>
                <th>Sessions</th>
                <th>Lines</th>
                <th>1st</th>
                <th>Full</th>
                <th>Avg</th>
                <th>Trend</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.userId}>
                  <td>{r.rank}</td>
                  <td><strong>{r.displayName}</strong></td>
                  <td><strong>{r.totalPoints}</strong></td>
                  <td>{r.sessionsPlayed}</td>
                  <td>{r.totalLines}</td>
                  <td>{r.firstBingos}</td>
                  <td>{r.blackouts}</td>
                  <td>{r.avgPoints}</td>
                  <td><Sparkline values={r.recentPoints} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
