import { Link, NavLink, Outlet, useNavigate } from 'react-router-dom';
import { useAuthStore } from '../store/authStore';

export function Layout() {
  const { user, logout, updateDisplayName } = useAuthStore();
  const navigate = useNavigate();

  const handleLogout = async () => {
    await logout();
    navigate('/login');
  };

  const handleRename = async () => {
    if (!user) return;
    const next = window.prompt('New display name:', user.displayName);
    if (!next || !next.trim() || next.trim() === user.displayName) return;
    try {
      await updateDisplayName(next.trim());
    } catch {
      window.alert('Failed to update display name.');
    }
  };

  return (
    <div className="app-shell">
      <header className="topbar">
        <div className="topbar-left">
          <Link to="/" className="brand">Campaign Bingo</Link>
          {user && (
            <nav className="nav-links">
              <NavLink to="/" end>Rooms</NavLink>
              <NavLink to="/leaderboard">Leaderboard</NavLink>
              {user.isAdmin && <NavLink to="/admin">Admin</NavLink>}
            </nav>
          )}
        </div>
        {user && (
          <div className="topbar-right">
            <button
              type="button"
              className="btn btn-sm"
              title="Change display name"
              onClick={handleRename}
            >
              {user.displayName}
            </button>
            <button type="button" className="btn btn-sm" onClick={handleLogout}>
              Log out
            </button>
          </div>
        )}
      </header>
      <main className="main-content">
        <Outlet />
      </main>
    </div>
  );
}
