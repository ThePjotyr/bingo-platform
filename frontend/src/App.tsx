import { Suspense, lazy, useEffect, type ReactNode } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { Layout } from './components/Layout';
import { GlobalLeaderboardPage } from './pages/GlobalLeaderboardPage';
import { LoginPage } from './pages/LoginPage';
import { RegisterPage } from './pages/RegisterPage';
import { RoomsPage } from './pages/RoomsPage';
import { useAuthStore } from './store/authStore';

const RoomPage = lazy(() => import('./pages/RoomPage').then((m) => ({ default: m.RoomPage })));
const AdminPage = lazy(() => import('./pages/AdminPage').then((m) => ({ default: m.AdminPage })));

function RequireAuth({ children }: { children: ReactNode }) {
  const { user, loading } = useAuthStore();
  if (loading) {
    return <p className="muted">Loading...</p>;
  }
  if (!user) {
    return <Navigate to="/login" replace />;
  }
  return <>{children}</>;
}

function RequireAdmin({ children }: { children: ReactNode }) {
  const { user, loading } = useAuthStore();
  if (loading) {
    return <p className="muted">Loading...</p>;
  }
  if (!user || !user.isAdmin) {
    return <Navigate to="/" replace />;
  }
  return <>{children}</>;
}

export function App() {
  const loadMe = useAuthStore((s) => s.loadMe);

  useEffect(() => {
    void loadMe();
  }, [loadMe]);

  return (
    <BrowserRouter>
      <Routes>
        <Route element={<Layout />}>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/register" element={<RegisterPage />} />
          <Route path="/join/:code" element={<RegisterPage />} />
          <Route path="/" element={<RequireAuth><RoomsPage /></RequireAuth>} />
          <Route
            path="/rooms/:id"
            element={
              <RequireAuth>
                <Suspense fallback={<p className="muted">Loading room...</p>}>
                  <RoomPage />
                </Suspense>
              </RequireAuth>
            }
          />
          <Route path="/leaderboard" element={<RequireAuth><GlobalLeaderboardPage /></RequireAuth>} />
          <Route
            path="/admin"
            element={
              <RequireAdmin>
                <Suspense fallback={<p className="muted">Loading admin...</p>}>
                  <AdminPage />
                </Suspense>
              </RequireAdmin>
            }
          />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </BrowserRouter>
  );
}
