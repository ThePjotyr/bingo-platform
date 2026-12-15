import { useEffect, useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { api, ApiError } from '../api/client';
import type { RoomMode, RoomSummary } from '../api/types';
import { ROOM_THEMES, type RoomTheme } from '../lib/themes';
import { useAuthStore } from '../store/authStore';

export function RoomsPage() {
  const user = useAuthStore((s) => s.user);
  const navigate = useNavigate();
  const [rooms, setRooms] = useState<RoomSummary[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [inviteCode, setInviteCode] = useState('');
  const [showCreate, setShowCreate] = useState(false);
  const [newName, setNewName] = useState('');
  const [newDesc, setNewDesc] = useState('');
  const [newSize, setNewSize] = useState(5);
  const [newFree, setNewFree] = useState(true);
  const [newMode, setNewMode] = useState<RoomMode>('Classic');
  const [newTheme, setNewTheme] = useState<RoomTheme>('cyan');

  useEffect(() => {
    let cancelled = false;
    api.listRooms()
      .then((data) => {
        if (!cancelled) setRooms(data);
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof ApiError ? err.message : 'Failed to load rooms.');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const handleRedeem = async (e: FormEvent) => {
    e.preventDefault();
    if (!inviteCode.trim()) return;
    setError(null);
    try {
      const res = await api.redeemInvite(inviteCode.trim());
      navigate(`/rooms/${res.roomId}`);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Invalid invite.');
    }
  };

  const handleCreate = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    try {
      const created = await api.createRoom({
        name: newName,
        description: newDesc,
        boardSize: newSize,
        freeCenter: newSize % 2 === 1 ? newFree : false,
        mode: newMode,
        theme: newTheme,
      });
      navigate(`/rooms/${created.id}`);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to create room.');
    }
  };

  return (
    <div className="stack">
      <div className="space-between">
        <h1 style={{ margin: 0, fontSize: '1.5rem' }}>Your Campaigns</h1>
        <div className="row">
          <form className="row" onSubmit={handleRedeem}>
            <input
              className="input"
              style={{ width: '170px' }}
              placeholder="Invite code..."
              value={inviteCode}
              onChange={(e) => setInviteCode(e.target.value)}
            />
            <button type="submit" className="btn">Join</button>
          </form>
          {user?.allowRoomCreation && (
            <button type="button" className="btn btn-primary" onClick={() => setShowCreate((v) => !v)}>
              {showCreate ? 'Cancel' : 'New Campaign'}
            </button>
          )}
        </div>
      </div>

      {error && <div className="error-box">{error}</div>}

      {showCreate && (
        <form className="card stack" onSubmit={handleCreate}>
          <h3 style={{ margin: 0 }}>Create Campaign Room</h3>
          <div className="grid-2">
            <div className="field">
              <label htmlFor="room-name">Campaign Name</label>
              <input id="room-name" className="input" value={newName} onChange={(e) => setNewName(e.target.value)} required />
            </div>
            <div className="field">
              <label htmlFor="room-size">Board Size</label>
              <select id="room-size" className="select" value={newSize} onChange={(e) => setNewSize(Number(e.target.value))}>
                <option value={5}>5 x 5</option>
                <option value={4}>4 x 4</option>
                <option value={3}>3 x 3</option>
              </select>
            </div>
          </div>
          <div className="grid-2">
            <div className="field">
              <label htmlFor="room-desc">Description</label>
              <input id="room-desc" className="input" value={newDesc} onChange={(e) => setNewDesc(e.target.value)} />
            </div>
            <div className="field">
              <label htmlFor="room-mode">Game Mode</label>
              <select id="room-mode" className="select" value={newMode} onChange={(e) => setNewMode(e.target.value as RoomMode)}>
                <option value="Classic">Classic — Independent shuffled cards</option>
                <option value="Lockout">Lockout — First claim locks entry</option>
                <option value="Coop">Co-op — Shared party board</option>
                <option value="Blitz">Blitz — First Bingo wins &amp; ends session</option>
              </select>
            </div>
          </div>
          <div className="field">
            <label>Room Theme</label>
            <div className="theme-picker">
              {ROOM_THEMES.map((t) => (
                <button
                  key={t.id}
                  type="button"
                  className={`theme-swatch ${newTheme === t.id ? 'selected' : ''}`}
                  onClick={() => setNewTheme(t.id)}
                >
                  <span className="theme-dot" style={{ background: t.swatch }} />
                  {t.label}
                </button>
              ))}
            </div>
          </div>
          {newSize % 2 === 1 && (
            <label className="row" style={{ fontSize: '0.9rem' }}>
              <input type="checkbox" checked={newFree} onChange={(e) => setNewFree(e.target.checked)} />
              Free centre space
            </label>
          )}
          <div>
            <button type="submit" className="btn btn-primary">Create Room</button>
          </div>
        </form>
      )}

      {loading ? (
        <p className="muted">Loading campaigns...</p>
      ) : rooms.length === 0 ? (
        <div className="card">
          <p className="muted" style={{ margin: 0 }}>
            You are not in any campaign rooms yet. Paste an invite code above to join one.
          </p>
        </div>
      ) : (
        <div className="grid-2">
          {rooms.map((r) => (
            <Link key={r.id} to={`/rooms/${r.id}`} data-room-theme={r.theme} className="card room-card stack" style={{ textDecoration: 'none', color: 'inherit' }}>
              <div className="space-between">
                <strong style={{ fontSize: '1.1rem' }}>{r.name}</strong>
                {r.openSession ? (
                  <span className="badge badge-open">Session Open</span>
                ) : (
                  <span className="badge">{r.myRole}</span>
                )}
              </div>
              {r.description && <p className="muted" style={{ margin: 0, fontSize: '0.9rem' }}>{r.description}</p>}
              <div className="row muted" style={{ fontSize: '0.84rem' }}>
                <span className="badge">{r.mode}</span>
                <span>{r.boardSize}x{r.boardSize}</span>
                <span>•</span>
                <span>{r.activeEntries} entries</span>
                <span>•</span>
                <span>{r.memberCount} players</span>
              </div>
              {r.openSession ? (
                <div style={{ fontSize: '0.85rem', color: 'var(--accent)' }}>
                  Now playing: {r.openSession.title}
                </div>
              ) : r.nextSessionAt ? (
                <div className="muted" style={{ fontSize: '0.85rem' }}>
                  Next session: {new Date(r.nextSessionAt).toLocaleString()}
                </div>
              ) : null}
            </Link>
          ))}
        </div>
      )}
    </div>
  );
}
