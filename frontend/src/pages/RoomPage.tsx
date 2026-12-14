import { useCallback, useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { api, ApiError } from '../api/client';
import { connectToRoom } from '../api/realtime';
import type { RoomDetail, SessionDetail, UpcomingOccurrence } from '../api/types';
import { HistoryTab } from '../features/room/HistoryTab';
import { LeaderboardTab } from '../features/room/LeaderboardTab';
import { ManageTab } from '../features/room/ManageTab';
import { PlayTab } from '../features/room/PlayTab';
import { useAuthStore } from '../store/authStore';

type TabKey = 'play' | 'leaderboard' | 'history' | 'manage';

export function RoomPage() {
  const { id } = useParams<{ id: string }>();
  const roomId = Number(id);
  const user = useAuthStore((s) => s.user);

  const [tab, setTab] = useState<TabKey>('play');
  const [room, setRoom] = useState<RoomDetail | null>(null);
  const [session, setSession] = useState<SessionDetail | null>(null);
  const [upcoming, setUpcoming] = useState<UpcomingOccurrence[]>([]);
  const [bingoBanner, setBingoBanner] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const loadRoomState = useCallback(async () => {
    try {
      const [roomData, cur, up] = await Promise.all([
        api.getRoom(roomId),
        api.getCurrentSession(roomId),
        api.getUpcoming(roomId),
      ]);
      setRoom(roomData);
      setUpcoming(up);
      if (cur.session) {
        setSession(await api.getSessionDetail(cur.session.id));
      } else {
        setSession(null);
      }
      setError(null);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load room.');
    }
  }, [roomId]);

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api.getRoom(roomId),
      api.getCurrentSession(roomId),
      api.getUpcoming(roomId),
    ])
      .then(async ([roomData, cur, up]) => {
        if (cancelled) return;
        setRoom(roomData);
        setUpcoming(up);
        if (cur.session) {
          const detail = await api.getSessionDetail(cur.session.id);
          if (!cancelled) setSession(detail);
        } else {
          setSession(null);
        }
        setError(null);
      })
      .catch((err) => {
        if (!cancelled) setError(err instanceof ApiError ? err.message : 'Failed to load room.');
      });
    return () => {
      cancelled = true;
    };
  }, [roomId]);

  useEffect(() => {
    if (!roomId || Number.isNaN(roomId)) return;
    let disconnect: (() => Promise<void>) | undefined;
    let cancelled = false;

    void connectToRoom(roomId, {
      onSessionChanged: () => void loadRoomState(),
      onMarkChanged: () => void loadRoomState(),
      onEntriesChanged: () => void loadRoomState(),
      onBingoAchieved: (payload) => {
        const tag = payload.blackout ? 'BLACKOUT!' : payload.firstBingo ? 'First Bingo!' : 'Bingo!';
        setBingoBanner(`${payload.displayName} got ${tag} (${payload.lines} line${payload.lines === 1 ? '' : 's'})`);
        window.setTimeout(() => setBingoBanner(null), 8000);
      },
    }).then((fn) => {
      if (cancelled) {
        void fn();
      } else {
        disconnect = fn;
      }
    }).catch(() => {
      // Realtime fallback: manual actions still refresh state
    });

    return () => {
      cancelled = true;
      if (disconnect) void disconnect();
    };
  }, [roomId, loadRoomState]);

  if (error) {
    return <div className="error-box">{error}</div>;
  }

  if (!room) {
    return <p className="muted">Loading room...</p>;
  }

  const isGm = Boolean(user?.isAdmin || room.myRole === 'GameMaster' || room.myRole === 'Owner');

  return (
    <div className="stack">
      <div className="space-between">
        <div>
          <h1 style={{ margin: 0, fontSize: '1.5rem' }}>{room.name}</h1>
          {room.description && <p className="muted" style={{ margin: '0.2rem 0 0' }}>{room.description}</p>}
        </div>
        <span className="badge">{room.boardSize}x{room.boardSize}{room.freeCenter && room.boardSize % 2 === 1 ? ' + Free' : ''}</span>
      </div>

      <div className="tabs">
        <button type="button" className={`tab ${tab === 'play' ? 'active' : ''}`} onClick={() => setTab('play')}>
          Play
        </button>
        <button type="button" className={`tab ${tab === 'leaderboard' ? 'active' : ''}`} onClick={() => setTab('leaderboard')}>
          Leaderboard
        </button>
        <button type="button" className={`tab ${tab === 'history' ? 'active' : ''}`} onClick={() => setTab('history')}>
          History
        </button>
        {isGm && (
          <button type="button" className={`tab ${tab === 'manage' ? 'active' : ''}`} onClick={() => setTab('manage')}>
            Manage
          </button>
        )}
      </div>

      {tab === 'play' && (
        <PlayTab
          room={room}
          session={session}
          upcoming={upcoming}
          bingoBanner={bingoBanner}
          isGm={isGm}
          onRefresh={loadRoomState}
        />
      )}
      {tab === 'leaderboard' && <LeaderboardTab roomId={room.id} />}
      {tab === 'history' && <HistoryTab roomId={room.id} isGm={isGm} />}
      {tab === 'manage' && isGm && (
        <ManageTab room={room} upcoming={upcoming} onRoomUpdated={loadRoomState} />
      )}
    </div>
  );
}
