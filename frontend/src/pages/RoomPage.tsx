import { useCallback, useEffect, useRef, useState } from 'react';
import { useParams } from 'react-router-dom';
import { api, ApiError } from '../api/client';
import { connectToRoom } from '../api/realtime';
import type { RoomDetail, SessionDetail, UpcomingOccurrence } from '../api/types';
import { ConfettiBurst } from '../components/ConfettiBurst';
import { HistoryTab } from '../features/room/HistoryTab';
import { LeaderboardTab } from '../features/room/LeaderboardTab';
import { ManageTab } from '../features/room/ManageTab';
import { PlayTab } from '../features/room/PlayTab';
import {
  isDesktopNotificationEnabled,
  isDesktopNotificationSupported,
  requestDesktopNotificationAccess,
  sendDesktopNotification,
  setDesktopNotificationEnabled,
} from '../lib/notifications';
import {
  isSoundEnabled,
  playBingoSound,
  playMarkSound,
  playSessionEventSound,
  playTileTakenSound,
  setSoundEnabled,
  unlockAudio,
} from '../lib/sound';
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
  const [activityToast, setActivityToast] = useState<string | null>(null);
  const [recentEntryIndex, setRecentEntryIndex] = useState<number | null>(null);
  const [confettiBurst, setConfettiBurst] = useState<{ key: number; blackout: boolean } | null>(null);
  const [soundEnabled, setSoundEnabledState] = useState<boolean>(() => isSoundEnabled());
  const [alertsEnabled, setAlertsEnabled] = useState<boolean>(() => isDesktopNotificationEnabled());
  const [error, setError] = useState<string | null>(null);

  const roomRef = useRef<RoomDetail | null>(null);
  const sessionRef = useRef<SessionDetail | null>(null);
  const userRef = useRef(user);
  const bannerTimerRef = useRef<number | null>(null);
  const activityTimerRef = useRef<number | null>(null);
  const recentTileTimerRef = useRef<number | null>(null);

  useEffect(() => {
    roomRef.current = room;
  }, [room]);

  useEffect(() => {
    sessionRef.current = session;
  }, [session]);

  useEffect(() => {
    userRef.current = user;
  }, [user]);

  useEffect(() => {
    return () => {
      if (bannerTimerRef.current !== null) window.clearTimeout(bannerTimerRef.current);
      if (activityTimerRef.current !== null) window.clearTimeout(activityTimerRef.current);
      if (recentTileTimerRef.current !== null) window.clearTimeout(recentTileTimerRef.current);
    };
  }, []);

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
      onSessionChanged: (event) => {
        if (event === 'opened' || event === 'closed') {
          playSessionEventSound(event);
          const roomName = roomRef.current?.name ?? 'Campaign Bingo';
          sendDesktopNotification(
            event === 'opened' ? `${roomName} — Session Opened` : `${roomName} — Session Closed`,
            event === 'opened' ? 'A new bingo session has started!' : 'The session has ended. Check final standings!',
            { tag: `session-${roomId}` },
          );
        }
        void loadRoomState();
      },
      onMarkChanged: (payload) => {
        if (payload?.marked === true && payload.userId !== userRef.current?.id) {
          const activeSession = sessionRef.current;
          const mode = activeSession?.session.mode ?? roomRef.current?.mode ?? 'Classic';
          playTileTakenSound(mode);

          if (payload.entryIndex !== undefined) {
            setRecentEntryIndex(payload.entryIndex);
            if (recentTileTimerRef.current !== null) {
              window.clearTimeout(recentTileTimerRef.current);
            }
            recentTileTimerRef.current = window.setTimeout(() => {
              setRecentEntryIndex(null);
            }, 2200);
          }

          const entryText = payload.entryIndex !== undefined
            ? activeSession?.entries.find((e) => e.index === payload.entryIndex)?.text
            : undefined;
          const who = payload.displayName ?? 'Someone';
          const label = entryText ? `"${entryText}"` : 'a tile';
          const prefix = mode === 'Lockout' || mode === 'Blitz' ? '⚡' : mode === 'Coop' ? '🤝' : '✨';
          const verb = mode === 'Lockout' ? 'locked' : mode === 'Coop' ? 'claimed' : 'marked';
          const text = `${prefix} ${who} ${verb} ${label}`;
          setActivityToast(text);
          if (activityTimerRef.current !== null) {
            window.clearTimeout(activityTimerRef.current);
          }
          activityTimerRef.current = window.setTimeout(() => {
            setActivityToast(null);
          }, 4000);

          const roomName = roomRef.current?.name ?? 'Campaign Bingo';
          sendDesktopNotification(roomName, text, { tag: `mark-${roomId}` });
        }
        void loadRoomState();
      },
      onEntriesChanged: () => void loadRoomState(),
      onBingoAchieved: (payload) => {
        playBingoSound(payload.blackout);
        setConfettiBurst({ key: Date.now(), blackout: payload.blackout });
        const tag = payload.blackout ? 'BLACKOUT!' : payload.firstBingo ? 'First Bingo!' : 'Bingo!';
        const msg = `${payload.displayName} got ${tag} (${payload.lines} line${payload.lines === 1 ? '' : 's'})`;
        setBingoBanner(msg);
        const roomName = roomRef.current?.name ?? 'Campaign Bingo';
        sendDesktopNotification(`${roomName} — ${tag}`, msg, { tag: `bingo-${roomId}` });
        if (bannerTimerRef.current !== null) {
          window.clearTimeout(bannerTimerRef.current);
        }
        bannerTimerRef.current = window.setTimeout(() => setBingoBanner(null), 8000);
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

  const handleToggleSound = () => {
    const next = !soundEnabled;
    setSoundEnabled(next);
    setSoundEnabledState(next);
    if (next) {
      unlockAudio();
      playMarkSound();
    }
  };

  const handleToggleAlerts = async () => {
    if (alertsEnabled) {
      setDesktopNotificationEnabled(false);
      setAlertsEnabled(false);
      return;
    }
    const granted = await requestDesktopNotificationAccess();
    setAlertsEnabled(granted);
    if (granted) {
      sendDesktopNotification(
        `${room?.name ?? 'Campaign Bingo'} — Alerts Enabled`,
        'You will receive desktop notifications when this tab is in the background.',
        { tag: `alerts-enabled-${roomId}`, force: true },
      );
    } else {
      setActivityToast('🔕 Browser notifications are blocked in browser settings.');
      if (activityTimerRef.current !== null) {
        window.clearTimeout(activityTimerRef.current);
      }
      activityTimerRef.current = window.setTimeout(() => {
        setActivityToast(null);
      }, 4000);
    }
  };

  if (error) {
    return <div className="error-box">{error}</div>;
  }

  if (!room) {
    return <p className="muted">Loading room...</p>;
  }

  const isGm = Boolean(user?.isAdmin || room.myRole === 'GameMaster' || room.myRole === 'Owner');

  return (
    <div className="stack" data-room-theme={room.theme}>
      <ConfettiBurst burstKey={confettiBurst?.key ?? 0} blackout={Boolean(confettiBurst?.blackout)} />

      <div className="space-between">
        <div>
          <h1 style={{ margin: 0, fontSize: '1.5rem' }}>{room.name}</h1>
          {room.description && <p className="muted" style={{ margin: '0.2rem 0 0' }}>{room.description}</p>}
        </div>
        <div className="row">
          {isDesktopNotificationSupported() && (
            <button
              type="button"
              className={`btn btn-sm ${alertsEnabled ? 'badge-accent' : ''}`}
              onClick={() => void handleToggleAlerts()}
              title={alertsEnabled ? 'Disable desktop notifications' : 'Enable desktop notifications for background alerts'}
            >
              {alertsEnabled ? '🔔 Alerts On' : '🔕 Alerts Off'}
            </button>
          )}
          <button
            type="button"
            className={`btn btn-sm ${soundEnabled ? 'badge-accent' : ''}`}
            onClick={handleToggleSound}
            title={soundEnabled ? 'Mute sound notifications' : 'Enable sound notifications'}
          >
            {soundEnabled ? '🔊 Sound On' : '🔇 Sound Off'}
          </button>
          <span className="badge">{room.boardSize}x{room.boardSize}{room.freeCenter && room.boardSize % 2 === 1 ? ' + Free' : ''}</span>
        </div>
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
          activityToast={activityToast}
          recentEntryIndex={recentEntryIndex}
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
