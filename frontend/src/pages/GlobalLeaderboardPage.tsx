import { useEffect, useState } from 'react';
import { api } from '../api/client';
import type { LeaderboardRow } from '../api/types';

export function GlobalLeaderboardPage() {
  const [range, setRange] = useState<'all' | '90d'>('all');
  const [rows, setRows] = useState<LeaderboardRow[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let cancelled = false;
    api.getGlobalLeaderboard(range)
      .then((data) => {
        if (!cancelled) setRows(data);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [range]);

  const changeRange = (next: 'all' | '90d') => {
    setLoading(true);
    setRange(next);
  };

  return (
    <div className="stack">
      <div className="space-between">
        <div>
          <h1 style={{ margin: 0, fontSize: '1.5rem' }}>Global Leaderboard</h1>
          <p className="muted" style={{ margin: 0, fontSize: '0.9rem' }}>
            Totals across all campaign rooms you belong to.
          </p>
        </div>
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
          <p className="muted" style={{ margin: 0 }}>No completed sessions yet.</p>
        ) : (
          <table className="table">
            <thead>
              <tr>
                <th>#</th>
                <th>Player</th>
                <th>Points</th>
                <th>Sessions</th>
                <th>Lines</th>
                <th>1st Bingo</th>
                <th>Blackouts</th>
                <th>Avg</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.userId}>
                  <td>{r.rank}</td>
                  <td><strong>{r.displayName}</strong> <span className="muted">@{r.username}</span></td>
                  <td><strong>{r.totalPoints}</strong></td>
                  <td>{r.sessionsPlayed}</td>
                  <td>{r.totalLines}</td>
                  <td>{r.firstBingos}</td>
                  <td>{r.blackouts}</td>
                  <td>{r.avgPoints}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
