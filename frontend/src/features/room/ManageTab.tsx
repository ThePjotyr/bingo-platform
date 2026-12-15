import { useEffect, useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import { api, ApiError } from '../../api/client';
import type { Invite, RoomDetail, RoomEntry, RoomMember, RoomMode, Schedule, UpcomingOccurrence } from '../../api/types';
import { ROOM_THEMES } from '../../lib/themes';
import { useAuthStore } from '../../store/authStore';

const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

interface ManageTabProps {
  room: RoomDetail;
  upcoming: UpcomingOccurrence[];
  onRoomUpdated: () => Promise<void>;
}

export function ManageTab({ room, upcoming, onRoomUpdated }: ManageTabProps) {
  const navigate = useNavigate();
  const currentUser = useAuthStore((s) => s.user);
  const [entries, setEntries] = useState<RoomEntry[]>([]);
  const [invites, setInvites] = useState<Invite[]>([]);
  const [schedules, setSchedules] = useState<Schedule[]>([]);
  const [members, setMembers] = useState<RoomMember[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);

  const [singleEntry, setSingleEntry] = useState('');
  const [bulkLines, setBulkLines] = useState('');

  const [daysMask, setDaysMask] = useState(1 << 5); // Friday
  const [localStart, setLocalStart] = useState('19:00');
  const [duration, setDuration] = useState(room.defaultDurationMinutes);

  const [oneOffAt, setOneOffAt] = useState('');
  const [oneOffTitle, setOneOffTitle] = useState('');

  const [invDays, setInvDays] = useState('7');
  const [invUses, setInvUses] = useState('');

  const [settings, setSettings] = useState({
    name: room.name,
    description: room.description,
    mode: room.mode,
    theme: room.theme,
    boardSize: room.boardSize,
    freeCenter: room.freeCenter,
    timeZone: room.timeZone,
    avoidRepeats: room.avoidRepeats,
    allowSuggestions: room.allowSuggestions,
    pointsPerMark: room.pointsPerMark,
    pointsPerLine: room.pointsPerLine,
    firstBingoBonus: room.firstBingoBonus,
    blackoutBonus: room.blackoutBonus,
  });

  const loadAll = async () => {
    const [e, i, s, m] = await Promise.all([
      api.listEntries(room.id),
      api.listInvites(room.id),
      api.listSchedules(room.id),
      api.listMembers(room.id),
    ]);
    setEntries(e);
    setInvites(i);
    setSchedules(s);
    setMembers(m);
  };

  useEffect(() => {
    let cancelled = false;
    void Promise.all([
      api.listEntries(room.id),
      api.listInvites(room.id),
      api.listSchedules(room.id),
      api.listMembers(room.id),
    ]).then(([e, i, s, m]) => {
      if (cancelled) return;
      setEntries(e);
      setInvites(i);
      setSchedules(s);
      setMembers(m);
    });
    return () => {
      cancelled = true;
    };
  }, [room.id]);

  const run = async (fn: () => Promise<void>) => {
    setError(null);
    setInfo(null);
    try {
      await fn();
      await loadAll();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Action failed.');
    }
  };

  const handleAddEntry = (e: FormEvent) => {
    e.preventDefault();
    void run(async () => {
      await api.addEntry(room.id, singleEntry);
      setSingleEntry('');
    });
  };

  const handleBulk = (e: FormEvent) => {
    e.preventDefault();
    void run(async () => {
      const res = await api.bulkAddEntries(room.id, bulkLines);
      setBulkLines('');
      setInfo(`Added ${res.added} entries.`);
    });
  };

  const handleAddSchedule = (e: FormEvent) => {
    e.preventDefault();
    void run(async () => {
      await api.createSchedule(room.id, { daysMask, localStart, durationMinutes: duration, enabled: true });
      await onRoomUpdated();
    });
  };

  const handlePlanOneOff = (e: FormEvent) => {
    e.preventDefault();
    if (!oneOffAt) return;
    void run(async () => {
      await api.createSession(room.id, {
        ...(oneOffTitle.trim() ? { title: oneOffTitle.trim() } : {}),
        startsAt: new Date(oneOffAt).toISOString(),
        openNow: false,
      });
      setOneOffAt('');
      setOneOffTitle('');
      await onRoomUpdated();
      setInfo('One-off session scheduled.');
    });
  };

  const handleCreateInvite = (e: FormEvent) => {
    e.preventDefault();
    void run(async () => {
      await api.createInvite(room.id, {
        expiresInDays: invDays ? Number(invDays) : null,
        maxUses: invUses ? Number(invUses) : null,
      });
    });
  };

  const handleSaveSettings = (e: FormEvent) => {
    e.preventDefault();
    void run(async () => {
      await api.updateRoom(room.id, settings);
      await onRoomUpdated();
      setInfo('Settings saved.');
    });
  };

  const isOwner = room.myRole === 'Owner';
  const canDelete = isOwner || Boolean(currentUser?.isAdmin);

  const handleClearHistory = async () => {
    if (!window.confirm(`Clear all closed/cancelled sessions and leaderboard results for "${room.name}"?`)) {
      return;
    }
    setError(null);
    setInfo(null);
    try {
      const res = await api.clearRoomHistory(room.id);
      await onRoomUpdated();
      setInfo(`Cleared ${res.deleted} session(s) from history.`);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to clear history.');
    }
  };

  const handleDeleteRoom = async () => {
    if (!window.confirm(`Delete "${room.name}" and all its entries, sessions, and history? This cannot be undone.`)) {
      return;
    }
    setError(null);
    try {
      await api.deleteRoom(room.id);
      navigate('/');
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to delete room.');
    }
  };
  const activeCount = entries.filter((e) => e.status === 'Active').length;
  const suggested = entries.filter((e) => e.status === 'Suggested');

  return (
    <div className="stack">
      {error && <div className="error-box">{error}</div>}
      {info && <div className="banner-bingo">{info}</div>}

      {/* Entries */}
      <div className="card stack">
        <div className="space-between">
          <h3 style={{ margin: 0 }}>Bingo Entries ({activeCount} active)</h3>
        </div>

        {suggested.length > 0 && (
          <div className="stack">
            <strong style={{ fontSize: '0.9rem', color: 'var(--accent)' }}>Pending Suggestions</strong>
            {suggested.map((s) => (
              <div key={s.id} className="feed-item">
                <span>{s.text} <span className="muted">({s.createdBy ?? 'player'})</span></span>
                <div className="row">
                  <button type="button" className="btn btn-sm btn-primary" onClick={() => run(() => api.approveEntry(s.id).then(() => undefined))}>
                    Approve
                  </button>
                  <button type="button" className="btn btn-sm btn-danger" onClick={() => run(() => api.deleteEntry(s.id).then(() => undefined))}>
                    Reject
                  </button>
                </div>
              </div>
            ))}
          </div>
        )}

        <form className="row" onSubmit={handleAddEntry}>
          <input
            className="input"
            style={{ flex: 1 }}
            placeholder="Add a single entry..."
            value={singleEntry}
            onChange={(e) => setSingleEntry(e.target.value)}
            required
          />
          <button type="submit" className="btn btn-primary">Add</button>
        </form>

        <form className="stack" onSubmit={handleBulk}>
          <textarea
            className="textarea"
            rows={4}
            placeholder="Bulk paste entries (one per line)..."
            value={bulkLines}
            onChange={(e) => setBulkLines(e.target.value)}
          />
          <div>
            <button type="submit" className="btn">Bulk Add Lines</button>
          </div>
        </form>

        <div className="feed-list">
          {entries.filter((e) => e.status !== 'Suggested').map((e) => (
            <div key={e.id} className="feed-item">
              <span style={{ opacity: e.status === 'Retired' ? 0.55 : 1 }}>
                {e.text} {e.status === 'Retired' && <span className="badge">Retired</span>}
              </span>
              <div className="row">
                <button
                  type="button"
                  className="btn btn-sm"
                  onClick={() => run(() => api.updateEntry(e.id, { status: e.status === 'Retired' ? 'Active' : 'Retired' }).then(() => undefined))}
                >
                  {e.status === 'Retired' ? 'Activate' : 'Retire'}
                </button>
                <button
                  type="button"
                  className="btn btn-sm btn-danger"
                  onClick={() => run(() => api.deleteEntry(e.id).then(() => undefined))}
                >
                  Delete
                </button>
              </div>
            </div>
          ))}
        </div>
      </div>

      {/* Schedules */}
      <div className="grid-2">
        <div className="card stack">
          <h3 style={{ margin: 0 }}>Weekly Schedule ({room.timeZone})</h3>
          <form className="stack" onSubmit={handleAddSchedule}>
            <div className="day-chips">
              {DAYS.map((label, idx) => {
                const bit = 1 << idx;
                const on = (daysMask & bit) !== 0;
                return (
                  <button
                    key={label}
                    type="button"
                    className={`day-chip ${on ? 'selected' : ''}`}
                    onClick={() => setDaysMask((m) => m ^ bit)}
                  >
                    {label}
                  </button>
                );
              })}
            </div>
            <div className="row">
              <div className="field" style={{ flex: 1 }}>
                <label>Start time</label>
                <input className="input" type="time" value={localStart} onChange={(e) => setLocalStart(e.target.value)} required />
              </div>
              <div className="field" style={{ flex: 1 }}>
                <label>Duration (min)</label>
                <input className="input" type="number" min={10} max={1440} value={duration} onChange={(e) => setDuration(Number(e.target.value))} required />
              </div>
            </div>
            <button type="submit" className="btn btn-primary">Add Weekly Slot</button>
          </form>

          {schedules.map((s) => (
            <div key={s.id} className="feed-item">
              <span>
                {DAYS.filter((_, i) => (s.daysMask & (1 << i)) !== 0).join(', ')} @ {s.localStart} ({s.durationMinutes}m)
              </span>
              <div className="row">
                <button type="button" className="btn btn-sm" onClick={() => run(() => api.updateSchedule(s.id, { enabled: !s.enabled }).then(() => undefined))}>
                  {s.enabled ? 'Disable' : 'Enable'}
                </button>
                <button type="button" className="btn btn-sm btn-danger" onClick={() => run(() => api.deleteSchedule(s.id).then(() => undefined))}>
                  Remove
                </button>
              </div>
            </div>
          ))}

          {upcoming.length > 0 && (
            <div className="muted" style={{ fontSize: '0.84rem' }}>
              <strong>Upcoming:</strong>
              {upcoming.slice(0, 3).map((u, idx) => (
                <div key={idx}>{new Date(u.startsAt).toLocaleString()}</div>
              ))}
            </div>
          )}
        </div>

        <div className="card stack">
          <h3 style={{ margin: 0 }}>Plan One-Off Session</h3>
          <form className="stack" onSubmit={handlePlanOneOff}>
            <div className="field">
              <label>Title (optional)</label>
              <input className="input" value={oneOffTitle} onChange={(e) => setOneOffTitle(e.target.value)} />
            </div>
            <div className="field">
              <label>Starts at (local browser time)</label>
              <input className="input" type="datetime-local" value={oneOffAt} onChange={(e) => setOneOffAt(e.target.value)} required />
            </div>
            <button type="submit" className="btn">Schedule Session</button>
          </form>
        </div>
      </div>

      {/* Invites & Members */}
      <div className="grid-2">
        <div className="card stack">
          <h3 style={{ margin: 0 }}>Invites</h3>
          <form className="row" onSubmit={handleCreateInvite}>
            <input className="input" style={{ width: '100px' }} type="number" min={1} placeholder="Days" value={invDays} onChange={(e) => setInvDays(e.target.value)} />
            <input className="input" style={{ width: '100px' }} type="number" min={1} placeholder="Max uses" value={invUses} onChange={(e) => setInvUses(e.target.value)} />
            <button type="submit" className="btn btn-primary">New Invite</button>
          </form>
          {invites.map((inv) => {
            const joinUrl = `${window.location.origin}/join/${inv.code}`;
            return (
              <div key={inv.id} className="feed-item">
                <div>
                  <code>{inv.code}</code>
                  <span className="muted" style={{ marginLeft: '0.5rem' }}>
                    {inv.uses}{inv.maxUses ? `/${inv.maxUses}` : ''} uses
                  </span>
                  {inv.revoked && <span className="badge badge-danger" style={{ marginLeft: '0.4rem' }}>Revoked</span>}
                </div>
                <div className="row">
                  <button
                    type="button"
                    className="btn btn-sm"
                    onClick={() => {
                      void navigator.clipboard.writeText(joinUrl);
                      setInfo(`Copied ${joinUrl}`);
                    }}
                  >
                    Copy link
                  </button>
                  {!inv.revoked && (
                    <button type="button" className="btn btn-sm btn-danger" onClick={() => run(() => api.revokeInvite(inv.id).then(() => undefined))}>
                      Revoke
                    </button>
                  )}
                </div>
              </div>
            );
          })}
        </div>

        <div className="card stack">
          <h3 style={{ margin: 0 }}>Members</h3>
          {members.map((m) => (
            <div key={m.userId} className="feed-item">
              <span><strong>{m.displayName}</strong> <span className="muted">@{m.username}</span></span>
              <div className="row">
                {isOwner ? (
                  <select
                    className="select"
                    style={{ width: 'auto', padding: '0.2rem 0.4rem' }}
                    value={m.role}
                    onChange={(e) => run(() => api.updateMemberRole(room.id, m.userId, e.target.value).then(() => undefined))}
                  >
                    <option value="Player">Player</option>
                    <option value="GameMaster">GameMaster</option>
                    <option value="Owner">Owner</option>
                  </select>
                ) : (
                  <span className="badge">{m.role}</span>
                )}
              </div>
            </div>
          ))}
        </div>
      </div>

      {/* Settings */}
      <form className="card stack" onSubmit={handleSaveSettings}>
        <h3 style={{ margin: 0 }}>Room Settings</h3>
        <div className="grid-2">
          <div className="field">
            <label>Name</label>
            <input className="input" value={settings.name} onChange={(e) => setSettings({ ...settings, name: e.target.value })} />
          </div>
          <div className="field">
            <label>Time Zone (IANA)</label>
            <input className="input" value={settings.timeZone} onChange={(e) => setSettings({ ...settings, timeZone: e.target.value })} />
          </div>
          <div className="field">
            <label>Board Size</label>
            <select className="select" value={settings.boardSize} onChange={(e) => setSettings({ ...settings, boardSize: Number(e.target.value) })}>
              <option value={5}>5 x 5</option>
              <option value={4}>4 x 4</option>
              <option value={3}>3 x 3</option>
            </select>
          </div>
          <div className="field">
            <label>Game Mode</label>
            <select className="select" value={settings.mode} onChange={(e) => setSettings({ ...settings, mode: e.target.value as RoomMode })}>
              <option value="Classic">Classic — Independent shuffled cards &amp; lines</option>
              <option value="Lockout">Lockout — First claim locks entry for others</option>
              <option value="Coop">Co-op — Shared party board &amp; combined lines</option>
              <option value="Blitz">Blitz — First Bingo wins &amp; ends session</option>
            </select>
          </div>
          <div className="field">
            <label>Description</label>
            <input className="input" value={settings.description} onChange={(e) => setSettings({ ...settings, description: e.target.value })} />
          </div>
        </div>
        <div className="field">
          <label>Room Theme</label>
          <div className="theme-picker">
            {ROOM_THEMES.map((t) => (
              <button
                key={t.id}
                type="button"
                className={`theme-swatch ${settings.theme === t.id ? 'selected' : ''}`}
                onClick={() => setSettings({ ...settings, theme: t.id })}
              >
                <span className="theme-dot" style={{ background: t.swatch }} />
                {t.label}
              </button>
            ))}
          </div>
        </div>
        <div className="row">
          <label className="row"><input type="checkbox" checked={settings.freeCenter} onChange={(e) => setSettings({ ...settings, freeCenter: e.target.checked })} /> Free centre</label>
          <label className="row"><input type="checkbox" checked={settings.avoidRepeats} onChange={(e) => setSettings({ ...settings, avoidRepeats: e.target.checked })} /> Avoid repeating previous session entries</label>
          <label className="row"><input type="checkbox" checked={settings.allowSuggestions} onChange={(e) => setSettings({ ...settings, allowSuggestions: e.target.checked })} /> Allow player suggestions</label>
        </div>
        <div className="grid-2">
          <div className="field">
            <label>Points per mark</label>
            <input className="input" type="number" min={0} value={settings.pointsPerMark} onChange={(e) => setSettings({ ...settings, pointsPerMark: Number(e.target.value) })} />
          </div>
          <div className="field">
            <label>Points per line</label>
            <input className="input" type="number" min={0} value={settings.pointsPerLine} onChange={(e) => setSettings({ ...settings, pointsPerLine: Number(e.target.value) })} />
          </div>
          <div className="field">
            <label>First bingo bonus</label>
            <input className="input" type="number" min={0} value={settings.firstBingoBonus} onChange={(e) => setSettings({ ...settings, firstBingoBonus: Number(e.target.value) })} />
          </div>
          <div className="field">
            <label>Blackout bonus</label>
            <input className="input" type="number" min={0} value={settings.blackoutBonus} onChange={(e) => setSettings({ ...settings, blackoutBonus: Number(e.target.value) })} />
          </div>
        </div>
        <div>
          <button type="submit" className="btn btn-primary">Save Settings</button>
        </div>
      </form>

      <div className="card stack" style={{ borderColor: 'var(--danger)' }}>
        <div className="space-between">
          <div>
            <strong style={{ color: '#fda4af' }}>Clear Game History</strong>
            <p className="muted" style={{ margin: '0.2rem 0 0', fontSize: '0.88rem' }}>
              Delete all closed and cancelled sessions for this room and reset its leaderboard.
            </p>
          </div>
          <button type="button" className="btn btn-danger" onClick={handleClearHistory}>
            Clear History
          </button>
        </div>

        {canDelete && (
          <div className="space-between" style={{ borderTop: '1px solid var(--border)', paddingTop: '0.9rem' }}>
            <div>
              <strong style={{ color: '#fda4af' }}>Delete Campaign Room</strong>
              <p className="muted" style={{ margin: '0.2rem 0 0', fontSize: '0.88rem' }}>
                Permanently delete this campaign room and all of its entries, sessions, and leaderboard history.
              </p>
            </div>
            <button type="button" className="btn btn-danger" onClick={handleDeleteRoom}>
              Delete Room
            </button>
          </div>
        )}
      </div>
    </div>
  );
}
