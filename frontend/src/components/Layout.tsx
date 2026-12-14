import { Link, NavLink, Outlet, useNavigate } from 'react-router-dom';
import { useAuthStore } from '../store/authStore';

export function Layout() {
  const { user, logout } = useAuthStore();
  const navigate = useNavigate();

  const handleLogout = async () => {
    await logout();
    navigate('/login');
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
            <span className="muted">{user.displayName}</span>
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
