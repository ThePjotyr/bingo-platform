import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api, ApiError } from '../api/client';
import type { AdminRoom, AdminUser } from '../api/types';
import { useAuthStore } from '../store/authStore';

export function AdminPage() {
  const { user: currentUser, loadMe } = useAuthStore();
  const [users, setUsers] = useState<AdminUser[]>([]);
  const [rooms, setRooms] = useState<AdminRoom[]>([]);
  const [error, setError] = useState<string | null>(null);

  const load = async () => {
    try {
      const [u, r] = await Promise.all([api.adminListUsers(), api.adminListRooms()]);
      setUsers(u);
      setRooms(r);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load admin data.');
    }
  };

  useEffect(() => {
    let cancelled = false;
    Promise.all([api.adminListUsers(), api.adminListRooms()])
      .then(([u, r]) => {
        if (cancelled) return;
        setUsers(u);
        setRooms(r);
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof ApiError ? err.message : 'Failed to load admin data.');
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const toggleAdmin = async (u: AdminUser) => {
    setError(null);
    try {
      await api.adminUpdateUser(u.id, { isAdmin: !u.isAdmin });
      await load();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Update failed.');
    }
  };

  const toggleDisabled = async (u: AdminUser) => {
    setError(null);
    try {
      await api.adminUpdateUser(u.id, { isDisabled: !u.isDisabled });
      await load();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Update failed.');
    }
  };

  const renameUser = async (u: AdminUser) => {
    const name = window.prompt(`New display name for ${u.username}:`, u.displayName);
    if (!name || !name.trim() || name.trim() === u.displayName) return;
    setError(null);
    try {
      await api.adminUpdateUser(u.id, { displayName: name.trim() });
      await load();
      if (currentUser?.id === u.id) {
        await loadMe();
      }
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Rename failed.');
    }
  };

  const resetPassword = async (u: AdminUser) => {
    const pw = window.prompt(`New password for ${u.username} (min 8 chars):`);
    if (!pw) return;
    setError(null);
    try {
      await api.adminUpdateUser(u.id, { newPassword: pw });
      window.alert(`Password updated for ${u.username}.`);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Password reset failed.');
    }
  };

  const deleteUser = async (u: AdminUser) => {
    if (!window.confirm(`Permanently delete user "${u.displayName}" (@${u.username}) and all their cards, marks, and results? This cannot be undone.`)) {
      return;
    }
    setError(null);
    try {
      await api.adminDeleteUser(u.id);
      await load();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Delete failed.');
    }
  };

  const deleteRoom = async (r: AdminRoom) => {
    if (!window.confirm(`Delete room "${r.name}" and all its data?`)) return;
    setError(null);
    try {
      await api.deleteRoom(r.id);
      await load();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Delete failed.');
    }
  };

  return (
    <div className="stack">
      <h1 style={{ margin: 0, fontSize: '1.5rem' }}>Admin</h1>
      {error && <div className="error-box">{error}</div>}

      <div className="card stack">
        <h3 style={{ margin: 0 }}>Users</h3>
        <table className="table">
          <thead>
            <tr>
              <th>User</th>
              <th>Rooms</th>
              <th>Role</th>
              <th>Status</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            {users.map((u) => (
              <tr key={u.id}>
                <td><strong>{u.displayName}</strong> <span className="muted">@{u.username}</span></td>
                <td>{u.roomCount}</td>
                <td>{u.isAdmin ? <span className="badge badge-accent">Admin</span> : 'User'}</td>
                <td>{u.isDisabled ? <span className="badge badge-danger">Disabled</span> : 'Active'}</td>
                <td>
                  <div className="row">
                    <button type="button" className="btn btn-sm" onClick={() => renameUser(u)}>
                      Rename
                    </button>
                    <button type="button" className="btn btn-sm" onClick={() => toggleAdmin(u)}>
                      {u.isAdmin ? 'Revoke Admin' : 'Make Admin'}
                    </button>
                    <button type="button" className="btn btn-sm" onClick={() => toggleDisabled(u)}>
                      {u.isDisabled ? 'Enable' : 'Disable'}
                    </button>
                    <button type="button" className="btn btn-sm" onClick={() => resetPassword(u)}>
                      Reset PW
                    </button>
                    <button
                      type="button"
                      className="btn btn-sm btn-danger"
                      disabled={currentUser?.id === u.id}
                      onClick={() => deleteUser(u)}
                    >
                      Delete
                    </button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div className="card stack">
        <h3 style={{ margin: 0 }}>All Rooms</h3>
        <table className="table">
          <thead>
            <tr>
              <th>Room</th>
              <th>Mode</th>
              <th>Board</th>
              <th>Members</th>
              <th>Entries</th>
              <th>Sessions</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            {rooms.map((r) => (
              <tr key={r.id}>
                <td><Link to={`/rooms/${r.id}`}>{r.name}</Link></td>
                <td><span className="badge">{r.mode}</span></td>
                <td>{r.boardSize}x{r.boardSize}</td>
                <td>{r.memberCount}</td>
                <td>{r.entryCount}</td>
                <td>{r.sessionCount}</td>
                <td>
                  <button type="button" className="btn btn-sm btn-danger" onClick={() => deleteRoom(r)}>
                    Delete
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
