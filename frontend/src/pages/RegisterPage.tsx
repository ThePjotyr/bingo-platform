import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api, ApiError } from '../api/client';
import { useAuthStore } from '../store/authStore';

export function RegisterPage() {
  const { code } = useParams<{ code?: string }>();
  const { user, register } = useAuthStore();
  const navigate = useNavigate();

  const [inviteCode, setInviteCode] = useState(code ?? '');
  const [username, setUsername] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const handleRedeem = async () => {
    setError(null);
    setBusy(true);
    try {
      const res = await api.redeemInvite(inviteCode);
      navigate(`/rooms/${res.roomId}`);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to redeem invite.');
    } finally {
      setBusy(false);
    }
  };

  if (user) {
    return (
      <div className="auth-wrap card stack">
        <h2>Join Campaign</h2>
        <p className="muted" style={{ margin: 0 }}>
          Signed in as <strong>{user.displayName}</strong>. Redeem your invite code to join this campaign permanently.
        </p>
        {error && <div className="error-box">{error}</div>}
        <div className="field">
          <label htmlFor="redeem-code">Invite code</label>
          <input
            id="redeem-code"
            className="input"
            value={inviteCode}
            onChange={(e) => setInviteCode(e.target.value)}
          />
        </div>
        <button type="button" className="btn btn-primary" disabled={busy || !inviteCode.trim()} onClick={handleRedeem}>
          {busy ? 'Joining...' : 'Join campaign'}
        </button>
      </div>
    );
  }

  const onSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const roomId = await register({
        username,
        displayName: displayName.trim() || username,
        password,
        inviteCode,
      });
      navigate(`/rooms/${roomId}`);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Registration failed.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="auth-wrap card stack">
      <h2>Create account</h2>
      {error && <div className="error-box">{error}</div>}
      <form className="stack" onSubmit={onSubmit}>
        <div className="field">
          <label htmlFor="reg-invite">Invite code</label>
          <input
            id="reg-invite"
            className="input"
            value={inviteCode}
            onChange={(e) => setInviteCode(e.target.value)}
            required
          />
        </div>
        <div className="field">
          <label htmlFor="reg-username">Username</label>
          <input
            id="reg-username"
            className="input"
            value={username}
            onChange={(e) => setUsername(e.target.value)}
            placeholder="letters, digits, _ or -"
            required
          />
        </div>
        <div className="field">
          <label htmlFor="reg-display">Display name</label>
          <input
            id="reg-display"
            className="input"
            value={displayName}
            onChange={(e) => setDisplayName(e.target.value)}
            placeholder="Shown on cards & leaderboards"
          />
        </div>
        <div className="field">
          <label htmlFor="reg-password">Password (min 8 chars)</label>
          <input
            id="reg-password"
            className="input"
            type="password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            minLength={8}
            required
          />
        </div>
        <button type="submit" className="btn btn-primary" disabled={busy}>
          {busy ? 'Creating...' : 'Create account & join'}
        </button>
      </form>
      <p className="muted" style={{ margin: 0, fontSize: '0.9rem' }}>
        Already have an account? <Link to="/login">Sign in</Link>
      </p>
    </div>
  );
}
